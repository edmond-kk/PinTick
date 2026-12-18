using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using System.Windows.Threading;

namespace PinTick
{
    public sealed class MemoToggle : CheckBox
    {
        public static readonly RoutedEvent ToggleRequestedEvent = EventManager.RegisterRoutedEvent(
            "ToggleRequested", RoutingStrategy.Bubble, typeof(RoutedEventHandler), typeof(MemoToggle));

        protected override void OnToggle()
        {
            RaiseEvent(new RoutedEventArgs(ToggleRequestedEvent, this));
        }
    }

    internal sealed partial class BoardWindow : Window
    {
        private enum InputEnd { Blur, Submit, Cancel }

        private AccentPicker palette;

        private readonly MemoStore store;
        private MemoState state;
        private readonly ObservableCollection<MemoTask> tasks;
        private readonly Grid board;
        private readonly ListBox taskList;
        private readonly TextBox compose;
        private readonly Button add;
        private readonly ToggleButton pin;
        private readonly DispatcherTimer placementTimer;
        private readonly BoardColors colors;
        private Guid? editingId;
        private bool finishingInput;
        private Guid? rightClickTaskId;

        public BoardWindow(MemoStore store, MemoState state)
        {
            this.store = store;
            this.state = state;
            tasks = new ObservableCollection<MemoTask>(state.Tasks);

            Title = "PinTick · 工作清单";
            ShowInTaskbar = false;
            Width = 296;
            Height = 346;
            MinWidth = 245;
            MinHeight = 220;
            WindowStartupLocation = WindowStartupLocation.Manual;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            ResizeMode = ResizeMode.CanResize;
            Topmost = state.Topmost;
            WindowChrome.SetWindowChrome(this, new WindowChrome
            {
                CaptionHeight = 40,
                ResizeBorderThickness = new Thickness(6),
                GlassFrameThickness = new Thickness(0),
                CornerRadius = new CornerRadius(12),
                UseAeroCaptionButtons = false
            });

            var assembly = Assembly.GetExecutingAssembly();
            using (Stream xaml = assembly.GetManifestResourceStream("Board.xaml"))
                board = (Grid)XamlReader.Load(xaml);
            using (Stream icon = assembly.GetManifestResourceStream("PinTick.ico"))
                Icon = BitmapFrame.Create(icon, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            Content = board;
            Background = Brushes.Transparent;
            BoardMenus.Load(board.Resources);
            colors = new BoardColors(board);
            InitializePhoto();
            WindowChrome.SetIsHitTestVisibleInChrome(Find<StackPanel>("WindowControls"), true);

            compose = Find<TextBox>("Compose");
            BoardMenus.AttachEditor(board.Resources, compose);
            compose.TextChanged += (sender, e) => UpdateComposer();
            add = Find<Button>("Add");
            add.Click += (sender, e) => FinishInput(InputEnd.Submit);
            Find<Button>("QuickAdd").Click += (sender, e) => ShowComposer();
            pin = Find<ToggleButton>("Pin");
            pin.IsChecked = Topmost;
            UpdatePinLabel();
            pin.AddHandler(MemoToggle.ToggleRequestedEvent, new RoutedEventHandler((sender, e) => SetTopmost(!Topmost)));
            Find<Button>("SettingsButton").Click += (sender, e) => SettingsMenu((Button)sender).IsOpen = true;

            taskList = Find<ListBox>("Tasks");
            taskList.ItemsSource = tasks;
            InitializeReordering();
            taskList.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler(TaskClicked));
            taskList.PreviewMouseRightButtonUp += TaskRightClicked;
            taskList.AddHandler(MemoToggle.ToggleRequestedEvent, new RoutedEventHandler(CompleteClicked));
            AddHandler(Mouse.PreviewMouseDownEvent, new MouseButtonEventHandler(HandleBoardMouseDown), true);
            AddHandler(Keyboard.LostKeyboardFocusEvent, new KeyboardFocusChangedEventHandler(SaveEditOnBlur), true);
            Deactivated += (sender, e) => FinishInput();

            PreviewKeyDown += HandleShortcut;

            placementTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(650) };
            placementTimer.Tick += (sender, e) => SavePlacement();
            SourceInitialized += (sender, e) =>
            {
                Placement.Restore(this, state.Bounds);
                var source = HwndSource.FromHwnd(new WindowInteropHelper(this).Handle);
                source.AddHook(HandleFrameClick);
                trayIcon = CreateTrayIcon();
                trayIcon.Visible = true;
                InitializeShortcut(source);
            };
            LocationChanged += (sender, e) => QueuePlacementSave();
            SizeChanged += (sender, e) => QueuePlacementSave();
            UpdateComposer();
            UpdateEmptyState();
            InitializeOptions();
            ConfigureUpdates();
        }

        private T Find<T>(string name) where T : FrameworkElement
        {
            return (T)board.FindName(name);
        }

        private void UpdateComposer()
        {
            Find<TextBlock>("ComposeHint").Visibility = compose.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            add.IsEnabled = !string.IsNullOrWhiteSpace(compose.Text);
        }

        private void SetComposerVisible(bool visible)
        {
            Find<Border>("ComposePanel").Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        }

        private void ShowComposer()
        {
            if (editingId.HasValue && !FinishInput())
                return;
            SetComposerVisible(true);
            UpdateHover();
            compose.Focus();
        }

        private void UpdateEmptyState()
        {
            Find<TextBlock>("Empty").Visibility = tasks.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private bool AddTask(string title, bool submit)
        {
            var task = NewTask(title);
            var next = tasks.ToList();
            next.Insert(0, task);
            if (!Commit(next, Topmost))
                return false;

            tasks.Insert(0, task);
            if (submit)
                taskList.ScrollIntoView(task);
            UpdateEmptyState();
            return true;
        }

        private static MemoTask NewTask(string title)
        {
            return new MemoTask { Id = Guid.NewGuid(), Text = title, CreatedAt = DateTime.UtcNow.Ticks };
        }

        private void TaskClicked(object sender, RoutedEventArgs e)
        {
            var button = e.OriginalSource as Button;
            if (button == null || !Equals(button.Tag, "TaskMenu"))
                return;
            var task = button.DataContext as MemoTask;
            if (task != null)
                CreateTaskMenu(button, task).IsOpen = true;
        }

        private void TaskRightClicked(object sender, MouseButtonEventArgs e)
        {
            var task = FindTask(rightClickTaskId);
            rightClickTaskId = null;
            if (task == null)
                return;
            e.Handled = true;
            var menu = CreateTaskMenu(taskList, task);
            menu.Placement = PlacementMode.MousePoint;
            menu.IsOpen = true;
        }

        private IntPtr HandleFrameClick(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (HandleResize(hwnd, message, wParam, lParam))
            {
                handled = true;
                return new IntPtr(1);
            }
            // WindowChrome routes the draggable title and resize edges outside WPF's mouse events.
            const int nonClientMouseMove = 0x00A0;
            if (message == nonClientMouseMove && !hoverTimer.IsEnabled)
                UpdateHover();
            const int nonClientLeftDown = 0x00A1;
            const int nonClientRightDown = 0x00A4;
            if (message == nonClientLeftDown || message == nonClientRightDown)
                FinishInput();
            return IntPtr.Zero;
        }

        private void HandleBoardMouseDown(object sender, MouseButtonEventArgs e)
        {
            if (draftPhoto != null)
                return;
            var source = e.OriginalSource as DependencyObject;
            rightClickTaskId = null;
            if (dragItem != null)
                EndReorder();
            bool doubleClick = e.ChangedButton == MouseButton.Left && e.ClickCount == 2;
            while (source != null && source != board)
            {
                var input = source as TextBox;
                if (IsActiveInput(input))
                    return;
                var area = source as Border;
                if (area != null && area.Name == "ComposePanel" && !editingId.HasValue)
                    return;
                if (area != null && area.Name == "Row" && e.ChangedButton == MouseButton.Right)
                {
                    // Saving a draft can replace or move the row before the button is released.
                    var task = area.DataContext as MemoTask;
                    e.Handled = true;
                    if (task != null && FinishInput())
                        rightClickTaskId = task.Id;
                    return;
                }
                if (area != null && Equals(area.Tag, "EditTask") && e.ChangedButton == MouseButton.Left)
                {
                    var task = area.DataContext as MemoTask;
                    if (task != null && task.IsEditing && task.Id == editingId)
                        return;
                    if (task != null && doubleClick)
                    {
                        e.Handled = true;
                        var editor = (TextBox)area.Child;
                        Point point = e.GetPosition(editor);
                        int caret = editor.GetCharacterIndexFromPoint(point, true);
                        if (caret >= 0 && caret < editor.Text.Length &&
                            point.X >= editor.GetRectFromCharacterIndex(caret, true).X)
                            caret++;
                        BeginInlineEdit(task, caret);
                        return;
                    }
                    if (task != null)
                    {
                        e.Handled = true;
                        if (FinishInput())
                            BeginReorder(FindTask(task.Id), e.GetPosition(taskList));
                        return;
                    }
                    break;
                }

                var content = source as FrameworkContentElement;
                source = content == null ? VisualTreeHelper.GetParent(source) : content.Parent;
            }

            // Clicking blank space or a read-only label need not move keyboard focus.
            if (!FinishInput())
                e.Handled = true;
        }

        private void BeginInlineEdit(MemoTask task, int caret)
        {
            if (!FinishInput())
                return;

            task = FindTask(task.Id);
            if (task == null)
                return;
            editingId = task.Id;
            if (!task.IsEditing)
                task.DraftText = task.Text;
            FocusTaskEditor(task.Id, "InlineTitle", caret);
        }

        private bool FinishInput(InputEnd reason = InputEnd.Blur)
        {
            // Collapsing an editor or replacing its row can synchronously fire LostKeyboardFocus.
            if (finishingInput)
                return true;
            finishingInput = true;
            try
            {
                var task = FindTask(editingId);
                string draft = task == null ? compose.Text : task.ChildDraft ?? task.DraftText;
                string title = (draft ?? string.Empty).Trim();
                if (reason == InputEnd.Submit && title.Length == 0 && (task == null || !task.IsAddingChild))
                    return false;
                bool save = reason != InputEnd.Cancel && title.Length > 0;
                if (task == null)
                {
                    if (save && !AddTask(title, reason == InputEnd.Submit))
                        return false;
                    if (compose.Text.Length > 0)
                        compose.Clear();
                    SetComposerVisible(false);
                }
                else if (task.IsAddingChild)
                {
                    bool more = save && reason == InputEnd.Submit;
                    if (save && !AddChild(task, title, more)) return false;
                    if (more)
                    {
                        FocusTaskEditor(task.Id, "ChildInput");
                        return true;
                    }
                    task.ChildDraft = null;
                    if (!task.HasChildren)
                        task.Expanded = false;
                }
                else
                {
                    if (save && title != task.Text && !SaveInlineEdit(task, title))
                        return false;
                    task.DraftText = null;
                }
                editingId = null;
                UpdateHover();
                return true;
            }
            finally
            {
                finishingInput = false;
            }
        }

        private bool SaveInlineEdit(MemoTask task, string title)
        {
            var updated = task.Copy();
            updated.Text = title;
            updated.DraftText = null;
            return ChangeTask(task, updated, () => task.Text = title);
        }

        private bool IsActiveInput(TextBox control)
        {
            if (control == null)
                return false;
            if (control == compose)
                return !editingId.HasValue;
            var task = control.DataContext as MemoTask;
            return task != null && task.Id == editingId &&
                ((control.Name == "InlineTitle" && task.IsEditing) ||
                 (control.Name == "ChildInput" && task.IsAddingChild));
        }

        private void TaskEditorKeys(object sender, KeyEventArgs e)
        {
            var control = e.OriginalSource as TextBox;
            if (!IsActiveInput(control))
                return;

            e.Handled = true;
            if (!FinishInput(e.Key == Key.Enter ? InputEnd.Submit : InputEnd.Cancel))
                return;
            if (!editingId.HasValue) taskList.Focus();
        }

        private void SaveEditOnBlur(object sender, KeyboardFocusChangedEventArgs e)
        {
            var input = e.OldFocus as TextBox;
            if (IsActiveInput(input) && (input.ContextMenu == null || !input.ContextMenu.IsOpen))
                FinishInput();
        }

        private void BeginAddChild(MemoTask task)
        {
            if (!FinishInput())
                return;
            task = FindTask(task.Id);
            if (task == null)
                return;
            editingId = task.Id;
            task.ChildDraft = string.Empty;
            task.Expanded = true;
            FocusTaskEditor(task.Id, "ChildInput");
        }

        private bool AddChild(MemoTask task, string title, bool more)
        {
            var updated = task.Copy();
            updated.Children = task.HasChildren ? task.Children.ToList() : new List<MemoTask>();
            updated.Children.Add(NewTask(title));
            updated.ChildDraft = more ? string.Empty : null;
            updated.Expanded = true;
            updated.SyncCompletionFromChildren();
            // Preserve the focused editor when appending repeatedly to the same row.
            if (more && !task.Done)
                return ChangeTask(task, updated, () => task.ContinueChildInput(updated.Children));
            if (!ChangeTask(task, updated)) return false;
            if (more)
            {
                task.ChildDraft = null;
                taskList.ScrollIntoView(updated);
            }
            return true;
        }

        private MemoTask FindTask(Guid? id)
        {
            if (!id.HasValue)
                return null;
            foreach (var root in tasks)
            {
                if (root.Id == id)
                    return root;
                if (!root.HasChildren)
                    continue;
                var child = root.Children.FirstOrDefault(item => item.Id == id);
                if (child != null)
                    return child;
            }
            return null;
        }

        private void FocusTaskEditor(Guid id, string name, int caret = -1)
        {
            UpdateHover();
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
            {
                if (editingId != id)
                    return;
                if (name == "ChildInput") taskList.UpdateLayout();
                var control = FindTaskEditor(taskList, id, name);
                if (!IsActiveInput(control) || !control.IsVisible)
                    return;
                BoardMenus.AttachEditor(board.Resources, control);
                if (name == "ChildInput")
                    control.BringIntoView();
                Keyboard.Focus(control);
                control.CaretIndex = caret < 0 ? control.Text.Length : Math.Min(caret, control.Text.Length);
            }));
        }

        private static TextBox FindTaskEditor(DependencyObject visual, Guid id, string name)
        {
            var control = visual as TextBox;
            if (control != null && control.Name == name)
            {
                var task = control.DataContext as MemoTask;
                if (task != null && task.Id == id)
                    return control;
            }

            for (int index = 0; index < VisualTreeHelper.GetChildrenCount(visual); index++)
            {
                var match = FindTaskEditor(VisualTreeHelper.GetChild(visual, index), id, name);
                if (match != null)
                    return match;
            }
            return null;
        }

        private void CompleteClicked(object sender, RoutedEventArgs e)
        {
            var toggle = (MemoToggle)e.OriginalSource;
            var task = toggle.DataContext as MemoTask;
            if (task == null)
                return;
            ChangeTask(task, task.WithCompletion(!task.Done, DateTime.UtcNow.Ticks));
        }

        private ContextMenu CreateTaskMenu(FrameworkElement anchor, MemoTask task)
        {
            var menu = BoardMenus.Create(board.Resources, anchor, PlacementMode.Bottom);
            if (tasks.Contains(task))
            {
                var childItem = BoardMenus.Item("添加子待办", "MenuAdd");
                childItem.Click += (sender, e) => BeginAddChild(task);
                menu.Items.Add(childItem);
            }
            var editItem = BoardMenus.Item("编辑待办", "MenuEdit");
            editItem.Click += (sender, e) => OpenTaskEditor(task);
            var deleteItem = BoardMenus.Item("删除", "MenuDelete");
            deleteItem.Tag = "Danger";
            deleteItem.Click += (sender, e) => ChangeTask(task, null);
            menu.Items.Add(editItem);
            menu.Items.Add(new Separator());
            menu.Items.Add(deleteItem);
            return menu;
        }

        private bool ChangeTask(MemoTask task, MemoTask replacement, Action afterSave = null)
        {
            int index = tasks.IndexOf(task);
            if (index < 0)
            {
                var parent = tasks.FirstOrDefault(root => root.HasChildren && root.Children.Contains(task));
                if (parent == null)
                    return false;
                var updated = parent.Copy();
                updated.Children = parent.Children.ToList();
                int childIndex = updated.Children.IndexOf(task);
                if (replacement == null)
                {
                    updated.Children.RemoveAt(childIndex);
                    updated.RebalanceAfterRemoval();
                }
                else
                    updated.Children[childIndex] = replacement;
                if (updated.Children.Count == 0)
                {
                    updated.Children = null;
                    updated.Expanded = false;
                }
                if (afterSave == null)
                    updated.SyncCompletionFromChildren();
                return ChangeTask(parent, updated, afterSave);
            }

            var next = tasks.ToList();
            int destination = index;
            if (replacement == null)
                next.RemoveAt(index);
            else if (replacement.Done != task.Done)
            {
                next.RemoveAt(index);
                // Only the item changing status moves. Keep the other rows in their chosen order.
                destination = replacement.Done ? next.FindLastIndex(item => !item.Done) + 1 : 0;
                next.Insert(destination, replacement);
            }
            else
                next[index] = replacement;

            if (!Commit(next, Topmost))
                return false;

            if (afterSave != null)
                afterSave();
            else if (replacement == null)
                tasks.RemoveAt(index);
            else if (destination != index)
            {
                tasks.RemoveAt(index);
                tasks.Insert(destination, replacement);
            }
            else
                tasks[index] = replacement;
            UpdateEmptyState();
            return true;
        }

        private void HandleShortcut(object sender, KeyEventArgs e)
        {
            if (draftPhoto != null)
            {
                if (e.Key == Key.Escape || (e.Key == Key.Enter && !(Keyboard.FocusedElement is Button)))
                {
                    EndPhotoEdit(e.Key == Key.Enter);
                    e.Handled = true;
                }
                return;
            }
            if (dragItem != null && e.Key == Key.Escape)
            {
                EndReorder();
                e.Handled = true;
            }
            else if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.N)
            {
                ShowComposer();
                e.Handled = true;
            }
            else if (e.Key == Key.Enter || e.Key == Key.Escape)
                TaskEditorKeys(sender, e);
            else if (Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && e.Key == Key.P)
            {
                SetTopmost(!Topmost);
                e.Handled = true;
            }
        }

        private void UpdatePinLabel()
        {
            System.Windows.Automation.AutomationProperties.SetName(pin, Topmost ? "取消置顶" : "保持窗口置顶");
        }

        private void SetTopmost(bool enabled)
        {
            if (Commit(tasks.ToList(), enabled))
                Topmost = enabled;
            pin.IsChecked = Topmost;
            UpdatePinLabel();
        }

        private ContextMenu SettingsMenu(Button anchor)
        {
            var menu = BoardMenus.Create(board.Resources, anchor, PlacementMode.Bottom);
            menu.MinWidth = 218;
            var accent = BoardMenus.Item("外观", "MenuColor");
            accent.Tag = "Accent";
            accent.InputGestureText = state.BackgroundOpacity + "%";
            accent.Background = new SolidColorBrush(BoardColors.Accent(state.AccentColor));
            accent.Click += (sender, e) => PickAccent();
            menu.Items.Add(accent);
            var ai = BoardMenus.Item("AI集成", "MenuAI");
            ai.IsEnabled = updateRequest == null && !syncingPlugins;
            ai.Click += (sender, e) => Dispatcher.BeginInvoke(new Action(() => ShowIntegrations(anchor)));
            menu.Items.Add(ai);
            var preferences = BoardMenus.Item("设置", "MenuSettings");
            preferences.Click += (sender, e) => Dispatcher.BeginInvoke(new Action(OpenPreferences));
            menu.Items.Add(preferences);
            var update = BoardMenus.Item("更新", "MenuUpdate");
            update.IsEnabled = updateRequest == null && !syncingPlugins && pluginEdits == 0;
            update.Click += (sender, e) => BeginUpdate();
            menu.Items.Add(update);
            menu.Items.Add(new Separator());
            var minimize = BoardMenus.Item("最小化到托盘", "MenuTray");
            minimize.Click += (sender, e) => MinimizeToTray();
            menu.Items.Add(minimize);
            return menu;
        }


        private void PickAccent()
        {
            if (palette != null || !FinishInput())
                return;
            palette = new AccentPicker(board.Resources, state.AccentColor, state.BackgroundOpacity,
                photoImage, photo, PreviewAppearance) { Owner = this };
            try
            {
                if (forceOpaque) RestoreAppearance();
                if (palette.ShowDialog() != true)
                    return;
                if (palette.EditingPhoto)
                    BeginPhotoEdit(palette.Photo, palette.BackgroundOpacity, palette.AccentValue, palette.Preset);
                else if (palette.AccentValue != state.AccentColor || palette.BackgroundOpacity != state.BackgroundOpacity ||
                         palette.Photo != photoImage)
                    SaveAppearance(palette.Photo == null ? null : photo, palette.Photo,
                                   palette.BackgroundOpacity, palette.AccentValue);
            }
            finally
            {
                palette = null;
                // Restore the last persisted state on cancel, Alt+F4 or a failed write.
                if (draftPhoto == null)
                    RestoreAppearance();
            }
        }

        private void QueuePlacementSave()
        {
            if (!IsLoaded || WindowState != WindowState.Normal)
                return;
            placementTimer.Stop();
            placementTimer.Start();
        }

        private void SavePlacement()
        {
            placementTimer.Stop();
            WindowBounds bounds = Placement.Capture(this);
            if (bounds != null && (!Placement.Same(bounds, state.Bounds) || state.Photo != photo))
                Commit(tasks.ToList(), Topmost);
        }

        private bool Commit(List<MemoTask> next, bool topmost)
        {
            return Save(next, topmost, state.BackgroundOpacity, state.AccentColor);
        }

        private bool Save(List<MemoTask> next, bool topmost, int opacity, string accent,
                          int? shortcut = null, int? passShortcut = null)
        {
            var updated = new MemoState
            {
                Tasks = next,
                Topmost = topmost,
                Bounds = Placement.Capture(this) ?? state.Bounds,
                BackgroundOpacity = opacity,
                AccentColor = accent,
                Photo = photo,
                ToggleShortcut = shortcut ?? state.ToggleShortcut,
                PassShortcut = passShortcut ?? state.PassShortcut
            };
            var status = Find<TextBlock>("Status");
            try
            {
                store.Save(updated);
                state = updated;
                QueueArchive();
                status.Visibility = Visibility.Collapsed;
                return true;
            }
            catch (Exception error)
            {
                status.Text = "保存失败，请检查本地数据目录";
                System.Windows.Automation.AutomationProperties.SetHelpText(status, error.Message);
                status.Visibility = Visibility.Visible;
                return false;
            }
        }
    }
}
