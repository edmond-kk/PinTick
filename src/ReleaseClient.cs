using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using JsonMap = System.Collections.Generic.Dictionary<string, object>;

namespace PinTick
{
    internal sealed class ReleaseClient : IDisposable
    {
        private const int MaxFile = 64 * 1024 * 1024;
        private readonly HttpClient client;
        private readonly string repository;
        private readonly Version current;
        internal static string Repository
        {
            get
            {
                return typeof(ReleaseClient).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
                    .Where(a => a.Key == "PinTickRepository").Select(a => a.Value).FirstOrDefault() ?? "";
            }
        }

        internal static string ParseRepository(string input)
        {
            var match = Regex.Match(input.Trim(), @"\A(?:https://github\.com/)?([a-zA-Z0-9-]+/[a-zA-Z0-9_-][a-zA-Z0-9_.-]*?)(?:\.git)?/?\z");
            if (!match.Success) throw new ArgumentException("请填写 GitHub 公开仓库地址或 用户名/仓库名。");
            return match.Groups[1].Value;
        }

        internal ReleaseClient(string source, Version version, HttpMessageHandler handler)
        {
            repository = ParseRepository(source);
            current = version;
            client = new HttpClient(handler);
            client.DefaultRequestHeaders.UserAgent.ParseAdd("PinTick/" + version.ToString(3));
            client.DefaultRequestHeaders.CacheControl = new System.Net.Http.Headers.CacheControlHeaderValue { NoCache = true };
        }

        private static bool Allowed(Uri uri)
        {
            return uri.Scheme == Uri.UriSchemeHttps && uri.IsDefaultPort && uri.UserInfo.Length == 0 &&
                (uri.Host == "api.github.com" || uri.Host == "github.com" ||
                 uri.Host == "release-assets.githubusercontent.com" || uri.Host == "objects.githubusercontent.com");
        }

        private async Task<byte[]> Fetch(string url, int size, IProgress<int> progress, CancellationToken token)
        {
            var uri = new Uri(url);
            for (int i = 0; i < 6 && Allowed(uri); i++)
            {
                using (var response = await client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false))
                {
                    int status = (int)response.StatusCode;
                    if (status >= 300 && status < 400 && response.Headers.Location != null)
                    {
                        uri = new Uri(uri, response.Headers.Location);
                        continue;
                    }
                    if (status == 404) throw new InvalidOperationException("未找到公开的正式发布版本，请确认仓库地址。");
                    if (status == 403 || status == 429) throw new InvalidOperationException("GitHub 暂时限制访问，请稍后重试。");
                    response.EnsureSuccessStatusCode();
                    int limit = size == 0 ? 2 * 1024 * 1024 : size;
                    if (response.Content.Headers.ContentLength > limit) throw new InvalidDataException("更新文件大小异常。");
                    using (token.Register(response.Dispose))
                    using (var stream = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                    using (var output = new MemoryStream(size))
                    {
                        var buffer = new byte[65536];
                        int count, last = -1;
                        while ((count = await stream.ReadAsync(buffer, 0, buffer.Length, token).ConfigureAwait(false)) > 0)
                        {
                            if (output.Length + count > limit) throw new InvalidDataException("更新文件大小异常。");
                            output.Write(buffer, 0, count);
                            if (progress == null || size == 0) continue;
                            var percent = (int)(output.Length * 100 / size);
                            if (last != percent) progress.Report(last = percent);
                        }
                        if (size > 0 && output.Length != size) throw new InvalidDataException("更新下载不完整，请重试。");
                        return output.ToArray();
                    }
                }
            }
            throw new InvalidDataException("更新下载地址异常，已停止更新。");
        }

        private static object Field(JsonMap map, string key)
        {
            object value;
            return map != null && map.TryGetValue(key, out value) ? value : null;
        }

        internal async Task<UpdatePackage> Download(string target, IProgress<int> progress, CancellationToken token)
        {
            var info = await Fetch("https://api.github.com/repos/" + repository + "/releases/latest", 0, null, token)
                .ConfigureAwait(false);
            var release = PinTickMcp.Json().DeserializeObject(PinTickMcp.Utf8.GetString(info)) as JsonMap;
            var tag = Field(release, "tag_name") as string;
            Version next;
            if (!Equals(Field(release, "draft"), false) || !Equals(Field(release, "prerelease"), false) ||
                tag == null || !Regex.IsMatch(tag, @"\Av[0-9]{1,5}\.[0-9]{1,5}\.[0-9]{1,5}\z") ||
                !Version.TryParse(tag.Substring(1) + ".0", out next))
                throw new InvalidDataException("无法识别正式版本，请使用 v1.8.1 格式的标签。");
            if (next <= current) return null;
            var assets = Field(release, "assets") as object[] ?? new object[0];
            var file = assets.OfType<JsonMap>().SingleOrDefault(a => Equals(Field(a, "name"), "PinTick.exe"));
            if (file == null) throw new InvalidDataException("正式版缺少 PinTick.exe，请稍后重试。");
            var digest = Field(file, "digest") as string;
            int size;
            if (!int.TryParse(Convert.ToString(Field(file, "size"), CultureInfo.InvariantCulture), out size) ||
                size < 1 || size > MaxFile || digest == null || !Regex.IsMatch(digest, @"\Asha256:[a-fA-F0-9]{64}\z"))
                throw new InvalidDataException("发布文件缺少有效的校验信息。");
            // Bind the download to the configured repository and the exact tag we just checked.
            var url = "https://github.com/" + repository + "/releases/download/" + tag + "/PinTick.exe";
            var content = await Fetch(url, size, progress, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            return UpdatePackage.Stage(target, content, next, digest.Substring(7));
        }

        public void Dispose() { client.Dispose(); }
    }
}
