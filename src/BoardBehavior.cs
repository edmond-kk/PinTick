using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace PinTick
{
    internal sealed partial class BoardWindow
    {
        private readonly DispatcherTimer hoverTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
        private readonly DispatcherTimer fullscreenTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(650) };
        private readonly DispatcherTimer archiveTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
        private bool hiddenForFullscreen, archiveQueued, forceOpaque;
        private IntPtr ignoredFullscreen;

        private void InitializeOptions()
        {
            hoverTimer.Tick += (s, e) => UpdateHover();
            fullscreenTimer.Tick += (s, e) => CheckFullscreen();
            var today = DateTime.Today;
            archiveTimer.Tick += (s, e) =>
            {
                if (today != DateTime.Today)
                {
                    today = DateTime.Today;
                    foreach (var task in tasks) task.RefreshPlan(store.Options.Workdays, true);
                }
                if (store.Options.ArchiveDays >= 0) ArchiveCompleted(false);
            };
            tasks.CollectionChanged += (s, e) =>
            {
                if (e.NewItems != null)
                    foreach (MemoTask task in e.NewItems) task.RefreshPlan(store.Options.Workdays, false);
            };
            MouseEnter += (s, e) => UpdateHover();
            MouseLeave += (s, e) => UpdateHover();
            IsVisibleChanged += (s, e) => UpdateHover();
            Loaded += (s, e) =>
            {
                ApplyOptions();
                QueueArchive();
            };
            Closed += (s, e) =>
            {
                hoverTimer.Stop();
                fullscreenTimer.Stop();
                archiveTimer.Stop();
            };
            ApplyOptions();
        }

        private void ApplyOptions()
        {
            var options = store.Options;
            Find<TextBlock>("BoardTitle").Text = options.Title;
            double height = Math.Max(29, 35 + (options.Spacing - 1) * 6 + Math.Max(0, options.TextSize - 13) * 1.4);
            board.Resources["TaskFontSize"] = (double)options.TextSize;
            board.Resources["TaskHeight"] = height;
            board.Resources["CheckHeight"] = height - 2;
            UpdateHover();
            fullscreenTimer.IsEnabled = IsLoaded && options.HideFullscreen;
            archiveTimer.IsEnabled = IsLoaded;
            foreach (var task in tasks) task.RefreshPlan(options.Workdays, false);
            if (!options.HideFullscreen) RestoreAfterFullscreen();
        }

        [DllImport("user32.dll")]
        private static extern IntPtr WindowFromPoint(System.Drawing.Point point);

        private void UpdateHover()
        {
            // A covering window should not trigger hover just because the pointer is inside our bounds.
            bool interactive = IsVisible && !clickThrough && shortcutWindow != IntPtr.Zero;
            bool over = interactive &&
                        WindowFromPoint(System.Windows.Forms.Cursor.Position) == shortcutWindow;
            // Native caption and resize edges can miss WPF MouseLeave. Poll only while under the pointer.
            hoverTimer.IsEnabled = over;
            Find<StackPanel>("WindowControls").Opacity = !store.Options.HideControls || over ? 1 : 0;
            // Keep the background steady across IME popups and consecutive child entries.
            bool opaque = interactive && (over || editingId.HasValue || compose.IsVisible);
            if (forceOpaque == opaque) return;
            forceOpaque = opaque;
            if (palette == null && draftPhoto == null && state.BackgroundOpacity < 100)
                RestoreAppearance();
        }

        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern IntPtr GetShellWindow();
        [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr window);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetClassName(IntPtr window, StringBuilder name, int length);
        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);

        private static readonly uint ownProcess = (uint)System.Diagnostics.Process.GetCurrentProcess().Id;

        private static IntPtr FullscreenWindow()
        {
            IntPtr window = GetForegroundWindow();
            uint process;
            if (window == IntPtr.Zero || window == GetShellWindow() || IsIconic(window) ||
                GetWindowThreadProcessId(window, out process) == 0 || process == ownProcess)
                return IntPtr.Zero;
            var name = new StringBuilder(128);
            GetClassName(window, name, name.Capacity);
            string kind = name.ToString();
            if (kind == "WorkerW" || kind == "Progman" || kind.StartsWith("Shell_")) return IntPtr.Zero;
            return Placement.CoversMonitor(window) ? window : IntPtr.Zero;
        }

        private void CheckFullscreen()
        {
            if (exitRequested || !IsEnabled || preferencesWindow != null || palette != null ||
                dragItem != null || draftPhoto != null || editingId.HasValue || trayMenu == null || trayMenu.IsOpen)
                return;
            UpdateFullscreen(FullscreenWindow());
        }

        private void UpdateFullscreen(IntPtr window)
        {
            if (window == IntPtr.Zero)
            {
                ignoredFullscreen = IntPtr.Zero;
                RestoreAfterFullscreen();
            }
            else if (window != ignoredFullscreen && IsVisible && FinishInput())
            {
                hiddenForFullscreen = true;
                Hide();
            }
        }

        private void RestoreAfterFullscreen()
        {
            if (!hiddenForFullscreen || exitRequested) return;
            hiddenForFullscreen = false;
            bool activate = ShowActivated;
            ShowActivated = false;
            try { Show(); }
            finally { ShowActivated = activate; }
        }

        private bool SetOptions(Action<BoardOptions> change)
        {
            var next = store.Options.Copy();
            change(next);
            return SaveOptions(next);
        }

        private bool SaveOptions(BoardOptions next)
        {
            try { store.SaveOptions(next); }
            catch (Exception error)
            {
                if (preferencesWindow != null) preferencesWindow.SettingsError(error);
                else PhotoError("无法保存设置，请检查数据目录", error);
                return false;
            }
            return true;
        }

        // Defer until the ongoing edit/collection change has finished.
        private void QueueArchive()
        {
            if (archiveQueued || (store.Options.ArchiveDays < 0 && preferencesWindow == null) || exitRequested) return;
            archiveQueued = true;
            Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
            {
                archiveQueued = false;
                ArchiveCompleted(false);
                if (preferencesWindow != null) preferencesWindow.RefreshArchive();
            }));
        }

        private void ArchiveCompleted(bool manual)
        {
            if (exitRequested || editingId.HasValue || dragItem != null || finishingInput || draftPhoto != null || taskEditor != null) return;
            var now = DateTime.Now;
            var rows = tasks.Where(t => manual ? BoardOptions.CanArchive(t) : store.Options.Due(t, now)).ToList();
            if (rows.Count == 0) return;
            if (!SetOptions(options =>
            {
                var ids = new HashSet<Guid>(rows.Select(t => t.Id));
                options.Marks.RemoveAll(m => ids.Contains(m.Id));
                options.Marks.AddRange(rows.Select(t => new ArchiveMark { Id = t.Id, CompletedAt = t.CompletedAt }));
            })) return;
            store.Archived.AddRange(rows);
            foreach (var row in rows) tasks.Remove(row);
            UpdateEmptyState();
            if (preferencesWindow != null) preferencesWindow.RefreshArchive();
        }

        private void RestoreArchived(MemoTask task)
        {
            if (!store.Archived.Contains(task)) return;
            if (!SetOptions(options =>
            {
                options.Marks.RemoveAll(m => m.Id == task.Id);
                options.Marks.Add(new ArchiveMark { Id = task.Id, CompletedAt = task.CompletedAt, Restored = true });
            })) return;
            store.Archived.Remove(task);
            tasks.Add(task);
            UpdateEmptyState();
            if (preferencesWindow != null) preferencesWindow.RefreshArchive();
        }

        private void OpenDataDirectory()
        {
            string path = Path.GetDirectoryName(store.FilePath);
            Directory.CreateDirectory(path);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true });
        }
    }
}
