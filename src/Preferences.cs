using System;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;

namespace PinTick
{
    internal sealed partial class BoardWindow
    {
        private PreferencesWindow preferencesWindow;

        internal void InitializeDefaultStartup(string folder)
        {
            bool firstRun = store.IsFirstRun;
            // Persist the first launch even when the user never adds a task.
            if (firstRun && !SaveOptions(store.Options)) return;
            try
            {
                var startup = new StartupShortcut(folder);
                startup.RepairAfterMove();
                if (firstRun) startup.Enabled = true;
            }
            catch (Exception error)
            {
                // A locked or inaccessible shortcut must not block a normal launch.
                if (firstRun) PhotoError("无法开启开机自启动，请在设置中重试", error);
            }
        }

        private void OpenPreferences()
        {
            if (preferencesWindow != null || palette != null || taskEditor != null || !FinishInput()) return;
            var startup = Environment.GetFolderPath(Environment.SpecialFolder.Startup,
                Environment.SpecialFolderOption.DoNotVerify);
            preferencesWindow = new PreferencesWindow(this, startup) { Owner = this };
            try { preferencesWindow.ShowDialog(); }
            finally { preferencesWindow = null; QueueArchive(); }
        }

        private sealed partial class PreferencesWindow : Window
        {
            private readonly BoardWindow owner;
            private readonly Grid root;
            private readonly DockPanel recorder;
            private readonly TextBlock prompt, shortcutValue, passValue;
            private readonly Button record, recordPass;
            private bool changingPass;
            private StartupShortcut shortcut;

            public PreferencesWindow(BoardWindow owner, string startupFolder)
            {
                this.owner = owner;
                Title = "设置";
                Width = 400;
                WindowStyle = WindowStyle.None;
                ResizeMode = ResizeMode.NoResize;
                ShowInTaskbar = false;
                AllowsTransparency = true;
                Background = System.Windows.Media.Brushes.Transparent;
                using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Preferences.xaml"))
                    root = (Grid)XamlReader.Load(stream);
                root.Resources.MergedDictionaries.Add(owner.board.Resources);
                root.Resources.MergedDictionaries.Add(owner.taskList.Resources);
                Content = root;
                SourceInitialized += (s, e) => Placement.BesideOwner(this);
                Find<TextBlock>("DragTitle").MouseLeftButtonDown += (s, e) =>
                {
                    if (e.LeftButton == MouseButtonState.Pressed) DragMove();
                };
                Find<Button>("CloseSettings").Click += (s, e) => Close();
                recorder = Find<DockPanel>("Recorder");
                prompt = Find<TextBlock>("ShortcutPrompt");
                shortcutValue = Find<TextBlock>("ShortcutValue");
                passValue = Find<TextBlock>("PassValue");
                RefreshShortcuts();
                record = Find<Button>("RecordShortcut");
                recordPass = Find<Button>("RecordPass");
                record.Click += (s, e) => ToggleCapture(false);
                recordPass.Click += (s, e) => ToggleCapture(true);
                Find<Button>("ResetShortcut").Click += (s, e) => SaveShortcut(DefaultCode);
                Find<Button>("DisableShortcut").Click += (s, e) => SaveShortcut(NoShortcut);
                PreviewKeyDown += CaptureKey;
                PreviewMouseLeftButtonUp += (s, e) =>
                {
                    if (Recording && !record.IsMouseOver && !recordPass.IsMouseOver && !recorder.IsMouseOver)
                        Dispatcher.BeginInvoke(new Action(EndCapture));
                };
                Deactivated += (s, e) => EndCapture();
                ConfigureStartup(startupFolder);
                ConfigureOptions();
                ConfigureUpdates();
                // Placement needs a concrete initial height. Once shown, let WPF remeasure
                // the window as hints and archive rows change during the layout pass.
                MaxHeight = Math.Min(680, SystemParameters.WorkArea.Height);
                root.Measure(new Size(Width, double.PositiveInfinity));
                Height = Math.Min(root.DesiredSize.Height, MaxHeight);
                SizeToContent = SizeToContent.Height;
                SizeChanged += KeepOnScreen;
            }

            private T Find<T>(string name) where T : FrameworkElement
            {
                return (T)root.FindName(name);
            }

            private void KeepOnScreen(object sender, SizeChangedEventArgs e)
            {
                if (!IsVisible || !e.HeightChanged || e.NewSize.Height <= e.PreviousSize.Height) return;
                var work = SystemParameters.WorkArea;
                if (Top >= work.Top && Top + e.PreviousSize.Height <= work.Bottom + 1 &&
                    Top + e.NewSize.Height > work.Bottom)
                    Top = Math.Max(work.Top, work.Bottom - e.NewSize.Height);
            }

            private void ConfigureStartup(string folder)
            {
                var toggle = Find<ToggleButton>("Startup");
                var error = Find<TextBlock>("StartupError");
                try
                {
                    shortcut = new StartupShortcut(folder);
                    toggle.IsChecked = shortcut.Enabled;
                }
                catch (Exception ex)
                {
                    toggle.IsEnabled = false;
                    System.Windows.Automation.AutomationProperties.SetHelpText(toggle, ex.Message);
                    error.Text = ex is InvalidOperationException ? ex.Message : "无法读取启动设置";
                    error.Visibility = Visibility.Visible;
                    return;
                }
                toggle.Click += (s, e) =>
                {
                    EndCapture();
                    bool enabled = toggle.IsChecked == true;
                    if (!SetStartup(enabled)) toggle.IsChecked = !enabled;
                };
            }

            private bool SetStartup(bool enabled)
            {
                var toggle = Find<ToggleButton>("Startup");
                if (!toggle.IsEnabled) return false;
                var error = Find<TextBlock>("StartupError");
                try
                {
                    shortcut.Enabled = enabled;
                    toggle.IsChecked = enabled;
                    error.Visibility = Visibility.Collapsed;
                    return true;
                }
                catch (Exception ex)
                {
                    error.Text = "无法更改开机自启动设置";
                    System.Windows.Automation.AutomationProperties.SetHelpText(error, ex.Message);
                    error.Visibility = Visibility.Visible;
                    return false;
                }
            }

            private bool Recording { get { return recorder.Visibility == Visibility.Visible; } }
            private int DefaultCode { get { return changingPass ? MemoState.DefaultPassShortcut : MemoState.DefaultShortcut; } }

            private void RefreshShortcuts()
            {
                shortcutValue.Text = owner.ShortcutLabel(false);
                passValue.Text = owner.ShortcutLabel(true);
            }

            private void ToggleCapture(bool pass)
            {
                if (Recording)
                {
                    EndCapture();
                    if (changingPass == pass) return;
                }
                changingPass = pass;
                (pass ? passValue : shortcutValue).Text = "请按组合键";
                prompt.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
                prompt.Text = "如 Ctrl + Alt + T，按 Esc 取消";
                int code = pass ? owner.state.PassShortcut : owner.state.ToggleShortcut;
                var reset = Find<Button>("ResetShortcut");
                reset.IsEnabled = code != DefaultCode || (pass ? owner.passId : owner.registeredId) == 0;
                System.Windows.Automation.AutomationProperties.SetHelpText(reset,
                    pass ? "恢复为 Ctrl + Alt + 反引号" : "恢复为 Alt + 反引号");
                Find<Button>("DisableShortcut").IsEnabled = code != NoShortcut;
                recorder.Visibility = Visibility.Visible;
                (pass ? recordPass : record).Focus();
            }

            public void RegisteredShortcutPressed(bool pass)
            {
                if (!Recording) return;
                if (changingPass == pass) EndCapture();
                else ShowShortcutError("隐藏和穿透不能使用同一快捷键");
            }

            public void EndCapture()
            {
                if (!Recording) return;
                recorder.Visibility = Visibility.Collapsed;
                RefreshShortcuts();
            }

            public void ShowShortcutError(string message)
            {
                prompt.SetResourceReference(TextBlock.ForegroundProperty, "DangerText");
                prompt.Text = message;
            }

            private void SaveShortcut(int code)
            {
                if (owner.ApplyShortcut(code, true, changingPass)) EndCapture();
            }

            private void CaptureKey(object sender, KeyEventArgs e)
            {
                Key key = e.Key == Key.System ? e.SystemKey : e.Key;
                if (key == Key.ImeProcessed) key = e.ImeProcessedKey;
                if (key == Key.Escape)
                {
                    e.Handled = true;
                    if (Recording) EndCapture();
                    else Close();
                    return;
                }
                if (!Recording || (key == Key.F4 && Keyboard.Modifiers == ModifierKeys.Alt)) return;
                e.Handled = true;
                if (e.IsRepeat || (key >= Key.LeftShift && key <= Key.RightAlt) ||
                    key == Key.LWin || key == Key.RWin) return;
                int code = ((int)Keyboard.Modifiers << 8) | KeyInterop.VirtualKeyFromKey(key);
                if (ValidCombination(code)) SaveShortcut(code);
                else ShowShortcutError("请按组合键，如 Ctrl + Alt + T");
            }
        }
    }
}
