using System;
using System.ComponentModel;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using Forms = System.Windows.Forms;

namespace PinTick
{
    internal sealed partial class BoardWindow
    {
        private Forms.NotifyIcon trayIcon;
        private ContextMenu trayMenu;
        private bool exitRequested;
        private WindowState restoreState = WindowState.Normal;

        protected override void OnStateChanged(EventArgs e)
        {
            base.OnStateChanged(e);
            // Windows shortcuts bypass our minimize buttons.
            if (WindowState == WindowState.Minimized)
                MinimizeToTray();
            else
                restoreState = WindowState;
        }

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr window);

        private ContextMenu CreateTrayMenu()
        {
            var menu = BoardMenus.Create(board.Resources, null, PlacementMode.MousePoint);
            menu.MinWidth = 212;
            var open = BoardMenus.Item("显示PinkTick", "MenuOpen");
            open.Click += (sender, e) => RestoreBoard();
            var settings = BoardMenus.Item("设置", "MenuSettings");
            settings.Click += (sender, e) => Dispatcher.BeginInvoke(new Action(() =>
            {
                if (exitRequested) return;
                RestoreBoard();
                if (draftPhoto == null) OpenPreferences();
            }));
            var exit = BoardMenus.Item("退出 PinTick", "MenuPower");
            exit.Click += (sender, e) => Dispatcher.BeginInvoke(new Action(ExitFromTray));
            menu.Items.Add(open);
            menu.Items.Add(settings);
            menu.Items.Add(new Separator());
            menu.Items.Add(exit);
            // Let the tray menu dismiss on an outside click even when the board is hidden.
            menu.Opened += (sender, e) =>
            {
                var source = PresentationSource.FromVisual(menu) as HwndSource;
                if (source != null)
                    SetForegroundWindow(source.Handle);
            };
            return menu;
        }

        private Forms.NotifyIcon CreateTrayIcon()
        {
            trayMenu = CreateTrayMenu();
            var icon = new Forms.NotifyIcon();
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("PinTick.ico"))
                icon.Icon = new System.Drawing.Icon(stream, Forms.SystemInformation.SmallIconSize);
            icon.MouseClick += (sender, e) =>
            {
                if (e.Button == Forms.MouseButtons.Left)
                    RestoreBoard();
                else if (e.Button == Forms.MouseButtons.Right)
                    trayMenu.IsOpen = true;
            };
            return icon;
        }

        private void MinimizeToTray()
        {
            if (!IsVisible)
                return;
            if (!FinishInput())
            {
                if (WindowState == WindowState.Minimized)
                    WindowState = restoreState;
                return;
            }
            EndPhotoEdit(false);
            SavePlacement();
            Hide();
        }

        internal void RestoreBoard()
        {
            if (Dispatcher.HasShutdownStarted || exitRequested || trayIcon == null)
                return;
            hiddenForFullscreen = false;
            ignoredFullscreen = FullscreenWindow();
            SetClickThrough(false);
            if (taskEditor != null)
            {
                taskEditor.Activate();
                return;
            }
            if (preferencesWindow != null)
            {
                preferencesWindow.ActivateSettings();
                return;
            }
            if (palette != null)
            {
                palette.Activate();
                return;
            }
            if (WindowState == WindowState.Minimized)
                WindowState = restoreState;
            if (!IsVisible)
                Show();
            Activate();
        }

        private void ExitFromTray()
        {
            if (taskEditor != null) taskEditor.Close();
            if (preferencesWindow != null)
                preferencesWindow.Close();
            if (palette != null)
                palette.Close();
            exitRequested = true;
            Close();
        }

        protected override void OnClosing(CancelEventArgs e)
        {
            base.OnClosing(e);
            if (e.Cancel || !FinishInput())
            {
                exitRequested = false;
                e.Cancel = true;
                return;
            }
            EndPhotoEdit(false);
            SavePlacement();
            if (!exitRequested)
            {
                // WPF must finish cancelling Close before we change visibility.
                e.Cancel = true;
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (IsVisible)
                        Hide();
                }));
            }
        }

        protected override void OnClosed(EventArgs e)
        {
            if (trayIcon != null)
            {
                var image = trayIcon.Icon;
                trayMenu.IsOpen = false;
                trayIcon.Dispose();
                image.Dispose();
                trayIcon = null;
            }
            base.OnClosed(e);
        }
    }
}
