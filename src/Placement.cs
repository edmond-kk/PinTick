using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace PinTick
{
    internal static class Placement
    {
        private const int LayoutVersion = 1;

        [StructLayout(LayoutKind.Sequential)]
        private struct Point
        {
            public int X, Y;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct Rect
        {
            public int Left, Top, Right, Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MonitorInfo
        {
            public int Size;
            public Rect Monitor, Work;
            public uint Flags;
        }

        [DllImport("user32.dll")]
        internal static extern bool GetWindowRect(IntPtr window, out Rect rect);

        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromPoint(Point point, uint flags);

        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromWindow(IntPtr window, uint flags);

        [DllImport("user32.dll")]
        private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

        [DllImport("shcore.dll")]
        private static extern int GetDpiForMonitor(IntPtr monitor, int kind, out uint dpiX, out uint dpiY);

        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr window, IntPtr insertAfter, int x, int y, int width, int height, uint flags);

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr window, uint attribute, ref int value, uint size);

        [DllImport("dwmapi.dll")]
        private static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out Rect rect, int size);

        internal static bool CoversMonitor(IntPtr window)
        {
            var info = new MonitorInfo { Size = Marshal.SizeOf(typeof(MonitorInfo)) };
            if (!GetMonitorInfo(MonitorFromWindow(window, 2), ref info)) return false;
            Rect bounds;
            if (DwmGetWindowAttribute(window, 9, out bounds, Marshal.SizeOf(typeof(Rect))) != 0 &&
                !GetWindowRect(window, out bounds)) return false;
            return bounds.Left <= info.Monitor.Left && bounds.Right >= info.Monitor.Right &&
                   bounds.Top <= info.Monitor.Top && bounds.Bottom >= info.Monitor.Bottom;
        }

        public static void BesideOwner(Window window)
        {
            var owner = new WindowInteropHelper(window.Owner).Handle;
            var handle = new WindowInteropHelper(window).Handle;
            var monitor = MonitorFromWindow(owner, 2);
            var info = new MonitorInfo { Size = Marshal.SizeOf(typeof(MonitorInfo)) };
            Rect board;
            if (!GetWindowRect(owner, out board) || !GetMonitorInfo(monitor, ref info))
                return;
            uint dpiX, dpiY;
            if (GetDpiForMonitor(monitor, 0, out dpiX, out dpiY) != 0)
                dpiX = dpiY = 96;
            int width = (int)Math.Ceiling(window.Width * dpiX / 96);
            int height = (int)Math.Ceiling(window.Height * dpiY / 96);
            int right = info.Work.Right - board.Right;
            int left = board.Left - info.Work.Left;
            int x = right >= width || right >= left ? board.Right : board.Left - width;
            int y = board.Top - (int)(12 * dpiY / 96);
            x = Math.Max(info.Work.Left, Math.Min(x, info.Work.Right - width));
            y = Math.Max(info.Work.Top, Math.Min(y, info.Work.Bottom - height));
            SetWindowPos(handle, IntPtr.Zero, x, y, width, height, 0x0014);
        }

        public static void Restore(Window window, WindowBounds bounds)
        {
            var handle = new WindowInteropHelper(window).Handle;
            int rounded = 2;
            DwmSetWindowAttribute(handle, 33, ref rounded, sizeof(int));

            var point = bounds == null ? new Point() : new Point { X = bounds.X, Y = bounds.Y };
            IntPtr monitor = MonitorFromPoint(point, 2);
            var info = new MonitorInfo { Size = Marshal.SizeOf(typeof(MonitorInfo)) };
            if (!GetMonitorInfo(monitor, ref info))
                return;

            uint dpiX, dpiY;
            if (GetDpiForMonitor(monitor, 0, out dpiX, out dpiY) != 0)
                dpiX = dpiY = 96;

            bool restoreSize = bounds != null && bounds.LayoutVersion == LayoutVersion;
            double width = ReadSize(restoreSize ? bounds.Width : window.Width, window.Width, window.MinWidth);
            double height = ReadSize(restoreSize ? bounds.Height : window.Height, window.Height, window.MinHeight);
            int pixelWidth = Math.Min((int)Math.Round(width * dpiX / 96), info.Work.Right - info.Work.Left);
            int pixelHeight = Math.Min((int)Math.Round(height * dpiY / 96), info.Work.Bottom - info.Work.Top);
            int x = bounds == null ? info.Work.Right - pixelWidth - 24 : bounds.X;
            int y = bounds == null ? info.Work.Top + 30 : bounds.Y;
            x = Math.Max(info.Work.Left, Math.Min(x, info.Work.Right - pixelWidth));
            y = Math.Max(info.Work.Top, Math.Min(y, info.Work.Bottom - pixelHeight));

            const uint noZOrderOrActivate = 0x0014;
            SetWindowPos(handle, IntPtr.Zero, x, y, pixelWidth, pixelHeight, noZOrderOrActivate);
        }

        private static double ReadSize(double stored, double fallback, double minimum)
        {
            return double.IsNaN(stored) || double.IsInfinity(stored) || stored > 10000
                ? fallback : Math.Max(stored, minimum);
        }

        public static WindowBounds Capture(Window window)
        {
            Rect rect;
            if (window.WindowState != WindowState.Normal ||
                !GetWindowRect(new WindowInteropHelper(window).Handle, out rect))
                return null;

            return new WindowBounds
            {
                X = rect.Left,
                Y = rect.Top,
                Width = window.ActualWidth,
                Height = window.ActualHeight,
                LayoutVersion = LayoutVersion
            };
        }

        public static bool Same(WindowBounds first, WindowBounds second)
        {
            return first == second || (first != null && second != null &&
                first.X == second.X && first.Y == second.Y && first.LayoutVersion == second.LayoutVersion &&
                Math.Abs(first.Width - second.Width) < 0.5 && Math.Abs(first.Height - second.Height) < 0.5);
        }
    }
}
