using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace PinTick
{
    internal sealed partial class BoardWindow
    {
        private sealed partial class PreferencesWindow
        {
            private static readonly int[] Delays = { -1, 0, 1, 7 };
            private BoardOptions Options { get { return owner.store.Options; } }

            public void SettingsError(Exception error)
            {
                if (archiveWindow != null)
                {
                    archiveWindow.ShowError(error);
                    return;
                }
                var hint = Find<TextBlock>("SettingsError");
                hint.Text = "设置操作失败，请检查数据目录。";
                System.Windows.Automation.AutomationProperties.SetHelpText(hint, error.Message);
                hint.Visibility = Visibility.Visible;
                hint.BringIntoView();
            }

            private bool SaveOption(Action<BoardOptions> change)
            {
                Find<TextBlock>("SettingsError").Visibility = Visibility.Collapsed;
                if (!owner.SetOptions(change)) return false;
                owner.ApplyOptions();
                return true;
            }

            private void ConfigureOptions()
            {
                var title = Find<TextBox>("CustomTitle");
                title.Text = Options.Title;
                BoardMenus.AttachEditor(owner.board.Resources, title);
                title.TextChanged += (s, e) => owner.Find<TextBlock>("BoardTitle").Text =
                    string.IsNullOrWhiteSpace(title.Text) ? "PinTick" : title.Text.Trim();
                Action saveTitle = () =>
                {
                    if (title.Text != Options.Title)
                    {
                        string value = title.Text;
                        SaveOption(o => o.Title = value);
                        title.Text = Options.Title;
                    }
                };
                title.LostKeyboardFocus += (s, e) => { if (!title.ContextMenu.IsOpen) saveTitle(); };
                Closing += (s, e) => saveTitle();
                title.PreviewKeyDown += (s, e) =>
                {
                    if (e.Key == Key.Enter)
                    {
                        saveTitle();
                        Find<Button>("CloseSettings").Focus();
                        e.Handled = true;
                    }
                };

                BindSwitch("HideControls", Options.HideControls, (o, value) => o.HideControls = value);
                BindSwitch("Fullscreen", Options.HideFullscreen, (o, value) => o.HideFullscreen = value);
                Find<Button>("Smaller").Click += (s, e) => AdjustSize(-1);
                Find<Button>("Larger").Click += (s, e) => AdjustSize(1);
                AdjustSize(0);
                BindChoices("Spacing", () => Options.Spacing, i => SaveOption(o => o.Spacing = i));
                var days = Find<UniformGrid>("Workdays");
                for (int i = 0; i < 7; i++)
                {
                    int bit = 1 << i;
                    var day = new ToggleButton { Content = "一二三四五六日"[i].ToString(), Style = (Style)root.Resources["Choice"] };
                    day.Click += (s, e) =>
                    {
                        int mask = Options.Workdays ^ bit;
                        if (mask != 0) SaveOption(o => o.Workdays = mask);
                        RefreshWorkdays();
                    };
                    days.Children.Add(day);
                }
                RefreshWorkdays();
                BindChoices("ArchivePolicy", () => Array.IndexOf(Delays, Options.ArchiveDays), i =>
                {
                    if (!SaveOption(o => o.ArchiveDays = Delays[i])) return false;
                    owner.ArchiveCompleted(false);
                    return true;
                });
                Find<Button>("ArchiveNow").Click += (s, e) => owner.ArchiveCompleted(true);
                Find<Button>("OpenArchive").Click += (s, e) =>
                {
                    EndCapture();
                    archiveWindow = new ArchiveWindow(owner) { Owner = this };
                    try { archiveWindow.ShowDialog(); }
                    finally { archiveWindow = null; }
                };
                RefreshArchive();
                Find<Button>("ResetSettings").Click += (s, e) => ShowResetPrompt(true);
                Find<Button>("CancelReset").Click += (s, e) => ShowResetPrompt(false);
                Find<Button>("ConfirmReset").Click += (s, e) => RestoreDefaults();
                RefreshDataPath();
                Find<Button>("ChangeData").Click += (s, e) =>
                {
                    EndCapture();
                    try
                    {
                        string selected = DataFolderPicker.Pick(this, owner.store.DataDirectory);
                        if (selected != null) ChangeDataPath(selected);
                    }
                    catch (Exception error) { SettingsError(error); }
                };
                Find<Button>("OpenData").Click += (s, e) =>
                {
                    try { owner.OpenDataDirectory(); }
                    catch (Exception error) { SettingsError(error); }
                };
            }

            private void RefreshDataPath()
            {
                string path = owner.store.DataDirectory;
                string display = path;
                if (path.Length > 23 && !owner.store.Relocated &&
                    string.Equals(path, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "PinTick"), StringComparison.OrdinalIgnoreCase))
                    display = @"%LocalAppData%\PinTick";
                else if (path.Length > 23)
                    display = Path.GetPathRoot(path) + "…\\" + Path.GetFileName(path);
                Find<TextBlock>("DataPath").Text = display;
                System.Windows.Automation.AutomationProperties.SetHelpText(Find<Button>("OpenData"), path);
                System.Windows.Automation.AutomationProperties.SetHelpText(Find<Button>("ChangeData"), path);
            }

            private void ChangeDataPath(string selected)
            {
                var hint = Find<TextBlock>("SettingsError");
                hint.Visibility = Visibility.Collapsed;
                try
                {
                    if (owner.syncingPlugins || owner.pluginEdits != 0)
                        throw new InvalidDataException("正在更新插件，请稍后再更改数据目录。");
                    if (!File.Exists(owner.store.FilePath) &&
                        (owner.store.Relocated || !owner.Commit(owner.tasks.ToList(), owner.Topmost)))
                        throw new InvalidDataException("当前清单保存失败，未更改目录。");
                    owner.store.MoveData(selected);
                    RefreshDataPath();
                }
                catch (Exception error)
                {
                    SettingsError(error);
                    hint.Text = error is InvalidDataException ? error.Message :
                        "迁移失败，请检查文件夹权限、可用空间和文件占用。";
                }
            }

            private void ShowResetPrompt(bool show)
            {
                EndCapture();
                Find<Grid>("SettingsActions").Visibility = show ? Visibility.Collapsed : Visibility.Visible;
                var prompt = Find<DockPanel>("ResetPrompt");
                prompt.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
                if (show) prompt.BringIntoView();
            }

            private void RestoreDefaults()
            {
                ShowResetPrompt(false);
                var error = Find<TextBlock>("SettingsError");
                error.Visibility = Visibility.Collapsed;
                if (!owner.SaveOptions(new BoardOptions { Marks = Options.Marks.ToList() })) return;
                owner.ApplyOptions();
                Find<TextBox>("CustomTitle").Text = Options.Title;
                Find<ToggleButton>("HideControls").IsChecked = Options.HideControls;
                Find<ToggleButton>("Fullscreen").IsChecked = Options.HideFullscreen;
                ((RadioButton)Find<UniformGrid>("Spacing").Children[Options.Spacing]).IsChecked = true;
                ((RadioButton)Find<UniformGrid>("ArchivePolicy").Children[Array.IndexOf(Delays, Options.ArchiveDays)]).IsChecked = true;
                AdjustSize(0);
                RefreshWorkdays();
                string message = owner.ResetShortcuts();
                RefreshShortcuts();
                if (!SetStartup(true)) message += "未能开启开机自启动。";
                if (message != null)
                {
                    error.Text = message;
                    System.Windows.Automation.AutomationProperties.SetHelpText(error, "");
                    error.Visibility = Visibility.Visible;
                }
                owner.ArchiveCompleted(false);
                RefreshArchive();
                if (error.IsVisible) error.BringIntoView();
            }

            private void RefreshWorkdays()
            {
                var days = Find<UniformGrid>("Workdays");
                for (int i = 0; i < 7; i++)
                    ((ToggleButton)days.Children[i]).IsChecked = (Options.Workdays & (1 << i)) != 0;
            }

            private void BindSwitch(string name, bool initial, Action<BoardOptions, bool> change)
            {
                var toggle = Find<ToggleButton>(name);
                toggle.IsChecked = initial;
                toggle.Click += (s, e) =>
                {
                    if (!SaveOption(o => change(o, toggle.IsChecked == true)))
                        toggle.IsChecked = !toggle.IsChecked;
                };
            }

            private void BindChoices(string name, Func<int> read, Func<int, bool> update)
            {
                var group = Find<UniformGrid>(name);
                var items = group.Children.Cast<RadioButton>().ToList();
                items[read()].IsChecked = true;
                foreach (var item in items)
                {
                    int index = items.IndexOf(item);
                    item.Click += (s, e) =>
                    {
                        int selected = read();
                        if (index != selected && !update(index)) items[selected].IsChecked = true;
                    };
                }
            }

            private void AdjustSize(int step)
            {
                if (step != 0) SaveOption(o => o.TextSize += step);
                Find<TextBlock>("FontValue").Text = Options.TextSize.ToString();
                Find<Button>("Smaller").IsEnabled = Options.TextSize > 11;
                Find<Button>("Larger").IsEnabled = Options.TextSize < 22;
            }

            private ArchiveWindow archiveWindow;

            public void ActivateSettings()
            {
                if (archiveWindow != null) archiveWindow.Activate();
                else Activate();
            }

            public void RefreshArchive()
            {
                Find<Button>("ArchiveNow").IsEnabled = owner.tasks.Any(BoardOptions.CanArchive);
                if (archiveWindow != null) archiveWindow.RefreshArchive();
            }
        }
    }
}
