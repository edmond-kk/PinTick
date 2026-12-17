using System;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;

namespace PinTick
{
    internal sealed partial class BoardWindow
    {
        private TaskEditor taskEditor;

        private void OpenTaskEditor(MemoTask task)
        {
            if (taskEditor != null || !FinishInput()) return;
            task = FindTask(task.Id);
            if (task == null) return;
            var parent = tasks.FirstOrDefault(t => t.HasChildren && t.Children.Contains(task));
            taskEditor = new TaskEditor(this, task, parent) { Owner = this };
            try { taskEditor.ShowDialog(); }
            finally { taskEditor = null; QueueArchive(); }
        }

        private sealed partial class TaskEditor : Window
        {
            private readonly Grid root;
            private readonly BoardWindow owner;
            private readonly MemoTask task;
            private readonly TextBox title, start, end, percent;
            private readonly Slider slider;
            private TextBox[] shares;
            private bool updating;
            private bool progressCleared;
            private bool hasSchedule;
            private readonly bool isChild;

            public TaskEditor(BoardWindow owner, MemoTask task, MemoTask parent)
            {
                this.owner = owner;
                this.task = task;
                isChild = parent != null;
                Title = isChild ? "编辑子待办" : "编辑待办";
                Width = task.HasChildren ? 420 : 392;
                MaxHeight = Math.Min(680, SystemParameters.WorkArea.Height);
                WindowStyle = WindowStyle.None;
                ResizeMode = ResizeMode.NoResize;
                ShowInTaskbar = false;
                AllowsTransparency = true;
                Background = Brushes.Transparent;
                using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("TaskEditor.xaml"))
                    root = (Grid)XamlReader.Load(stream);
                root.Resources.MergedDictionaries.Add(owner.board.Resources);
                root.Resources.MergedDictionaries.Add(owner.taskList.Resources);
                Content = root;
                var caption = Find<TextBlock>("DragTitle");
                caption.Text = Title;
                caption.MouseLeftButtonDown += (s, e) => { if (e.LeftButton == MouseButtonState.Pressed) DragMove(); };
                title = Find<TextBox>("TitleInput");
                start = Find<TextBox>("Start");
                end = Find<TextBox>("End");
                percent = Find<TextBox>("Percent");
                slider = Find<Slider>("Progress");
                BoardMenus.AttachEditor(owner.board.Resources, title);
                title.Text = task.Text;
                if (isChild)
                {
                    Find<UniformGrid>("Dates").Visibility = Find<StackPanel>("Estimate").Visibility =
                        Find<Button>("ClearDates").Visibility = Visibility.Collapsed;
                }
                else
                {
                    BoardMenus.AttachEditor(owner.board.Resources, start);
                    BoardMenus.AttachEditor(owner.board.Resources, end);
                    start.Text = task.StartDate ?? "";
                    end.Text = task.EndDate ?? "";
                    start.TextChanged += (s, e) => Estimate();
                    end.TextChanged += (s, e) => Estimate();
                    Find<Button>("PickStart").Click += (s, e) => CalendarFor(start).IsOpen = true;
                    Find<Button>("PickEnd").Click += (s, e) => CalendarFor(end).IsOpen = true;
                    Find<Button>("ClearDates").Click += (s, e) => { start.Clear(); end.Clear(); };
                    if (task.HasChildren) ConfigureWorkload();
                    else ConfigureProgress();
                    Estimate();
                }
                Find<Button>("Save").Click += (s, e) => SaveChanges();
                Find<Button>("CloseEditor").Click += (s, e) => Close();
                Find<Button>("Cancel").Click += (s, e) => Close();
                PreviewKeyDown += (s, e) => { if (e.Key == Key.Escape) { e.Handled = true; Close(); } };
                root.Measure(new Size(Width, double.PositiveInfinity));
                Height = Math.Min(root.DesiredSize.Height, MaxHeight);
                SizeToContent = SizeToContent.Height;
                SourceInitialized += (s, e) => Placement.BesideOwner(this);
                Loaded += (s, e) => { title.Focus(); title.CaretIndex = title.Text.Length; };
            }

            private T Find<T>(string name) where T : FrameworkElement { return (T)root.FindName(name); }

            private void ConfigureNumber(TextBox input)
            {
                BoardMenus.AttachEditor(owner.board.Resources, input);
                input.GotKeyboardFocus += (s, e) => input.SelectAll();
                input.PreviewMouseLeftButtonDown += (s, e) =>
                {
                    if (!input.IsKeyboardFocusWithin) { e.Handled = true; input.Focus(); }
                };
            }

            private void ConfigureProgress()
            {
                Find<StackPanel>("Manual").Visibility = Visibility.Visible;
                ConfigureNumber(percent);
                progressCleared = task.HideScheduledProgress;
                slider.Value = task.ActualProgress;
                percent.Text = task.ManualProgress.HasValue || task.Done
                    ? task.ActualProgress.ToString(CultureInfo.InvariantCulture) : "";
                Find<Button>("ClearProgress").Click += (s, e) =>
                {
                    progressCleared = true;
                    percent.Clear();
                    RefreshClearProgress();
                    Find<TextBlock>("Error").Visibility = Visibility.Collapsed;
                };
                slider.ValueChanged += (s, e) =>
                {
                    if (!updating) percent.Text = slider.Value.ToString("0", CultureInfo.InvariantCulture);
                };
                percent.TextChanged += (s, e) =>
                {
                    progressCleared = percent.Text.Length == 0;
                    RefreshClearProgress();
                    int value;
                    if (!TryPercent(out value)) return;
                    updating = true;
                    slider.Value = value;
                    updating = false;
                };
            }

            private void RefreshClearProgress()
            {
                bool canClear = percent.Text.Length > 0 || (hasSchedule && !progressCleared);
                Find<Button>("ClearProgress").Visibility = !task.Done && canClear ? Visibility.Visible : Visibility.Collapsed;
            }

            private bool TryPercent(out int value)
            {
                if (percent.Text.Length == 0) { value = 0; return true; }
                return int.TryParse(percent.Text, NumberStyles.None, CultureInfo.InvariantCulture, out value)
                    && value >= 0 && value <= 100;
            }

            private void ConfigureWorkload()
            {
                Find<StackPanel>("CountProgress").Visibility = Visibility.Visible;
                Find<DockPanel>("Workload").Visibility = Visibility.Visible;
                var rows = Find<StackPanel>("WorkloadRows");
                var template = (DataTemplate)root.Resources["WorkloadRow"];
                shares = new TextBox[task.Children.Count];
                for (int i = 0; i < shares.Length; i++)
                {
                    var row = (DockPanel)template.LoadContent();
                    row.DataContext = task.Children[i];
                    rows.Children.Add(row);
                    var input = (TextBox)row.FindName("Share");
                    shares[i] = input;
                    ConfigureNumber(input);
                    input.TextChanged += (s, e) =>
                    {
                        if (updating) return;
                        Find<TextBlock>("Error").Visibility = Visibility.Collapsed;
                        ReadShares(false);
                    };
                }
                FillShares(false);
                Find<Button>("EvenSplit").Click += (s, e) => FillShares(true);
            }

            private void FillShares(bool even)
            {
                var values = task.WorkloadShares(even);
                updating = true;
                for (int i = 0; i < shares.Length; i++)
                    shares[i].Text = values[i].ToString("0.##", CultureInfo.InvariantCulture);
                updating = false;
                Find<TextBlock>("Error").Visibility = Visibility.Collapsed;
                ReadShares(false);
            }

            private void PreviewCompletedShare(decimal[] values)
            {
                decimal progress = values == null ? 0 : task.CompletedShare(values);
                Find<ProgressBar>("CountBar").Value = (double)progress;
                Find<TextBlock>("CountText").Text = "已完成 " + task.ChildProgress + "  ·  " +
                    (values == null ? "待分配" : progress.ToString("0.##", CultureInfo.InvariantCulture) + "%");
            }

            private decimal[] ReadShares(bool saving)
            {
                var values = new decimal[shares.Length];
                var label = Find<TextBlock>("Total");
                decimal total = 0;
                for (int i = 0; i < shares.Length; i++)
                {
                    decimal value;
                    if (!decimal.TryParse(shares[i].Text.Trim(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value)
                        || value > 100 || decimal.Round(value, 2) != value)
                    {
                        label.Text = "合计  —";
                        label.SetResourceReference(TextBlock.ForegroundProperty, "DangerText");
                        PreviewCompletedShare(null);
                        if (saving)
                        {
                            Error("占比请输入 0 到 100 的数字，最多保留两位小数。");
                            shares[i].BringIntoView();
                            shares[i].Focus();
                        }
                        return null;
                    }
                    values[i] = value;
                    total += value;
                }
                label.Text = "合计  " + total.ToString("0.##", CultureInfo.InvariantCulture) + "%";
                label.SetResourceReference(TextBlock.ForegroundProperty, total == 100 ? "Forest" : "DangerText");
                PreviewCompletedShare(total == 100 ? values : null);
                if (total == 100) return values;
                if (saving) Error("子项任务量占比合计必须为 100%，请调整后再保存。");
                return null;
            }

            private void Estimate()
            {
                Find<TextBlock>("StartHint").Visibility = start.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
                Find<TextBlock>("EndHint").Visibility = end.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
                Find<Button>("ClearDates").Visibility = start.Text.Length + end.Text.Length == 0 ? Visibility.Hidden : Visibility.Visible;
                var line = Find<TextBlock>("ExpectedText");
                var bar = Find<ProgressBar>("Expected");
                DateTime first, last;
                bar.Value = 0;
                hasSchedule = false;
                if (!MemoTask.ReadDate(start.Text.Trim(), out first) || !MemoTask.ReadDate(end.Text.Trim(), out last))
                    line.Text = "设置起止日期后自动计算";
                else if (first > last) line.Text = "结束日期早于开始日期";
                else
                {
                    hasSchedule = true;
                    int mask = owner.store.Options.Workdays;
                    int count = MemoTask.WorkingDays(first, last, mask);
                    bar.Value = MemoTask.Estimate(first, last, DateTime.Today, mask);
                    line.Text = count + " 个工作日  ·  " + bar.Value + "%";
                }
                if (!task.HasChildren) RefreshClearProgress();
            }

            private bool Error(string message)
            {
                var label = Find<TextBlock>("Error");
                label.Visibility = Visibility.Visible;
                label.Text = message;
                return false;
            }

            private bool SaveChanges()
            {
                if (string.IsNullOrWhiteSpace(title.Text)) return Error("请输入待办内容。");
                var next = task.Copy();
                if (!isChild)
                {
                    if (task.HasChildren)
                    {
                        var values = ReadShares(true);
                        if (values == null) return false;
                        next.ApplyWorkload(values);
                        next.SyncCompletionFromChildren();
                    }
                    else
                    {
                        int value;
                        if (!TryPercent(out value)) return Error("完成进度应为 0 到 100 的整数。");
                        if ((value == 100) != task.Done)
                            next = task.WithCompletion(value == 100, DateTime.UtcNow.Ticks);
                        if (value < 100) next.ManualProgress = percent.Text.Length == 0 ? null : (int?)value;
                    }
                    DateTime first = default(DateTime), last = default(DateTime);
                    bool hasStart = start.Text.Trim().Length > 0, hasEnd = end.Text.Trim().Length > 0;
                    if ((hasStart && !MemoTask.ReadDate(start.Text.Trim(), out first)) ||
                        (hasEnd && !MemoTask.ReadDate(end.Text.Trim(), out last)))
                        return Error("请选择日期或按 yyyy-MM-dd 格式输入。");
                    if (hasStart && hasEnd && last < first) return Error("结束日期不能早于开始日期。");
                    if (hasStart && hasEnd && MemoTask.WorkingDays(first, last, owner.store.Options.Workdays) == 0)
                        return Error("这段日期没有工作日，请调整日期或工作日设置。");
                    next.StartDate = hasStart ? MemoTask.DateText(first) : null;
                    next.EndDate = hasEnd ? MemoTask.DateText(last) : null;
                    // A schedule can show a 0% track even when no percentage was entered.
                    next.HideScheduledProgress = !task.HasChildren && next.Scheduled && progressCleared;
                }
                next.Text = title.Text.Trim();
                if (!owner.ChangeTask(task, next)) return Error("保存失败，请检查本地数据目录。");
                Close();
                return true;
            }
        }
    }
}
