using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading;
using System.Windows;

namespace PinTick
{
    // Stage and replace on the same volume. A running Windows image may be renamed,
    // but must not be overwritten in place. Keep it until the new window renders.
    internal sealed class UpdatePackage : IDisposable
    {
        private readonly string target, staged, backup;
        private readonly Guid key = Guid.NewGuid();
        private string digest;
        private bool installed;

        private UpdatePackage(string path)
        {
            target = path;
            string prefix = target + "." + key.ToString("N");
            staged = prefix + ".tmp";
            backup = prefix + ".bak";
        }

        internal static UpdatePackage Stage(string target, byte[] bytes, Version expected, string digest)
        {
            var package = new UpdatePackage(target);
            try
            {
                using (var file = new FileStream(package.staged, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    file.Write(bytes, 0, bytes.Length);
                    file.Flush(true);
                }
                package.digest = digest;
                package.Verify(package.staged);
                var identity = AssemblyName.GetAssemblyName(package.staged);
                if (identity.Name != "PinTick" || identity.Version != expected ||
                    FileVersionInfo.GetVersionInfo(package.staged).ProductName != "PinTick")
                    throw new InvalidDataException("发布标签与 PinTick 程序版本不一致。");
                return package;
            }
            catch
            {
                package.Dispose();
                throw;
            }
        }

        private void Verify(string path)
        {
            using (var input = File.OpenRead(path))
            using (var sha = SHA256.Create())
            {
                var hash = BitConverter.ToString(sha.ComputeHash(input)).Replace("-", "");
                if (!hash.Equals(digest, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("更新文件校验失败，已保留当前版本。");
            }
        }

        internal void Install()
        {
            File.Replace(staged, target, backup);
            installed = true;
            try { Verify(target); }
            catch { Rollback(); throw; }
        }

        internal void Rollback()
        {
            if (!installed) return;
            // The old process still maps the backup and Windows can deny write access to it.
            File.Copy(backup, staged, false);
            File.Replace(staged, target, null);
            TryDelete(backup);
            installed = false;
        }

        private static string EventName(Guid key) { return @"Local\PinTick.Ready." + key.ToString("N"); }

        internal static bool SignalReady(string[] args)
        {
            Guid key;
            if (args.Length != 2 || (args[0] != "--updated" && args[0] != "--restored") ||
                !Guid.TryParseExact(args[1], "N", out key)) return false;
            EventWaitHandle ready;
            if (!EventWaitHandle.TryOpenExisting(EventName(key), out ready)) return false;
            using (ready) ready.Set();
            string oldImage = typeof(UpdatePackage).Assembly.Location + "." + key.ToString("N") + ".bak";
            // The parent can only release its image after receiving the signal above.
            var cleanup = new Thread(() =>
            {
                for (int attempt = 0; attempt < 40 && File.Exists(oldImage); attempt++)
                {
                    Thread.Sleep(100);
                    TryDelete(oldImage);
                }
            }) { Name = "PinTick update cleanup" };
            cleanup.Start();
            if (args[0] == "--restored")
                MessageBox.Show("新版未能启动，已恢复原版本。", "PinTick", MessageBoxButton.OK, MessageBoxImage.Warning);
            return args[0] == "--updated";
        }

        private Process Launch(string args)
        {
            return Process.Start(new ProcessStartInfo(target, args) {
                UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(target)
            });
        }

        // Called after the old tray icon, instance mutex and restore event have been released.
        internal void Restart()
        {
            using (var ready = new EventWaitHandle(false, EventResetMode.ManualReset, EventName(key)))
            {
                Process next = null;
                try { next = Launch("--updated " + key.ToString("N")); }
                catch (System.ComponentModel.Win32Exception) { }
                catch (InvalidOperationException) { }
                if (next != null)
                {
                    using (next)
                    {
                        var timer = Stopwatch.StartNew();
                        while (timer.Elapsed < TimeSpan.FromSeconds(45))
                        {
                            if (ready.WaitOne(150)) return;
                            if (next.HasExited) break;
                        }
                        // Never terminate an unresponsive user session. Retain its backup.
                        if (!next.HasExited) return;
                    }
                }
            }
            Rollback();
            using (var ready = new EventWaitHandle(false, EventResetMode.ManualReset, EventName(key)))
            using (Launch("--restored " + key.ToString("N"))) ready.WaitOne(5000);
        }

        private static void TryDelete(string path)
        {
            try { File.Delete(path); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        public void Dispose() { if (!installed) TryDelete(staged); }
    }
}
