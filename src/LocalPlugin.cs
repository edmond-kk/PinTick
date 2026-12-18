using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;

namespace PinTick
{
    internal sealed class PluginPaths
    {
        internal readonly string Home, Roaming, Local, Claude, Harness;
        internal PluginPaths() : this(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR"), Environment.GetEnvironmentVariable("DSH_HOME")) { }

        internal PluginPaths(string home, string roaming, string local, string claude, string harness)
        {
            Home = home;
            Roaming = roaming;
            Local = local;
            Claude = string.IsNullOrWhiteSpace(claude) ? null : Path.GetFullPath(claude);
            Harness = string.IsNullOrWhiteSpace(harness) ? Path.Combine(home, ".dsh") : Path.GetFullPath(harness);
        }
    }

    internal sealed class LocalPlugin
    {
        internal static readonly string[] Providers = { "codex", "claude", "deepseek", "gemini" };
        private readonly string provider, directory, helper, marker, server;
        private readonly PluginPaths paths;
        private readonly Dictionary<string, string> ownership;
        private readonly PluginFiles files = new PluginFiles();
        private readonly bool active;
        private bool remove, updateOnly;
        internal string Clients { get; private set; }

        internal static bool Active(string data)
        {
            foreach (var id in Providers)
                if (File.Exists(Path.Combine(data, id, "enabled"))) return true;
            return false;
        }

        // The client launches its own private copy. An old helper loses access as soon as
        // its own marker is removed, even while a different provider is still enabled.
        internal static string Provider(string data)
        {
            string exe = Assembly.GetExecutingAssembly().Location;
            foreach (var id in Providers)
                if (string.Equals(exe, Path.Combine(data, id, "PinTick.Mcp.exe"), StringComparison.OrdinalIgnoreCase))
                    return id;
            return "codex";
        }

        internal LocalPlugin(string data, string id, PluginPaths paths)
        {
            if (id != "claude" && id != "deepseek" && id != "gemini") throw new ArgumentException("未知客户端。");
            this.paths = paths;
            directory = Path.GetFullPath(data);
            provider = id;
            string root = Path.Combine(directory, id);
            helper = Path.Combine(root, "PinTick.Mcp.exe");
            marker = Path.Combine(root, "enabled");
            server = PinTickMcp.Json().Serialize(new {
                command = helper, args = new[] { "--mcp" }, env = new { PINTICK_DATA_DIR = directory }
            });
            active = File.Exists(marker);
            ownership = active ? PinTickMcp.Json().Deserialize<Dictionary<string, string>>(File.ReadAllText(marker)) :
                new Dictionary<string, string>();
            if (ownership == null) throw new InvalidDataException("无法读取插件安装记录。");
        }

        private static string Digest(string text)
        {
            using (var sha = SHA256.Create())
                return Convert.ToBase64String(sha.ComputeHash(PinTickMcp.Utf8.GetBytes(text)));
        }

        private void Managed(string path, string desired)
        {
            if (updateOnly && !ownership.ContainsKey(path)) return;
            files.Text(path, current =>
            {
                string saved;
                bool owned = ownership.TryGetValue(path, out saved) && current != null && Digest(current) == saved;
                if (remove) return owned ? null : current;
                if (current != null && !owned && current != desired)
                    throw new InvalidDataException("发现同名或已手动修改的 PinTick 插件文件，未覆盖。");
                if (owned || current == null) ownership[path] = Digest(desired);
                return desired;
            });
        }

        private void Skill(string folder)
        {
            Managed(Path.Combine(folder, "skills", "pintick", "SKILL.md"), PinTickMcp.Resource("SKILL.md"));
        }

        private void JsonServer(string path)
        {
            // Refresh only the files already installed, without registering newly discovered clients.
            if (updateOnly) return;
            if (remove && !ownership.ContainsKey(path)) return;
            files.Text(path, text => McpConfig.Json(text, helper, server, remove));
            ownership[path] = "mcp";
        }

        private void Claude()
        {
            var clients = new List<string>();
            string codeDir = paths.Claude ?? Path.Combine(paths.Home, ".claude");
            string codeFile = Path.Combine(paths.Claude ?? paths.Home, ".claude.json");
            string packaged = Path.Combine(paths.Local, @"Packages\Claude_pzs8sxrjxfjjc\LocalCache\Roaming\Claude");
            string classic = Path.Combine(paths.Roaming, "Claude");
            string packagedFile = Path.Combine(packaged, "claude_desktop_config.json");
            string classicFile = Path.Combine(classic, "claude_desktop_config.json");
            bool msix = Directory.Exists(packaged) || ownership.ContainsKey(packagedFile);
            bool desktop = File.Exists(classicFile) || ownership.ContainsKey(classicFile) || (!msix && Directory.Exists(classic));
            if (msix) JsonServer(packagedFile);
            if (desktop) JsonServer(classicFile);
            if (desktop || msix) clients.Add("Claude Desktop");
            if (Directory.Exists(codeDir) || File.Exists(codeFile) || ownership.ContainsKey(codeFile) || paths.Claude != null)
            {
                JsonServer(codeFile);
                Skill(codeDir);
                clients.Add("Claude Code");
            }
            if (clients.Count == 0 && !remove) throw new InvalidOperationException("请先启动一次 Claude Desktop 或 Claude Code。");
            Clients = string.Join("、", clients);
        }

        private void DeepSeek()
        {
            string desktop = Path.Combine(paths.Harness, "profiles", "desktop");
            if (!remove && !Directory.Exists(desktop))
                throw new InvalidOperationException("请先启动一次 DeepSeek Harness 桌面端。");
            string patch = Path.Combine(desktop, "cordis.patch.yml");
            if (!updateOnly && (!remove || ownership.ContainsKey(patch)))
            {
                files.Text(patch, text => McpConfig.Harness(text, helper, directory, remove));
                ownership[patch] = "mcp";
            }
            Skill(paths.Harness);
            Clients = "DeepSeek Harness";
        }

        private void Gemini()
        {
            string home = Path.Combine(paths.Home, ".gemini");
            string plugin = Path.Combine(home, "config", "plugins", "pintick");
            string settings = Path.Combine(home, "settings.json");
            string manifest = Path.Combine(plugin, "plugin.json");
            if (!remove && !ownership.ContainsKey(manifest) && Directory.Exists(plugin) &&
                Directory.GetFileSystemEntries(plugin).Length != 0)
                throw new InvalidDataException("Antigravity 中已有同名插件，未覆盖。");
            Managed(Path.Combine(plugin, "mcp_config.json"), "{\"mcpServers\":{\"pintick\":" + server + "}}");
            Skill(plugin);
            Managed(manifest, PinTickMcp.Json().Serialize(new {
                name = "pintick", displayName = "PinTick", version = CodexInstaller.Version,
                description = "管理本机待办、排期、进度和归档，生成日报和周报。"
            }));
            Clients = "Antigravity";
            if (File.Exists(settings) || ownership.ContainsKey(settings))
            {
                JsonServer(settings);
                Skill(home);
                Clients += "、Gemini CLI";
            }
        }

        private void Configure()
        {
            if (provider == "claude") Claude();
            else if (provider == "deepseek") DeepSeek();
            else Gemini();
        }

        internal string Action()
        {
            if (!active) return "安装插件";
            string version;
            if (!File.Exists(helper) || !ownership.TryGetValue("version", out version) || version != CodexInstaller.Version)
                return "更新插件";
            Configure();
            return files.Changed ? "更新插件" : "卸载插件";
        }

        internal bool UpdateInstalled()
        {
            string version;
            if (!active || (ownership.TryGetValue("version", out version) && !CodexInstaller.IsOlder(version)))
                return false;
            updateOnly = true;
            Install();
            return true;
        }

        internal void Install()
        {
            Configure();
            files.Copy(Assembly.GetExecutingAssembly().Location, helper);
            ownership["version"] = CodexInstaller.Version;
            files.Text(marker, old => PinTickMcp.Json().Serialize(ownership));
            files.Commit();
        }

        internal void Uninstall()
        {
            if (!active) return;
            remove = true;
            files.Text(marker, old => null);
            Configure();
            files.Commit();
            // A client may still have the helper mapped until it exits.
            try { File.Delete(helper); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            if (provider == "gemini")
            {
                string folder = Path.Combine(paths.Home, ".gemini", "config", "plugins", "pintick");
                RemoveEmpty(Path.Combine(folder, "skills", "pintick"));
                RemoveEmpty(Path.Combine(folder, "skills"));
                RemoveEmpty(folder);
            }
        }

        private static void RemoveEmpty(string path)
        {
            try { Directory.Delete(path, false); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
