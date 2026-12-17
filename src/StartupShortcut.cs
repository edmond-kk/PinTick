using System;
using System.IO;

namespace PinTick
{
    internal sealed class StartupShortcut
    {
        private readonly string link;
        private readonly string executable = typeof(StartupShortcut).Assembly.Location;

        public StartupShortcut(string folder)
        {
            if (string.IsNullOrWhiteSpace(folder) || !Path.IsPathRooted(folder))
                throw new DirectoryNotFoundException("未找到当前用户的启动文件夹。");
            link = Path.Combine(folder, "PinTick.lnk");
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
                    throw new IOException("启动文件夹中已有其他同名快捷方式。");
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
                var shortcut = OpenShortcut();
                shortcut.TargetPath = executable;
                shortcut.WorkingDirectory = Path.GetDirectoryName(executable);
                shortcut.Description = "PinTick · 工作清单";
                shortcut.Save();
                if (!Enabled)
                    throw new IOException("未能创建 PinTick 启动快捷方式。");
            }
        }

        private dynamic OpenShortcut()
        {
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell", true));
            return shell.CreateShortcut(link);
        }
    }
}
