using System;
using System.Globalization;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace PinTick
{
    internal sealed class AccentPicker : Window
    {
        private static readonly ImageBrush spectrum = CreateSpectrum();
        private const double PanelHeight = 460;
        private static readonly string[] Models = { "GPT", "Claude", "DeepSeek", "Gemini" };
        private readonly Grid root;
        private readonly Canvas wheel, brightness, opacityTrack;
        private readonly Ellipse wheelMarker, lightMarker, opacityMarker;
        private readonly TextBox hexInput;
        private readonly Button apply, reset;
        private readonly SolidColorBrush current = new SolidColorBrush();
        private readonly LinearGradientBrush ramp = new LinearGradientBrush(Colors.Black, Colors.White, 0);
        private readonly LinearGradientBrush opacityRamp = new LinearGradientBrush(Colors.Transparent, Colors.White, 0);
        private readonly Action<int, Color?, bool> preview;
        private double hue, saturation, value;
        private bool updatingText;

        public string AccentValue { get; private set; }
        public int BackgroundOpacity { get; private set; }

        public BitmapSource Photo { get; private set; }
        public string Preset { get; private set; }
        public bool EditingPhoto { get; private set; }

        public AccentPicker(ResourceDictionary theme, string initial, int opacity, BitmapSource photo,
                            PhotoLayout layout, Action<int, Color?, bool> preview)
        {
            var original = BoardColors.Accent(initial);
            Title = "外观";
            Width = 260;
            Height = PanelHeight;
            ResizeMode = ResizeMode.NoResize;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ShowInTaskbar = false;
            SourceInitialized += (sender, e) => Placement.BesideOwner(this);
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Palette.xaml"))
                root = (Grid)XamlReader.Load(stream);
            root.Resources.MergedDictionaries.Add(theme);
            Content = root;

            wheel = Find<Canvas>("Wheel");
            brightness = Find<Canvas>("Brightness");
            opacityTrack = Find<Canvas>("OpacityTrack");
            wheelMarker = Find<Ellipse>("WheelMarker");
            lightMarker = Find<Ellipse>("LightMarker");
            opacityMarker = Find<Ellipse>("OpacityMarker");
            hexInput = Find<TextBox>("HexInput");
            BoardMenus.AttachEditor(theme, hexInput);
            apply = Find<Button>("Apply");
            Photo = photo;
            if (photo != null)
            {
                if (layout.Preset == null)
                    layout.Preset = IdentifyLegacyPhoto(photo);
                Preset = layout.Preset;
            }
            UpdateSkin();
            var picker = Find<Button>("SkinPicker");
            Find<Button>("Credits").Click += (s, e) => Find<Popup>("CreditPanel").IsOpen = true;
            picker.Click += (sender, e) => SkinMenu(theme, picker).IsOpen = true;
            picker.PreviewKeyDown += (sender, e) =>
            {
                if (e.Key != Key.Down && e.Key != Key.F4) return;
                e.Handled = true;
                SkinMenu(theme, picker).IsOpen = true;
            };
            Find<Button>("EditPhoto").Click += (sender, e) => BeginPhotoEdit();
            reset = Find<Button>("ResetAccent");
            reset.Click += (sender, e) =>
            {
                SetOpacity(MemoState.DefaultOpacity);
                SetColor(BoardColors.Accent(null), true, true);
            };
            Find<Ellipse>("Spectrum").Fill = spectrum;
            Find<Ellipse>("Original").Fill = new SolidColorBrush(original);
            Find<Ellipse>("Current").Fill = wheelMarker.Fill = lightMarker.Fill = current;
            Find<Border>("Ramp").Background = ramp;
            Find<Border>("OpacityRamp").Background = opacityRamp;
            Find<Grid>("Swatches").MouseLeftButtonDown += (sender, e) =>
            {
                e.Handled = true;
                SetColor(original, true, string.IsNullOrEmpty(initial));
            };
            Find<Grid>("Header").MouseLeftButtonDown += (sender, e) =>
            {
                if (e.LeftButton == MouseButtonState.Pressed && !Find<Border>("HexBox").IsMouseOver)
                    DragMove();
            };
            ConnectDrag(wheel);
            ConnectDrag(brightness);
            ConnectDrag(opacityTrack);
            hexInput.TextChanged += (sender, e) => ReadHex();
            Find<Button>("Cancel").Click += (sender, e) => Close();
            apply.Click += (sender, e) => DialogResult = true;
            PreviewKeyDown += PickerKey;
            SetOpacity(opacity);
            SetColor(original, true, string.IsNullOrEmpty(initial));
            this.preview = preview;
        }

        private string SkinName
        {
            get { return Photo == null ? "无" : Array.IndexOf(Models, Preset) >= 0 ? Preset : "本地"; }
        }

        private void UpdateSkin()
        {
            Find<TextBlock>("SkinName").Text = SkinName;
            Find<Button>("EditPhoto").Visibility = Photo == null ? Visibility.Collapsed : Visibility.Visible;
        }

        private ContextMenu SkinMenu(ResourceDictionary theme, Button picker)
        {
            var menu = BoardMenus.Create(theme, picker, PlacementMode.Bottom);
            menu.HorizontalOffset = -8;
            menu.VerticalOffset = -5;
            menu.Width = picker.ActualWidth + 16;
            AddChoice(menu, "无", () =>
            {
                Photo = null;
                Preset = null;
                UpdateSkin();
                UpdatePreview();
            });
            foreach (var model in Models)
            {
                AddChoice(menu, model, () =>
                {
                    if (Preset == model && Photo != null)
                        BeginPhotoEdit();
                    else
                        SelectPhoto(() => LoadPreset(model), model);
                });
            }
            AddChoice(menu, "本地", ChoosePhoto);
            return menu;
        }

        private void AddChoice(ContextMenu menu, string name, Action choose)
        {
            var item = new MenuItem { Header = name, MinWidth = 0, FontSize = 12 };
            if (name == SkinName)
            {
                item.SetResourceReference(ForegroundProperty, "Forest");
                item.SetResourceReference(MenuItem.BackgroundProperty, "Sage");
            }
            item.Click += (sender, e) =>
            {
                menu.IsOpen = false;
                Find<TextBlock>("PhotoError").Visibility = Visibility.Collapsed;
                Height = PanelHeight;
                choose();
            };
            menu.Items.Add(item);
        }

        private static BitmapSource LoadPreset(string name)
        {
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Wallpapers." + name + ".png"))
            {
                var image = new BitmapImage();
                image.BeginInit();
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.StreamSource = stream;
                image.EndInit();
                image.Freeze();
                return image;
            }
        }

        // Earlier builds stored the full PNG without a model name. Compare decoded pixels
        // once, since the PNG encoder may change the file bytes when saving a preset.
        private static string IdentifyLegacyPhoto(BitmapSource image)
        {
            foreach (var name in Models)
            {
                var preset = LoadPreset(name);
                if (image.PixelWidth != preset.PixelWidth || image.PixelHeight != preset.PixelHeight)
                    continue;
                var left = new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
                var right = new FormatConvertedBitmap(preset, PixelFormats.Bgra32, null, 0);
                int stride = image.PixelWidth * 4;
                var a = new byte[stride];
                var b = new byte[stride];
                bool matches = true;
                for (int y = 0; y < image.PixelHeight && matches; y++)
                {
                    var row = new Int32Rect(0, y, image.PixelWidth, 1);
                    left.CopyPixels(row, a, stride, 0);
                    right.CopyPixels(row, b, stride, 0);
                    for (int i = 0; i < stride; i++)
                        if (a[i] != b[i]) { matches = false; break; }
                }
                if (matches) return name;
            }
            return "";
        }

        private void ChoosePhoto()
        {
            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Title = "选择背景图片",
                Filter = "图片|*.jpg;*.jpeg;*.png;*.bmp;*.gif;*.tif;*.tiff;*.webp|所有文件|*.*",
                CheckFileExists = true
            };
            if (dialog.ShowDialog(this) != true)
                return;
            SelectPhoto(() => PhotoLayout.Load(dialog.FileName), "");
        }

        private void SelectPhoto(Func<BitmapSource> load, string preset)
        {
            try { Photo = load(); }
            catch (Exception error)
            {
                var message = Find<TextBlock>("PhotoError");
                System.Windows.Automation.AutomationProperties.SetHelpText(message, error.Message);
                message.Visibility = Visibility.Visible;
                Height = PanelHeight + 20;
                return;
            }
            Preset = preset;
            BeginPhotoEdit();
        }

        private void BeginPhotoEdit()
        {
            EditingPhoto = true;
            DialogResult = true;
        }

        private T Find<T>(string name) where T : FrameworkElement
        {
            return (T)root.FindName(name);
        }

        private void ConnectDrag(Canvas control)
        {
            control.MouseLeftButtonDown += (sender, e) =>
            {
                control.Focus();
                control.CaptureMouse();
                Pick(control, e.GetPosition(control));
                e.Handled = true;
            };
            control.MouseMove += (sender, e) =>
            {
                if (control.IsMouseCaptured && e.LeftButton == MouseButtonState.Pressed)
                    Pick(control, e.GetPosition(control));
            };
            control.MouseLeftButtonUp += (sender, e) =>
            {
                if (control.IsMouseCaptured)
                {
                    Pick(control, e.GetPosition(control));
                    control.ReleaseMouseCapture();
                }
            };
        }

        private void Pick(Canvas control, Point point)
        {
            if (control == opacityTrack)
            {
                SetOpacity((int)Math.Round(100 * point.X / opacityTrack.Width));
                return;
            }
            if (control == wheel)
            {
                double radius = wheel.Width / 2;
                double x = point.X - radius, y = point.Y - radius;
                saturation = Math.Min(1, Math.Sqrt(x * x + y * y) / radius);
                if (saturation > 0)
                    hue = Angle(x, y);
            }
            else
                value = Math.Max(0, Math.Min(1, point.X / brightness.Width));
            RefreshColor(true);
        }

        private void PickerKey(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
                Close();
            else if (e.Key == Key.Enter && !(Keyboard.FocusedElement is Button))
            {
                if (apply.IsEnabled)
                    DialogResult = true;
            }
            else if ((wheel.IsKeyboardFocused || brightness.IsKeyboardFocused || opacityTrack.IsKeyboardFocused) &&
                     (e.Key == Key.Left || e.Key == Key.Right || e.Key == Key.Up || e.Key == Key.Down))
            {
                int step = e.Key == Key.Left || e.Key == Key.Down ? -1 : 1;
                if (opacityTrack.IsKeyboardFocused)
                {
                    SetOpacity(BackgroundOpacity + step);
                    e.Handled = true;
                    return;
                }
                if (brightness.IsKeyboardFocused)
                    value = Math.Max(0, Math.Min(1, value + step * .01));
                else if (e.Key == Key.Left || e.Key == Key.Right)
                    hue = (hue + step * 2 + 360) % 360;
                else
                    saturation = Math.Max(0, Math.Min(1, saturation + step * .01));
                RefreshColor(true);
            }
            else
                return;
            e.Handled = true;
        }

        private static string Hex(Color color)
        {
            return string.Format("#{0:X2}{1:X2}{2:X2}", color.R, color.G, color.B);
        }

        private void ReadHex()
        {
            if (updatingText)
                return;
            string text = hexInput.Text;
            if (text.StartsWith("#", StringComparison.Ordinal))
                text = text.Substring(1);
            int rgb;
            if (text.Length == 6 && int.TryParse(text, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out rgb))
                SetColor(Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb), false);
            else
            {
                apply.IsEnabled = false;
                Find<Border>("HexBox").SetResourceReference(Border.BorderBrushProperty, "DangerText");
            }
        }

        private void SetColor(Color color, bool writeText, bool useDefault = false)
        {
            double r = color.R, g = color.G, b = color.B;
            double max = Math.Max(r, Math.Max(g, b));
            double span = max - Math.Min(r, Math.Min(g, b));
            value = max / 255;
            saturation = max == 0 ? 0 : span / max;
            if (span > 0)
            {
                double sector = max == r ? (g - b) / span :
                                max == g ? 2 + (b - r) / span : 4 + (r - g) / span;
                hue = (sector * 60 + 360) % 360;
            }
            RefreshColor(writeText, useDefault);
        }

        private void SetOpacity(int percent)
        {
            percent = Math.Max(0, Math.Min(100, percent));
            if (percent == BackgroundOpacity && preview != null)
                return;
            BackgroundOpacity = percent;
            Canvas.SetLeft(opacityMarker, opacityTrack.Width * percent / 100.0 - opacityMarker.Width / 2);
            Find<TextBlock>("OpacityPercent").Text = percent + "%";
            UpdatePreview();
        }

        private void UpdatePreview()
        {
            reset.IsEnabled = AccentValue != null || BackgroundOpacity != MemoState.DefaultOpacity;
            opacityMarker.Fill = new SolidColorBrush(Color.FromArgb(
                (byte)Math.Round(BackgroundOpacity * 2.55), current.Color.R, current.Color.G, current.Color.B));
            if (preview != null)
                preview(BackgroundOpacity, AccentValue == null ? (Color?)null : current.Color, Photo != null);
        }

        private void RefreshColor(bool writeText, bool useDefault = false)
        {
            double angle = hue * Math.PI / 180, radius = wheel.Width / 2;
            Canvas.SetLeft(wheelMarker, radius * (1 + saturation * Math.Sin(angle)) - wheelMarker.Width / 2);
            Canvas.SetTop(wheelMarker, radius * (1 - saturation * Math.Cos(angle)) - wheelMarker.Height / 2);
            Canvas.SetLeft(lightMarker, brightness.Width * value - lightMarker.Width / 2);
            Find<TextBlock>("BrightnessPercent").Text = Math.Round(value * 100) + "%";
            ramp.GradientStops[1].Color = FromHsv(hue, saturation, 1);
            var color = FromHsv(hue, saturation, value);
            if (!apply.IsEnabled)
            {
                apply.IsEnabled = true;
                Find<Border>("HexBox").SetResourceReference(Border.BorderBrushProperty, "Line");
            }
            if (writeText)
            {
                updatingText = true;
                hexInput.Text = Hex(color);
                updatingText = false;
            }
            // The default theme has a neutral panel. A custom gold tint can use the same RGB.
            if (color == current.Color && useDefault == (AccentValue == null))
                return;
            current.Color = color;
            opacityRamp.GradientStops[0].Color = Color.FromArgb(0, color.R, color.G, color.B);
            opacityRamp.GradientStops[1].Color = color;
            AccentValue = useDefault ? null : Hex(color);
            UpdatePreview();
        }

        private static double Angle(double x, double y)
        {
            return (Math.Atan2(x, -y) * 180 / Math.PI + 360) % 360;
        }

        private static Color FromHsv(double h, double s, double v)
        {
            double sector = h / 60;
            double fraction = sector - (int)sector;
            byte high = (byte)Math.Round(v * 255);
            byte low = (byte)Math.Round(v * (1 - s) * 255);
            byte rise = (byte)Math.Round(v * (1 - s * (1 - fraction)) * 255);
            byte fall = (byte)Math.Round(v * (1 - s * fraction) * 255);
            switch ((int)sector)
            {
                case 0: return Color.FromRgb(high, rise, low);
                case 1: return Color.FromRgb(fall, high, low);
                case 2: return Color.FromRgb(low, high, rise);
                case 3: return Color.FromRgb(low, fall, high);
                case 4: return Color.FromRgb(rise, low, high);
                default: return Color.FromRgb(high, low, fall);
            }
        }

        // Use the same mapping for the spectrum and pointer. WPF clips the rim to an ellipse.
        private static ImageBrush CreateSpectrum()
        {
            const int size = 512;
            var pixels = new int[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    double dx = (2 * x + 1.0) / size - 1, dy = (2 * y + 1.0) / size - 1;
                    var color = FromHsv(Angle(dx, dy), Math.Min(1, Math.Sqrt(dx * dx + dy * dy)), 1);
                    pixels[y * size + x] = (color.R << 16) | (color.G << 8) | color.B;
                }
            }
            var image = BitmapSource.Create(size, size, 96, 96, PixelFormats.Bgr32, null, pixels, size * 4);
            var brush = new ImageBrush(image);
            brush.Freeze();
            return brush;
        }
    }
}
