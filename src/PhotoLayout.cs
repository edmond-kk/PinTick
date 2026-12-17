using System;
using System.IO;
using System.Runtime.Serialization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace PinTick
{
    // Position and size are in window-local DIPs. Never crop the saved bitmap.
    [DataContract]
    internal sealed class PhotoLayout
    {
        [DataMember] public Guid Id;
        [DataMember] public double X;
        [DataMember] public double Y;
        [DataMember] public double Width;
        [DataMember] public double Height;
        [DataMember(EmitDefaultValue = false)] public bool AllowGaps;
        [DataMember(EmitDefaultValue = false)] public string Preset;

        public Rect Viewport { get { return new Rect(X, Y, Width, Height); } }

        public bool Valid
        {
            get
            {
                return Id != Guid.Empty && Width > 0 && Height > 0 && Width < 1e8 && Height < 1e8 &&
                       Math.Abs(X) < 1e8 && Math.Abs(Y) < 1e8;
            }
        }

        public static PhotoLayout CenteredCover(Size image, Size window)
        {
            double scale = Math.Max(window.Width / image.Width, window.Height / image.Height);
            double w = image.Width * scale, h = image.Height * scale;
            return new PhotoLayout { X = (window.Width - w) / 2, Y = (window.Height - h) / 2,
                                     Width = w, Height = h };
        }

        public PhotoLayout Zoom(Point anchor, double factor)
        {
            return new PhotoLayout { Id = Id, Preset = Preset, AllowGaps = AllowGaps, X = anchor.X + (X - anchor.X) * factor,
                Y = anchor.Y + (Y - anchor.Y) * factor, Width = Width * factor, Height = Height * factor };
        }

        public bool Covers(Size window)
        {
            return X <= .5 && Y <= .5 && X + Width >= window.Width - .5 && Y + Height >= window.Height - .5;
        }

        public void KeepInReach(Size window)
        {
            double x = Math.Min(16, Width / 2), y = Math.Min(16, Height / 2);
            X = Math.Max(x - Width, Math.Min(X, window.Width - x));
            Y = Math.Max(y - Height, Math.Min(Y, window.Height - y));
        }

        public PhotoLayout Resize(Size from, Size to, bool left, bool top, bool corner)
        {
            // Remember deliberate gaps even when a smaller window temporarily hides them.
            if (corner)
            {
                double scale = to.Width / from.Width;
                if (!AllowGaps)
                    scale = Math.Max(scale, to.Height / from.Height);
                return Zoom(new Point(), scale);
            }

            // Dragging an edge keeps the opposite edge fixed. Only scale to extend a full background.
            double factor = AllowGaps ? 1 : Math.Max(1, Math.Max(to.Width / Width, to.Height / Height));
            var result = Zoom(new Point(from.Width / 2, from.Height / 2), factor);
            if (left) result.X += to.Width - from.Width;
            if (top) result.Y += to.Height - from.Height;
            if (!AllowGaps)
            {
                result.X = Math.Max(to.Width - result.Width, Math.Min(0, result.X));
                result.Y = Math.Max(to.Height - result.Height, Math.Min(0, result.Y));
            }
            return result;
        }

        public string FileName(MemoStore store)
        {
            return Path.Combine(Path.GetDirectoryName(store.FilePath), "background-" + Id.ToString("N") + ".png");
        }

        public static BitmapSource Load(string path)
        {
            using (var file = File.OpenRead(path))
            {
                // Read dimensions before decoding to bound memory on large photos.
                var frame = BitmapFrame.Create(file, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
                int w = frame.PixelWidth, h = frame.PixelHeight;
                int orientation = 1;
                try
                {
                    var meta = frame.Metadata as BitmapMetadata;
                    if (meta != null && meta.Format == "jpg")
                        orientation = Convert.ToInt32(meta.GetQuery("/app1/ifd/{ushort=274}"));
                }
                catch (NotSupportedException) { }
                file.Position = 0;
                var image = new BitmapImage();
                image.BeginInit();
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.StreamSource = file;
                if (w >= h && w > 4096) image.DecodePixelWidth = 4096;
                if (h > w && h > 4096) image.DecodePixelHeight = 4096;
                if (orientation == 3 || orientation == 4) image.Rotation = Rotation.Rotate180;
                if (orientation == 5 || orientation == 6) image.Rotation = Rotation.Rotate90;
                if (orientation == 7 || orientation == 8) image.Rotation = Rotation.Rotate270;
                image.EndInit();
                image.Freeze();
                if (orientation == 2 || orientation == 4 || orientation == 5 || orientation == 7)
                {
                    var flipped = new TransformedBitmap(image, new ScaleTransform(-1, 1));
                    flipped.Freeze();
                    return flipped;
                }
                return image;
            }
        }

        public void Store(MemoStore store, BitmapSource image)
        {
            string path = FileName(store);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(image));
            using (var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                encoder.Save(file);
        }

        public void Remove(MemoStore store)
        {
            try { File.Delete(FileName(store)); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
