using System;
using System.IO;

namespace PinTick
{
    internal sealed class StartupShortcut
    {
        private const string Description = "PinTick - Startup";

        private static bool CreatedByPinTick(string description)
        {
            // Older WScript.Shell versions used the system ANSI code page for descriptions.
            return description == Description || description == "PinTick · 工作清单" ||
                description == "PinTick · ????" || description == "PinTick ? ????";
        }
        private readonly string link;
        private readonly string executable = typeof(StartupShortcut).Assembly.Location;

        public StartupShortcut(string folder)
        {
            if (string.IsNullOrWhiteSpace(folder) || !Path.IsPathRooted(folder))
                throw new DirectoryNotFoundException("未找到当前用户的启动文件夹。");
            link = Path.Combine(folder, "PinTick.lnk");
        }

        // An absent link means the user has opted out. Never take over another
        // app's shortcut, a custom command line, or a still-working second copy.
        internal void RepairAfterMove()
        {
            if (!File.Exists(link)) return;
            var shortcut = OpenShortcut();
            string target = shortcut.TargetPath;
            if (!CreatedByPinTick((string)shortcut.Description) ||
                !string.IsNullOrEmpty((string)shortcut.Arguments) ||
                string.IsNullOrWhiteSpace(target) || !Path.IsPathRooted(target) ||
                !string.Equals(Path.GetExtension(target), ".exe", StringComparison.OrdinalIgnoreCase))
                return;

            if (string.Equals(target, executable, StringComparison.OrdinalIgnoreCase))
            {
                // Windows may have tracked the moved file but left its old working directory.
                if (string.Equals((string)shortcut.WorkingDirectory, Path.GetDirectoryName(executable),
                    StringComparison.OrdinalIgnoreCase)) return;
            }
            else
            {
                // File.Exists also returns false for access errors. Only repair a missing target.
                try { File.GetAttributes(target); return; }
                catch (FileNotFoundException) { }
                catch (DirectoryNotFoundException) { }
            }
            SaveShortcut(shortcut);
        }

        // The shortcut itself is the setting. A new menu reflects changes made outside PinTick.
        public bool Enabled
        {
            get
            {
                if (!File.Exists(link))
                    return false;
                var shortcut = OpenShortcut();
                if (!string.Equals((string)shortcut.TargetPath, executable, StringComparison.OrdinalIgnoreCase)
                    || !string.IsNullOrEmpty((string)shortcut.Arguments))
                    throw new InvalidOperationException("启动文件夹中已有其他同名快捷方式。");
                return true;
            }
            set
            {
                if (Enabled == value)
                    return;
                if (!value)
                {
                    File.Delete(link);
                    return;
                }
                Directory.CreateDirectory(Path.GetDirectoryName(link));
                SaveShortcut(OpenShortcut());
            }
        }

        private void SaveShortcut(dynamic shortcut)
        {
            shortcut.TargetPath = executable;
            shortcut.WorkingDirectory = Path.GetDirectoryName(executable);
            shortcut.Description = Description;
            shortcut.Save();
            if (!Enabled)
                throw new IOException("未能保存 PinTick 启动快捷方式。");
        }

        private dynamic OpenShortcut()
        {
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell", true));
            return shell.CreateShortcut(link);
        }
    }
}
