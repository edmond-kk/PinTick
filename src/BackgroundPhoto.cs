using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shell;

namespace PinTick
{
    internal sealed partial class BoardWindow
    {
        private readonly ImageBrush photoBrush = new ImageBrush
        {
            ViewportUnits = BrushMappingMode.Absolute, Stretch = Stretch.Fill, TileMode = TileMode.None
        };
        private readonly DropShadowEffect photoShadow = new DropShadowEffect
        {
            BlurRadius = 4, ShadowDepth = 1, Opacity = .9
        };
        private PhotoLayout photo, draftPhoto;
        private BitmapSource photoImage, draftImage;
        private Grid photoEditor;
        private Border photoDrag;
        private Point panPoint;
        private string draftColor;
        private int draftOpacity;

        private void InitializePhoto()
        {
            photoEditor = Find<Grid>("PhotoEditor");
            photoDrag = Find<Border>("PhotoDrag");
            WindowChrome.SetIsHitTestVisibleInChrome(photoEditor, true);
            photoEditor.PreviewMouseWheel += (sender, e) =>
            {
                ZoomPhoto(e.GetPosition(photoEditor), e.Delta);
                e.Handled = true;
            };
            photoDrag.MouseLeftButtonDown += (sender, e) =>
            {
                panPoint = e.GetPosition(photoEditor);
                photoDrag.CaptureMouse();
                e.Handled = true;
            };
            photoDrag.MouseMove += (sender, e) =>
            {
                if (photoDrag.IsMouseCaptured && e.LeftButton == MouseButtonState.Pressed)
                {
                    var point = e.GetPosition(photoEditor);
                    PanPhoto(point - panPoint);
                    panPoint = point;
                }
            };
            photoDrag.MouseLeftButtonUp += (sender, e) => photoDrag.ReleaseMouseCapture();
            Find<Button>("PhotoCancel").Click += (sender, e) => EndPhotoEdit(false);
            Find<Button>("PhotoApply").Click += (sender, e) => EndPhotoEdit(true);
            if (state.Photo != null && state.Photo.Valid)
            {
                try
                {
                    photoImage = PhotoLayout.Load(state.Photo.FileName(store));
                    photo = state.Photo;
                }
                catch (Exception error)
                {
                    PhotoError("背景图片无法读取，请重新选择", error);
                }
            }
            RestoreAppearance();
        }

        internal void PhotoError(string message, Exception error)
        {
            var status = Find<TextBlock>("Status");
            status.Text = message;
            System.Windows.Automation.AutomationProperties.SetHelpText(status, error.Message);
            status.Visibility = Visibility.Visible;
        }

        private void DisplayPhoto(BitmapSource image, PhotoLayout layout, int opacity)
        {
            var surface = Find<Border>("PanelSurface");
            if (image == null)
            {
                photoBrush.ImageSource = null;
                surface.SetResourceReference(Border.BackgroundProperty, "Panel");
            }
            else
            {
                photoBrush.ImageSource = image;
                photoBrush.Viewport = layout.Viewport;
                photoBrush.Opacity = opacity / 100.0;
                surface.Background = photoBrush;
            }
            Find<Grid>("BoardHeader").Effect = Find<Grid>("BoardTasks").Effect =
                image == null ? null : photoShadow;
        }

        private void RestoreAppearance()
        {
            int opacity = forceOpaque && palette == null ? 100 : state.BackgroundOpacity;
            colors.Apply(opacity, state.AccentColor);
            DisplayPhoto(photoImage, photo, opacity);
        }

        private void PreviewAppearance(int opacity, Color? color, bool withPhoto)
        {
            colors.Preview(opacity, color);
            DisplayPhoto(withPhoto ? photoImage : null, photo, opacity);
        }

        private void BeginPhotoEdit(BitmapSource image, int opacity, string color, string preset)
        {
            draftImage = image;
            draftOpacity = opacity;
            draftColor = color;
            colors.Apply(opacity, color);
            SetEditingPhoto(true);
            draftPhoto = image == photoImage
                ? photo.Zoom(new Point(), 1)
                : PhotoLayout.CenteredCover(ImagePixels, board.RenderSize);
            draftPhoto.Preset = preset;
            DrawDraft();
            photoEditor.Focus();
        }

        private void SetEditingPhoto(bool editing)
        {
            photoEditor.Visibility = editing ? Visibility.Visible : Visibility.Collapsed;
            // Leave the live list in place, including the current scroll offset and expanded rows.
            Find<Grid>("BoardTasks").IsHitTestVisible = !editing;
            Find<StackPanel>("WindowControls").Visibility = editing ? Visibility.Hidden : Visibility.Visible;
            Find<StackPanel>("BoardFooter").Visibility = editing ? Visibility.Hidden : Visibility.Visible;
            Find<Border>("PhotoWarning").Visibility = Visibility.Collapsed;
            var chrome = WindowChrome.GetWindowChrome(this);
            chrome.CaptionHeight = editing ? 0 : 40;
            chrome.ResizeBorderThickness = new Thickness(editing ? 0 : 6);
        }

        private Size ImagePixels
        {
            get { return new Size(draftImage.PixelWidth, draftImage.PixelHeight); }
        }

        private void PanPhoto(Vector delta)
        {
            draftPhoto.X += delta.X;
            draftPhoto.Y += delta.Y;
            DrawDraft();
        }

        private void ZoomPhoto(Point point, int delta)
        {
            double min = Math.Min(board.ActualWidth / ImagePixels.Width, board.ActualHeight / ImagePixels.Height) * .05;
            double max = Math.Max(board.ActualWidth / ImagePixels.Width, board.ActualHeight / ImagePixels.Height) * 16;
            double scale = draftPhoto.Width / ImagePixels.Width;
            double next = Math.Max(min, Math.Min(max, scale * Math.Pow(1.12, delta / 120.0)));
            draftPhoto = draftPhoto.Zoom(point, next / scale);
            DrawDraft();
        }

        private void DrawDraft()
        {
            draftPhoto.KeepInReach(board.RenderSize);
            DisplayPhoto(draftImage, draftPhoto, draftOpacity == 0 ? 100 : draftOpacity);
            if (draftOpacity == 0)
                ShowPhotoWarning("背景完全透明，确认后将隐藏图片");
        }

        private void ShowPhotoWarning(string message)
        {
            Find<TextBlock>("PhotoMessage").Text = message;
            Find<Border>("PhotoWarning").Visibility = Visibility.Visible;
        }

        private void EndPhotoEdit(bool accept)
        {
            if (draftPhoto == null)
                return;
            photoDrag.ReleaseMouseCapture();
            draftPhoto.AllowGaps = !draftPhoto.Covers(board.RenderSize);
            if (accept && !SaveAppearance(draftPhoto, draftImage, draftOpacity, draftColor))
            {
                ShowPhotoWarning("保存失败，请重试或取消");
                return;
            }
            draftPhoto = null;
            draftImage = null;
            SetEditingPhoto(false);
            RestoreAppearance();
        }

        private bool SaveAppearance(PhotoLayout layout, BitmapSource image, int opacity, string color)
        {
            PhotoLayout previous = photo;
            bool added = image != null && image != photoImage;
            if (added)
            {
                layout.Id = Guid.NewGuid();
                try { layout.Store(store, image); }
                catch (Exception error)
                {
                    layout.Remove(store);
                    PhotoError("无法保存背景图片", error);
                    return false;
                }
            }

            // Publish the new file reference atomically with the rest of the settings.
            photo = layout;
            if (!Save(tasks.ToList(), Topmost, opacity, color))
            {
                photo = previous;
                if (added) layout.Remove(store);
                return false;
            }
            if (previous != null && image != photoImage)
                previous.Remove(store);
            photoImage = image;
            return true;
        }
    }
}
