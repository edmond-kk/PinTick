using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace PinTick
{
    internal sealed partial class BoardWindow
    {
        private sealed partial class TaskEditor
        {
            private Popup CalendarFor(TextBox field)
            {
                var popup = new Popup { PlacementTarget = field, Placement = PlacementMode.Bottom,
                    VerticalOffset = 9, AllowsTransparency = true, StaysOpen = false };
                var card = new Border { CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1),
                    Padding = new Thickness(12), Width = 258 };
                card.Resources.MergedDictionaries.Add(owner.board.Resources);
                card.SetResourceReference(Border.BackgroundProperty, "PaletteSurface");
                card.SetResourceReference(Border.BorderBrushProperty, "EntryLine");
                var panel = new StackPanel();
                TextBlock.SetFontSize(panel, 12);
                panel.SetResourceReference(TextBlock.ForegroundProperty, "Ink");
                card.Child = panel;
                popup.Child = card;
                DateTime selected;
                bool hasDate = MemoTask.ReadDate(field.Text, out selected);
                DateTime day = hasDate ? selected : DateTime.Today;
                DateTime other;
                if (!hasDate && MemoTask.ReadDate(field == end ? start.Text : end.Text, out other)) day = other;
                DateTime month = new DateTime(day.Year, day.Month, 1);
                Action<DateTime?> pick = value =>
                {
                    field.Text = value.HasValue ? MemoTask.DateText(value.Value) : "";
                    popup.IsOpen = false;
                };
                var header = new DockPanel();
                var previous = CalendarButton("‹", 30);
                var next = CalendarButton("›", 30);
                previous.FontSize = next.FontSize = 19;
                DockPanel.SetDock(next, Dock.Right);
                header.Children.Add(previous);
                header.Children.Add(next);
                var caption = new TextBlock { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                header.Children.Add(caption);
                panel.Children.Add(header);
                var week = new UniformGrid { Rows = 1, Margin = new Thickness(0, 6, 0, 6) };
                for (int i = 0; i < 7; i++)
                {
                    var label = new TextBlock { Text = "一二三四五六日"[i].ToString(), HorizontalAlignment = HorizontalAlignment.Center };
                    label.Opacity = (owner.store.Options.Workdays & (1 << i)) != 0 ? .86 : .42;
                    week.Children.Add(label);
                }
                panel.Children.Add(week);
                var days = new UniformGrid { Rows = 6, Columns = 7 };
                panel.Children.Add(days);
                Action render = () =>
                {
                    caption.Text = month.ToString("yyyy 年 M 月");
                    previous.IsEnabled = month.Year > 1 || month.Month != 1;
                    next.IsEnabled = month.Year < 9999 || month.Month != 12;
                    days.Children.Clear();
                    for (int i = 0; i < ((int)month.DayOfWeek + 6) % 7; i++) days.Children.Add(new Border());
                    for (int i = 0; i < DateTime.DaysInMonth(month.Year, month.Month); i++)
                    {
                        var date = month.AddDays(i);
                        var button = CalendarButton(date.Day.ToString(), 31);
                        if (hasDate && date == selected)
                        {
                            button.SetResourceReference(BackgroundProperty, "Forest");
                            button.SetResourceReference(ForegroundProperty, "AccentText");
                        }
                        else if (date == DateTime.Today) button.SetResourceReference(ForegroundProperty, "Forest");
                        else if ((owner.store.Options.Workdays & (1 << (((int)date.DayOfWeek + 6) % 7))) == 0)
                            button.Opacity = .55;
                        button.Click += (s, e) => pick(date);
                        days.Children.Add(button);
                    }
                };
                previous.Click += (s, e) => { month = month.AddMonths(-1); render(); };
                next.Click += (s, e) => { month = month.AddMonths(1); render(); };
                var footer = new Grid { Margin = new Thickness(0, 7, 0, 0) };
                var clear = CalendarButton("清除", 48);
                clear.HorizontalAlignment = HorizontalAlignment.Left;
                clear.Click += (s, e) => pick(null);
                var today = CalendarButton("今天", 48);
                today.SetResourceReference(ForegroundProperty, "Forest");
                today.HorizontalAlignment = HorizontalAlignment.Right;
                today.Click += (s, e) => pick(DateTime.Today);
                footer.Children.Add(clear);
                footer.Children.Add(today);
                panel.Children.Add(footer);
                render();
                card.PreviewKeyDown += (s, e) => { if (e.Key == Key.Escape) { e.Handled = true; popup.IsOpen = false; } };
                popup.Opened += (s, e) => today.Focus();
                return popup;
            }

            private Button CalendarButton(string text, double width)
            {
                return new Button { Content = text, Width = width, Height = 28, FontSize = 12,
                    Style = (Style)owner.board.Resources["IconButton"] };
            }
        }
    }
}
