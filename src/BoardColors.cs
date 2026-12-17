using System;
using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace PinTick
{
    internal sealed class BoardColors
    {
        private static readonly Color Background = Color.FromRgb(26, 24, 21);
        private readonly ResourceDictionary custom = new ResourceDictionary();

        public BoardColors(FrameworkElement board)
        {
            board.Resources.MergedDictionaries.Add(custom);
        }

        public static Color Accent(string value)
        {
            uint rgb;
            if (value != null && value.Length == 7 && value[0] == '#' &&
                uint.TryParse(value.Substring(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out rgb))
            {
                return Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
            }
            return Color.FromRgb(237, 189, 101);
        }

        public void Apply(int percent, string value)
        {
            if (string.IsNullOrEmpty(value))
                Preview(percent, null);
            else
                Preview(percent, Accent(value));
        }

        public void Preview(int percent, Color? accent)
        {
            // A fully clear layered window would pass mouse clicks through the drag area.
            byte alpha = (byte)Math.Max(1, Math.Round(percent * 255 / 100.0));
            if (!accent.HasValue)
            {
                if (custom.Count > 1)
                    custom.Clear();
                Tint("Panel", Background, alpha);
                return;
            }

            Color panel = Blend(Background, accent.Value, .24);
            Color tone = LegibleAccent(accent.Value, panel);
            Color mark = Luminance(tone) > .179 ? Colors.Black : Colors.White;
            // Reuse the live brushes while dragging instead of rebuilding all board resources.
            Tint("Panel", panel, alpha);
            Tint("Forest", tone, 255);
            Tint("Sage", tone, 65);
            Tint("FocusRing", tone, 255);
            Tint("CheckLine", tone, 255);
            Tint("AccentText", mark, 255);
            Tint("Hover", tone, 30);
            Tint("EntryLine", tone, 100);
        }

        private static Color LegibleAccent(Color color, Color panel)
        {
            Color backdrop = Blend(panel, Colors.White, .25);
            Color tone = color;
            double background = Luminance(backdrop) + .05;
            for (int step = 0; step < 10; step++)
            {
                double foreground = Luminance(tone) + .05;
                if (foreground / background >= 3)
                    return tone;
                tone = Blend(color, Colors.White, (step + 1) * .1);
            }
            return tone;
        }

        private static double Luminance(Color color)
        {
            return .2126 * Linear(color.R) + .7152 * Linear(color.G) + .0722 * Linear(color.B);
        }

        private static double Linear(byte channel)
        {
            double amount = channel / 255.0;
            return amount <= .04045 ? amount / 12.92 : Math.Pow((amount + .055) / 1.055, 2.4);
        }

        private static Color Blend(Color first, Color second, double amount)
        {
            return Color.FromRgb(
                (byte)Math.Round(first.R + (second.R - first.R) * amount),
                (byte)Math.Round(first.G + (second.G - first.G) * amount),
                (byte)Math.Round(first.B + (second.B - first.B) * amount));
        }

        private void Tint(string key, Color color, byte alpha)
        {
            color.A = alpha;
            var brush = custom[key] as SolidColorBrush;
            if (brush == null || brush.IsFrozen)
                custom[key] = new SolidColorBrush(color);
            else if (brush.Color != color)
                brush.Color = color;
        }
    }
}
