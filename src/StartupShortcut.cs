using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;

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
            var shortcut = new ShellShortcut(link);
            string target = shortcut.TargetPath;
            if (!CreatedByPinTick(shortcut.Description) ||
                !string.IsNullOrEmpty(shortcut.Arguments) ||
                string.IsNullOrWhiteSpace(target) || !Path.IsPathRooted(target) ||
                !string.Equals(Path.GetExtension(target), ".exe", StringComparison.OrdinalIgnoreCase))
                return;

            if (string.Equals(target, executable, StringComparison.OrdinalIgnoreCase))
            {
                // Windows may have tracked the moved file but left its old working directory.
                if (string.Equals(shortcut.WorkingDirectory, Path.GetDirectoryName(executable),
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
                var shortcut = new ShellShortcut(link);
                if (!string.Equals(shortcut.TargetPath, executable, StringComparison.OrdinalIgnoreCase)
                    || !string.IsNullOrEmpty(shortcut.Arguments))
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
                SaveShortcut(new ShellShortcut(link));
            }
        }

        private void SaveShortcut(ShellShortcut shortcut)
        {
            shortcut.TargetPath = executable;
            shortcut.WorkingDirectory = Path.GetDirectoryName(executable);
            shortcut.Description = Description;
            shortcut.Save();
            if (!Enabled)
                throw new IOException("未能保存 PinTick 启动快捷方式。");
        }

        // WScript.Shell loses characters outside the Windows ANSI code page,
        // including in TargetPath. Use the Unicode Windows shell API throughout.
        [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
        private class ShellLink { }

        [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IShellLinkW
        {
            void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder value, int count, IntPtr data, uint flags);
            void GetIDList(); void SetIDList();
            void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder value, int count);
            void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string value);
            void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder value, int count);
            void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string value);
            void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder value, int count);
            void SetArguments(); void GetHotkey(); void SetHotkey(); void GetShowCmd(); void SetShowCmd();
            void GetIconLocation(); void SetIconLocation(); void SetRelativePath(); void Resolve();
            void SetPath([MarshalAs(UnmanagedType.LPWStr)] string value);
        }

        private sealed class ShellShortcut
        {
            private readonly string path;
            private readonly IShellLinkW item = (IShellLinkW)new ShellLink();
            private readonly StringBuilder buffer = new StringBuilder(32768);

            internal ShellShortcut(string path)
            {
                this.path = path;
                if (File.Exists(path)) ((IPersistFile)item).Load(path, 0);
            }

            internal string TargetPath
            {
                get { item.GetPath(buffer.Clear(), buffer.Capacity, IntPtr.Zero, 4); return buffer.ToString(); }
                set { item.SetPath(value); }
            }
            internal string WorkingDirectory
            {
                get { item.GetWorkingDirectory(buffer.Clear(), buffer.Capacity); return buffer.ToString(); }
                set { item.SetWorkingDirectory(value); }
            }
            internal string Description
            {
                get { item.GetDescription(buffer.Clear(), buffer.Capacity); return buffer.ToString(); }
                set { item.SetDescription(value); }
            }
            internal string Arguments
            {
                get { item.GetArguments(buffer.Clear(), buffer.Capacity); return buffer.ToString(); }
            }

            internal void Save() { ((IPersistFile)item).Save(path, true); }
        }
    }
}
