using System;
using System.Windows;
using System.Windows.Media;

namespace PinTick
{
    // Overlay the actual progress bar without reserving any of its width for the tick.
    public sealed class PlanMarker : FrameworkElement
    {
        public static readonly DependencyProperty PercentProperty = DependencyProperty.Register(
            "Percent", typeof(int), typeof(PlanMarker),
            new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.AffectsRender));

        public int Percent
        {
            get { return (int)GetValue(PercentProperty); }
            set { SetValue(PercentProperty, value); }
        }

        protected override void OnRender(DrawingContext dc)
        {
            if (ActualWidth < 4) return;
            double x = Math.Max(2, Math.Min(ActualWidth - 2, Math.Round(ActualWidth * Percent / 100.0)));
            double y = ActualHeight / 2;
            dc.DrawRoundedRectangle(Brushes.Black, null, new Rect(x - 2, y - 6, 4, 12), 2, 2);
            dc.DrawRoundedRectangle(Brushes.White, null, new Rect(x - 1, y - 5, 2, 10), 1, 1);
        }
    }
}
