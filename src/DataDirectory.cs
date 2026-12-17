using System;
using System.IO;
using System.Reflection;

namespace PinTick
{
    internal sealed partial class MemoStore
    {
        // The desktop and installed MCP clients keep the same mutex, pipe and plugin root.
        // Resolve the location inside that lock, including on every offline MCP request.
        internal string Root { get; private set; }
        internal string DataDirectory { get { return Path.GetDirectoryName(FilePath); } }
        private string LocationFile { get { return Path.Combine(Root, "data-location.txt"); } }
        internal bool Relocated { get { return !SameDirectory(DataDirectory, Root); } }

        private static bool SameDirectory(string a, string b)
        {
            return string.Equals(a.TrimEnd('\\'), b.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
        }

        internal void ResolveLocation()
        {
            string directory;
            try { directory = File.ReadAllText(LocationFile); }
            catch (FileNotFoundException) { return; }
            catch (DirectoryNotFoundException) { return; }
            if (string.IsNullOrWhiteSpace(directory) || !Path.IsPathRooted(directory))
                throw new InvalidDataException("数据目录位置记录无效。");
            FilePath = Path.Combine(Path.GetFullPath(directory), "memo.json");
            if (!File.Exists(FilePath))
                throw new IOException("找不到清单，请确认数据目录所在磁盘已连接：" + DataDirectory);
        }

        internal void MoveData(string destination)
        {
            if (string.IsNullOrWhiteSpace(destination) || !Path.IsPathRooted(destination))
                throw new InvalidDataException("请选择有效的文件夹。");
            string target = Path.GetFullPath(destination);
            if (SameDirectory(target, DataDirectory)) return;
            if (!Directory.Exists(target)) throw new DirectoryNotFoundException();
            bool restore = SameDirectory(target, Root);
            if (!restore && File.Exists(Path.Combine(target, "data-location.txt")))
                throw new InvalidDataException("该文件夹已由其他 PinTick 清单使用。");
            var changes = new PluginFiles();
            var saved = new MemoStore(DataDirectory).Load();
            var next = new MemoStore(target);
            changes.Transfer(FilePath, next.FilePath, true);
            changes.Transfer(OptionsPath, next.OptionsPath, false);
            changes.Transfer(Path.Combine(DataDirectory, "pending-tasks.json"),
                Path.Combine(target, "pending-tasks.json"), false);
            if (saved.Photo != null && saved.Photo.Valid)
                changes.Transfer(saved.Photo.FileName(this), saved.Photo.FileName(next), true);

            // Earlier helpers only knew memo.json in the plugin root. Keep the registered
            // commands intact and update the app-owned binaries before redirecting data.
            foreach (var provider in LocalPlugin.Providers)
            {
                string folder = Path.Combine(Root, provider);
                if (!File.Exists(Path.Combine(folder, "enabled"))) continue;
                string helper = Path.Combine(folder, "PinTick.Mcp.exe");
                if (!File.Exists(helper)) continue;
                var installed = AssemblyName.GetAssemblyName(helper);
                if (installed.Name == "PinTick" && installed.Version < typeof(MemoStore).Assembly.GetName().Version)
                    changes.Copy(typeof(MemoStore).Assembly.Location, helper);
            }
            changes.Text(LocationFile, current =>
            {
                if (Relocated ? current == null || !SameDirectory(current, DataDirectory) : current != null)
                    throw new InvalidDataException("目录设置已变化，请重新打开 PinTick。");
                return restore ? null : target;
            });
            changes.Commit();
            FilePath = next.FilePath;
        }
    }
}
