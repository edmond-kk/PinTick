using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace PinTick
{
    internal sealed partial class BoardWindow
    {
        private MemoTask dragItem;
        private MemoTask dragParent;
        private Point dragStart;
        private Border dropLine;
        private ScrollViewer listScroll;
        private readonly DispatcherTimer dragScroll = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(45) };

        private void InitializeReordering()
        {
            dropLine = Find<Border>("DropLine");
            PreviewMouseMove += DragMoved;
            PreviewMouseLeftButtonUp += DragReleased;
            taskList.LostMouseCapture += (sender, e) =>
            {
                if (e.OriginalSource == taskList)
                    EndReorder();
            };
            Deactivated += (sender, e) => EndReorder();
            Closed += (sender, e) => EndReorder();
            dragScroll.Tick += (sender, e) => ScrollWhileDragging(Mouse.GetPosition(taskList));
        }

        private void BeginReorder(MemoTask task, Point start)
        {
            EndReorder();
            if (task == null || task.IsEditing)
                return;

            var parent = tasks.FirstOrDefault(root => root.HasChildren && root.Children.Contains(task));
            if ((parent == null ? taskList.Items.Count : parent.Children.Count) < 2)
                return;
            dragParent = parent;
            dragStart = start;
            dragItem = task;
        }

        private void DragMoved(object sender, MouseEventArgs e)
        {
            if (dragItem == null)
                return;
            if (e.LeftButton != MouseButtonState.Pressed)
            {
                EndReorder();
                return;
            }

            Point point = e.GetPosition(taskList);
            if (!taskList.IsMouseCaptured)
            {
                if (Math.Abs(point.Y - dragStart.Y) < SystemParameters.MinimumVerticalDragDistance)
                    return;
                if (!taskList.CaptureMouse())
                {
                    EndReorder();
                    return;
                }
                taskList.Focus();
                taskList.Cursor = Cursors.SizeNS;
                taskList.ForceCursor = true;
                listScroll = FindScrollViewer(taskList);
                if (listScroll != null && listScroll.ScrollableHeight > 0)
                    dragScroll.Start();
            }
            ShowInsertion(point);
            e.Handled = true;
        }

        private void DragReleased(object sender, MouseButtonEventArgs e)
        {
            if (dragItem == null)
                return;
            try
            {
                if (taskList.IsMouseCaptured)
                {
                    e.Handled = true;
                    int destination = ShowInsertion(e.GetPosition(taskList));
                    if (destination >= 0)
                        MoveTask(dragItem, dragParent, destination);
                }
            }
            finally
            {
                EndReorder();
            }
        }

        private void EndReorder()
        {
            if (dragItem == null)
                return;
            dragItem = null;
            dragParent = null;
            dragScroll.Stop();
            listScroll = null;
            dropLine.Visibility = Visibility.Collapsed;
            taskList.ClearValue(CursorProperty);
            taskList.ForceCursor = false;
            if (taskList.IsMouseCaptured)
                taskList.ReleaseMouseCapture();
        }

        private static ScrollViewer FindScrollViewer(DependencyObject root)
        {
            var viewer = root as ScrollViewer;
            if (viewer != null)
                return viewer;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            {
                viewer = FindScrollViewer(VisualTreeHelper.GetChild(root, i));
                if (viewer != null)
                    return viewer;
            }
            return null;
        }

        private void ScrollWhileDragging(Point point)
        {
            if (listScroll == null || !new Rect(taskList.RenderSize).Contains(point))
                return;
            const double edge = 22;
            if (point.Y < edge && listScroll.VerticalOffset > 0)
                listScroll.ScrollToVerticalOffset(listScroll.VerticalOffset - 10);
            else if (point.Y > taskList.ActualHeight - edge && listScroll.VerticalOffset < listScroll.ScrollableHeight)
                listScroll.ScrollToVerticalOffset(listScroll.VerticalOffset + 10);
            else
                return;
            taskList.UpdateLayout();
            ShowInsertion(point);
        }

        // Return the index in the sibling list after removing the dragged row.
        private int ShowInsertion(Point point)
        {
            dropLine.Visibility = Visibility.Collapsed;
            if (!new Rect(taskList.RenderSize).Contains(point))
                return -1;

            var result = VisualTreeHelper.HitTest(taskList, point);
            if (result == null)
                return -1;
            var hit = result.VisualHit;
            var group = ItemsControl.ContainerFromElement(taskList, hit) as ListBoxItem;
            FrameworkElement target = group;
            if (dragParent != null)
            {
                if (group == null || group.DataContext != dragParent)
                    return -1;
                // A nested row has its own item container inside the parent group.
                target = ItemsControl.ContainerFromElement(null, hit) as FrameworkElement;
                if (target == null || !dragParent.Children.Contains(target.DataContext as MemoTask))
                    return -1;
            }
            else if (target == null)
            {
                // The empty space below the final visible group is also a drop target.
                target = taskList.ItemContainerGenerator.ContainerFromIndex(taskList.Items.Count - 1) as FrameworkElement;
                if (target == null || point.Y < target.TranslatePoint(new Point(0, target.ActualHeight), taskList).Y)
                    return -1;
            }

            var anchor = target.DataContext as MemoTask;
            IList<MemoTask> siblings = dragParent == null ? (IList<MemoTask>)tasks : dragParent.Children;
            int from = siblings.IndexOf(dragItem);
            int to = siblings.IndexOf(anchor);
            if (from < 0 || to < 0)
                return -1;

            Point corner = target.TranslatePoint(new Point(), taskList);
            bool below = point.Y >= corner.Y + target.ActualHeight / 2;
            if (below)
                to++;
            if (from < to)
                to--;
            if (from == to)
                return -1;

            double lineY = corner.Y + (below ? target.ActualHeight : 0);
            Canvas.SetLeft(dropLine, corner.X);
            Canvas.SetTop(dropLine, Math.Max(0, Math.Min(taskList.ActualHeight - dropLine.Height, lineY - 1)));
            dropLine.Width = target.ActualWidth;
            dropLine.Visibility = Visibility.Visible;
            return to;
        }

        private void MoveTask(MemoTask task, MemoTask parent, int destination)
        {
            var reordered = parent == null ? tasks.ToList() : parent.Children.ToList();
            int from = reordered.IndexOf(task);
            if (from < 0 || from == destination || destination < 0 || destination >= reordered.Count)
                return;
            reordered.RemoveAt(from);
            reordered.Insert(destination, task);
            if (parent == null)
            {
                if (Commit(reordered, Topmost))
                    tasks.Move(from, destination);
            }
            else
            {
                var updated = parent.Copy();
                updated.Children = reordered;
                ChangeTask(parent, updated);
            }
        }
    }
}
