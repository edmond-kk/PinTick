using System;
using System.Runtime.InteropServices;
using System.Windows;

namespace PinTick
{
    internal sealed partial class BoardWindow
    {
        private Placement.Rect sizeOrigin;
        private Size sizeInDips;
        private PhotoLayout photoOrigin;
        private int resizeEdge;

        // WM_SIZING supplies the dragged edge and a mutable rectangle in physical pixels.
        private bool HandleResize(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam)
        {
            const int SysCommand = 0x112, EnterMove = 0x231, Sizing = 0x214, ExitMove = 0x232;
            if (draftPhoto != null && message == SysCommand)
            {
                int command = wParam.ToInt32() & 0xfff0;
                return command == 0xf000 || command == 0xf010 || command == 0xf030;
            }
            if (message == EnterMove)
            {
                resizeEdge = 0;
                sizeInDips = board.RenderSize;
                photoOrigin = photo;
                if (!Placement.GetWindowRect(hwnd, out sizeOrigin) ||
                    sizeOrigin.Right <= sizeOrigin.Left || sizeOrigin.Bottom <= sizeOrigin.Top)
                    sizeInDips = new Size();
            }
            else if (message == Sizing && sizeInDips.Width > 0 && sizeInDips.Height > 0)
            {
                resizeEdge = wParam.ToInt32();
                var rect = (Placement.Rect)Marshal.PtrToStructure(lParam, typeof(Placement.Rect));
                bool corner = IsCorner(resizeEdge);
                if (corner)
                {
                    LockAspect(ref rect, resizeEdge, sizeOrigin, sizeInDips, new Size(MinWidth, MinHeight));
                    Marshal.StructureToPtr(rect, lParam, false);
                }
                UpdateResizedPhoto(rect);
                return corner;
            }
            else if (message == ExitMove)
            {
                Placement.Rect final;
                if (resizeEdge != 0 && Placement.GetWindowRect(hwnd, out final))
                    UpdateResizedPhoto(final);
                photoOrigin = null;
                sizeInDips = new Size();
                resizeEdge = 0;
                QueuePlacementSave();
            }
            return false;
        }

        private static bool IsCorner(int edge)
        {
            return edge == 4 || edge == 5 || edge == 7 || edge == 8;
        }

        private static bool FromLeft(int edge) { return edge == 1 || edge == 4 || edge == 7; }
        private static bool FromTop(int edge) { return edge == 3 || edge == 4 || edge == 5; }

        private static void LockAspect(ref Placement.Rect rect, int edge, Placement.Rect origin, Size dips, Size minimum)
        {
            double w = origin.Right - origin.Left, h = origin.Bottom - origin.Top;
            double dx = rect.Right - rect.Left - w, dy = rect.Bottom - rect.Top - h;
            // Project the pointer's movement onto the diagonal, keeping the opposite corner fixed.
            double scale = 1 + (dx * w + dy * h) / (w * w + h * h);
            scale = Math.Max(scale, Math.Max(minimum.Width / dips.Width, minimum.Height / dips.Height));
            int width = (int)Math.Round(w * scale), height = (int)Math.Round(h * scale);
            rect = origin;
            if (FromLeft(edge)) rect.Left = origin.Right - width;
            else rect.Right = origin.Left + width;
            if (FromTop(edge)) rect.Top = origin.Bottom - height;
            else rect.Bottom = origin.Top + height;
        }

        private void UpdateResizedPhoto(Placement.Rect rect)
        {
            if (photoOrigin == null)
                return;
            double width = sizeInDips.Width * (rect.Right - rect.Left) / (sizeOrigin.Right - sizeOrigin.Left);
            double height = sizeInDips.Height * (rect.Bottom - rect.Top) / (sizeOrigin.Bottom - sizeOrigin.Top);
            if (width <= 0 || height <= 0)
                return;
            photo = photoOrigin.Resize(sizeInDips, new Size(width, height), FromLeft(resizeEdge),
                                      FromTop(resizeEdge), IsCorner(resizeEdge));
            photoBrush.Viewport = photo.Viewport;
        }
    }
}
