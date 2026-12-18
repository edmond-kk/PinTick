using System;
using System.IO;
using System.Reflection;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows;

[assembly: AssemblyTitle("PinTick")]
[assembly: AssemblyDescription("PinTick · Windows 本地工作清单")]
[assembly: AssemblyProduct("PinTick")]
[assembly: TargetFramework(".NETFramework,Version=v4.8")]

namespace PinTick
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            bool mcp = args.Length == 1 && args[0] == "--mcp";
            try
            {
                string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                if (mcp && string.IsNullOrWhiteSpace(local))
                    local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData,
                        Environment.SpecialFolderOption.DoNotVerify);
                if (string.IsNullOrWhiteSpace(local))
                    throw new DirectoryNotFoundException("无法定位当前用户的本地应用数据目录。");
                string legacy = Path.Combine(local, "Liuke");
                string current = Path.Combine(local, "PinTick");
                string custom = Environment.GetEnvironmentVariable("PINTICK_DATA_DIR");
                if (string.IsNullOrWhiteSpace(custom))
                    custom = Environment.GetEnvironmentVariable("LIUKE_DATA_DIR");
                bool useDefault = string.IsNullOrWhiteSpace(custom);
                string directory = useDefault ? current : Path.GetFullPath(custom);
                // Old and new builds must share a lock before any files change location.
                string name = InstanceName(string.Equals(directory.TrimEnd(Path.DirectorySeparatorChar), current,
                    StringComparison.OrdinalIgnoreCase) ? legacy : directory);
                if (mcp)
                {
                    PinTickMcp.Run(name, directory);
                    return;
                }
                bool createdSignal;
                UpdatePackage update = null;
                using (var restore = new EventWaitHandle(false, EventResetMode.AutoReset, name + ".Restore", out createdSignal))
                using (var mutex = new Mutex(false, name))
                {
                    if (!PinTickMcp.Acquire(mutex, createdSignal ? 3000 : 0))
                    {
                        if (!createdSignal)
                            restore.Set();
                        else
                            MessageBox.Show("PinTick 已在运行，请从系统托盘打开。", "PinTick", MessageBoxButton.OK, MessageBoxImage.Information);
                        return;
                    }

                    try
                    {
                        var store = new MemoStore(directory);
                        MemoState state;
                        try
                        {
                            store.ResolveLocation();
                            if (useDefault && !store.Relocated)
                                store.MigrateFrom(legacy);
                            state = store.Load();
                        }
                        catch (Exception error)
                        {
                            if (args.Length == 2 && args[0] == "--updated") throw;
                            string path = useDefault && !store.Relocated && !File.Exists(store.FilePath)
                                ? legacy + " → " + directory : store.FilePath;
                            MessageBox.Show("无法读取本地清单。请检查数据文件后重新打开。\n\n" +
                                path + "\n\n" + error.Message, "PinTick", MessageBoxButton.OK, MessageBoxImage.Error);
                            return;
                        }

                        var app = new Application();
                        Exception importError = null;
                        try { store.ImportPendingTasks(state); }
                        catch (Exception error) { importError = error; }
                        var board = new BoardWindow(store, state);
                        if (importError != null) board.PhotoError("未能完成待办导入", importError);
                        if (useDefault)
                            board.InitializeDefaultStartup(Environment.GetFolderPath(Environment.SpecialFolder.Startup,
                                Environment.SpecialFolderOption.DoNotVerify));
                        board.InitializeIntegration(name);
                        var listener = ThreadPool.RegisterWaitForSingleObject(restore,
                            (sender, timedOut) => board.Dispatcher.BeginInvoke(new Action(board.RestoreBoard)),
                            null, Timeout.Infinite, false);
                        try
                        {
                            board.ContentRendered += async (s, e) =>
                            {
                                // Acknowledge the new executable before doing any optional client work.
                                if (UpdatePackage.SignalReady(args)) await board.UpdateInstalledPlugins(true);
                            };
                            app.Run(board);
                            update = board.PendingUpdate;
                        }
                        finally
                        {
                            listener.Unregister(null);
                        }
                    }
                    finally
                    {
                        mutex.ReleaseMutex();
                    }
                }
                if (update != null) update.Restart();
            }
            catch (Exception error)
            {
                if (mcp || (args.Length == 2 && args[0] == "--updated"))
                {
                    Environment.ExitCode = 1;
                    return;
                }
                MessageBox.Show("无法打开 PinTick。\n\n" + error.Message, "PinTick", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private static string InstanceName(string directory)
        {
            // Share the original mutex and restore signal with any running pre-rename build.
            using (var hash = SHA256.Create())
            {
                string normalized = directory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).ToUpperInvariant();
                return @"Local\Liuke." + Convert.ToBase64String(hash.ComputeHash(Encoding.UTF8.GetBytes(normalized))).Replace('/', '-');
            }
        }
    }
}
