using System;
using System.ComponentModel;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Markup;

namespace PinTick
{
    internal sealed partial class BoardWindow
    {
        private sealed class ArchiveWindow : Window
        {
            private readonly BoardWindow boardWindow;
            private readonly Grid root;
            private readonly ListBox rows;
            private readonly TextBox search;
            private readonly ListCollectionView view;
            private int archiveSize;
            private string query = "";

            public ArchiveWindow(BoardWindow boardWindow)
            {
                this.boardWindow = boardWindow;
                Title = "已归档";
                Width = Math.Min(444, SystemParameters.WorkArea.Width);
                Height = Math.Min(520, SystemParameters.WorkArea.Height);
                WindowStartupLocation = WindowStartupLocation.CenterOwner;
                WindowStyle = WindowStyle.None;
                ResizeMode = ResizeMode.NoResize;
                ShowInTaskbar = false;
                AllowsTransparency = true;
                Background = System.Windows.Media.Brushes.Transparent;
                using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Archive.xaml"))
                    root = (Grid)XamlReader.Load(stream);
                root.Resources.MergedDictionaries.Add(boardWindow.board.Resources);
                root.Resources.MergedDictionaries.Add(boardWindow.taskList.Resources);
                Content = root;

                Find<TextBlock>("DragTitle").MouseLeftButtonDown += (s, e) =>
                {
                    if (e.LeftButton == MouseButtonState.Pressed) DragMove();
                };
                Find<Button>("CloseArchive").Click += (s, e) => Close();
                rows = Find<ListBox>("Rows");
                search = Find<TextBox>("Search");
                BoardMenus.AttachEditor(boardWindow.board.Resources, search);
                var archive = boardWindow.store.Archived;
                archiveSize = archive.Count;
                view = new ListCollectionView(archive);
                using (view.DeferRefresh())
                {
                    view.SortDescriptions.Add(new SortDescription("CompletedAt", ListSortDirection.Descending));
                    view.Filter = Matches;
                }
                rows.ItemsSource = view;
                rows.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler((s, e) =>
                {
                    var button = e.OriginalSource as Button;
                    if (button == null || !Equals(button.Tag, "Restore")) return;
                    Find<TextBlock>("Error").Visibility = Visibility.Collapsed;
                    boardWindow.RestoreArchived((MemoTask)button.DataContext);
                }));
                Find<Button>("Clear").Click += (s, e) => { search.Clear(); search.Focus(); };
                search.TextChanged += (s, e) =>
                {
                    bool empty = search.Text.Length == 0;
                    Find<TextBlock>("Placeholder").Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
                    Find<Button>("Clear").Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
                    query = search.Text.Trim();
                    view.Refresh();
                    ShowEmptyState();
                    if (!view.IsEmpty) rows.ScrollIntoView(view.GetItemAt(0));
                };
                PreviewKeyDown += (s, e) =>
                {
                    if (e.Key == Key.Escape)
                    {
                        if (search.Text.Length > 0) search.Clear();
                        else Close();
                        e.Handled = true;
                    }
                    else if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control)
                    {
                        search.Focus();
                        search.SelectAll();
                        e.Handled = true;
                    }
                };
                ShowEmptyState();
            }

            private T Find<T>(string name) where T : FrameworkElement
            {
                return (T)root.FindName(name);
            }

            private bool Matches(object item)
            {
                var task = (MemoTask)item;
                return query.Length == 0 || task.Text.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    (task.HasChildren && task.Children.Any(c => c.Text.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0));
            }

            public void RefreshArchive()
            {
                // The board only adds or restores whole groups. Ignore unrelated checklist saves.
                int count = boardWindow.store.Archived.Count;
                if (archiveSize == count) return;
                archiveSize = count;
                view.Refresh();
                ShowEmptyState();
            }

            private void ShowEmptyState()
            {
                Find<StackPanel>("Empty").Visibility = view.IsEmpty ? Visibility.Visible : Visibility.Collapsed;
                Find<TextBlock>("EmptyText").Text = query.Length == 0 ? "暂无归档事项" : "没有找到匹配的事项";
            }

            public void ShowError(Exception error)
            {
                var hint = Find<TextBlock>("Error");
                hint.Text = "归档更新失败，请检查数据目录。";
                System.Windows.Automation.AutomationProperties.SetHelpText(hint, error.Message);
                hint.Visibility = Visibility.Visible;
            }
        }
    }
}
