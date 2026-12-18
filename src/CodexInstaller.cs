using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using JsonMap = System.Collections.Generic.Dictionary<string, object>;

namespace PinTick
{
    internal sealed class CodexInstaller
    {
        internal const string Version = "1.6.1";
        private const string Market = "pintick-local";
        private const string Plugin = "pintick@pintick-local";
        private readonly string directory, root, cli;
        private string Helper { get { return Path.Combine(root, "PinTick.Mcp.exe"); } }

        internal static bool Active(string directory)
        {
            return File.Exists(Path.Combine(directory, "codex", "enabled"));
        }

        public CodexInstaller(string directory)
        {
            this.directory = directory;
            root = Path.Combine(directory, "codex");
            cli = FindClient();
        }

        private static string FindClient()
        {
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            var paths = new List<string> { Path.Combine(local, @"Programs\OpenAI\Codex\bin"), Path.Combine(roaming, "npm") };
            paths.AddRange((Environment.GetEnvironmentVariable("PATH") ?? "").Split(';'));
            foreach (string value in paths)
            {
                var folder = value.Trim().Trim('"');
                if (folder.Length < 3 || folder[1] != ':' || folder[2] != '\\') continue;
                try
                {
                    var exe = Path.Combine(folder, "codex.exe");
                    if (File.Exists(exe)) return exe;
                    var npm = Path.Combine(folder, @"node_modules\@openai\codex");
                    if (!Directory.Exists(npm)) continue;
                    foreach (var arch in new[] { "x86_64", "aarch64" })
                    {
                        var platform = arch + "-pc-windows-msvc";
                        var package = arch == "x86_64" ? "codex-win32-x64" : "codex-win32-arm64";
                        foreach (var path in new[] { npm, Path.Combine(npm, @"node_modules\@openai", package) })
                            foreach (var bin in new[] { "bin", "codex" })
                            {
                                exe = Path.Combine(path, "vendor", platform, bin, "codex.exe");
                                if (File.Exists(exe)) return exe;
                            }
                    }
                }
                catch (ArgumentException) { }
            }
            return null;
        }

        private JsonMap Run(string args, string command = "plugin")
        {
            if (cli == null) throw new InvalidOperationException("未找到 Codex CLI，请先安装或更新 Codex。");
            var info = new ProcessStartInfo(cli, command + " " + args + " --json") {
                WorkingDirectory = root, UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = PinTickMcp.Utf8, StandardErrorEncoding = PinTickMcp.Utf8
            };
            using (var process = Process.Start(info))
            {
                var output = process.StandardOutput.ReadToEndAsync();
                var error = process.StandardError.ReadToEndAsync();
                if (!process.WaitForExit(20000))
                {
                    try { process.Kill(); } catch (InvalidOperationException) { }
                    throw new TimeoutException("Codex 响应超时，请稍后重试。");
                }
                if (process.ExitCode != 0)
                {
                    var reason = error.Result.Trim();
                    if (reason.Contains("unrecognized subcommand") || reason.Contains("unexpected argument"))
                        throw new InvalidOperationException("请更新 Codex CLI 后重试。");
                    throw new InvalidOperationException(reason.Length == 0 ? "Codex 插件命令执行失败。" : reason);
                }
                return (JsonMap)PinTickMcp.Json().DeserializeObject(output.Result);
            }
        }

        private void Write(string relative, string data)
        {
            var path = Path.Combine(root, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, data, PinTickMcp.Utf8);
        }

        private void Package()
        {
            var json = PinTickMcp.Json();
            var temp = Path.Combine(root, Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                File.Copy(Assembly.GetExecutingAssembly().Location, temp);
                if (File.Exists(Helper)) File.Replace(temp, Helper, null);
                else File.Move(temp, Helper);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }

            Write(@"market\.agents\plugins\marketplace.json", json.Serialize(new {
                name = Market, @interface = new { displayName = "PinTick" },
                plugins = new[] { new {
                    name = "pintick", source = new { source = "local", path = "./plugins/pintick" },
                    policy = new { installation = "AVAILABLE", authentication = "ON_INSTALL" }, category = "Productivity"
                }}
            }));
            const string plugin = @"market\plugins\pintick\";
            Write(plugin + @".codex-plugin\plugin.json", json.Serialize(new {
                name = "pintick", version = Version, description = "管理本机待办、排期、进度和归档，生成日报和周报",
                skills = "./skills/", mcpServers = "./.mcp.json",
                @interface = new { displayName = "PinTick", shortDescription = "整理和同步本机工作清单" }
            }));
            Write(plugin + @"skills\pintick\SKILL.md", PinTickMcp.Resource("SKILL.md"));
            Write(plugin + ".mcp.json", json.Serialize(new {
                mcpServers = new { pintick = new { command = Helper, args = new[] { "--mcp" },
                    env = new { PINTICK_DATA_DIR = directory } } }
            }));
        }

        private bool Registered(bool requireCurrent = true)
        {
            if (!File.Exists(Helper)) return false;
            var result = Run("list --marketplace " + Market);
            return ((object[])result["installed"]).Cast<JsonMap>().Any(item =>
                Equals(item["pluginId"], Plugin) && Equals(item["enabled"], true) &&
                (!requireCurrent || Equals(item["version"], Version)));
        }

        public bool Installed()
        {
            return Active(directory) && !NeedsUpdate() && Registered();
        }

        public bool NeedsUpdate()
        {
            return Active(directory) && IsOlder(File.ReadAllText(Path.Combine(root, "enabled")).Trim());
        }

        internal static bool IsOlder(string value)
        {
            System.Version installed;
            return !System.Version.TryParse(value, out installed) || installed < new System.Version(Version);
        }

        internal bool UpdateInstalled()
        {
            if (!NeedsUpdate() || !Registered(false)) return false;
            Install();
            return true;
        }

        public void Install()
        {
            if (cli == null) throw new InvalidOperationException("未找到 Codex CLI，请先安装或更新 Codex。");
            Directory.CreateDirectory(root);
            Package();
            var added = Run("marketplace add ./market");
            if (!Equals(added["marketplaceName"], Market) ||
                !string.Equals((string)added["installedRoot"], Path.Combine(root, "market"), StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("同名插件源指向其他位置，未继续安装。");
            try
            {
                var result = Run("add " + Plugin);
                if (!Equals(result["pluginId"], Plugin) || !Registered())
                    throw new InvalidOperationException("插件未启用，请检查 Codex 插件权限。");
                var mcp = Run("get pintick", "mcp");
                var transport = mcp["transport"] as JsonMap;
                if (!Equals(mcp["enabled"], true) || transport == null || !Equals(transport["command"], Helper))
                    throw new InvalidOperationException("Codex 未加载 PinTick 工具，请检查同名 MCP 配置。");
                Write("enabled", Version);
            }
            catch
            {
                if (Equals(added["alreadyAdded"], false))
                {
                    try { Run("remove " + Plugin); } catch (Exception) { }
                    try { Run("marketplace remove " + Market); } catch (Exception) { }
                }
                throw;
            }
        }

        public void Uninstall()
        {
            Run("remove " + Plugin);
            File.Delete(Path.Combine(root, "enabled"));
            Run("marketplace remove " + Market);
        }
    }
}
