using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace DeskGrupos
{
    static class Ui
    {
        public static readonly FontFamily Font = new FontFamily("Segoe UI Variable Text, Segoe UI");

        public static Color Color(string hex)
        {
            try { return (Color)ColorConverter.ConvertFromString(hex); }
            catch (FormatException) { return Colors.Gray; }
        }

        /// <summary>A cor do grupo como ela aparece sobre um fundo escuro, mas quase opaca.</summary>
        public static SolidColorBrush Solid(string hex)
        {
            var c = Color(hex);
            byte Mix(byte v, byte dark) => (byte)(v * 0.5 + dark * 0.5);
            var b = new SolidColorBrush(System.Windows.Media.Color.FromArgb(244, Mix(c.R, 0x18), Mix(c.G, 0x1A), Mix(c.B, 0x20)));
            b.Freeze();
            return b;
        }

        public static SolidColorBrush Brush(string hex, int opacity = 100)
        {
            var b = new SolidColorBrush(Color(hex)) { Opacity = opacity / 100.0 };
            b.Freeze();
            return b;
        }

        public static void Error(string msg) => MessageBox.Show(msg, "DeskGrupos", MessageBoxButton.OK, MessageBoxImage.Warning);
        public static void Info(string msg) => MessageBox.Show(msg, "DeskGrupos", MessageBoxButton.OK, MessageBoxImage.Information);
        public static bool Confirm(string msg) => MessageBox.Show(msg, "DeskGrupos", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;
        public static string Required(string t) => string.IsNullOrWhiteSpace(t) ? "Digite um nome" : null;

        public static void Try(string what, Action a)
        {
            try { a(); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException || e is NotSupportedException)
            {
                Log.Write(what, e);
                Error("Não foi possível " + what + ".\n\n" + e.Message);
            }
        }

        public static string Prompt(string title, string label, string value, Func<string, string> validate)
        {
            var w = new Window { Title = title, Width = 380, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterScreen, FontFamily = Font, FontSize = 13, ShowInTaskbar = false, Topmost = true };
            w.SetResourceReference(Control.BackgroundProperty, "Window");
            var box = new TextBox { Text = value };
            var err = new TextBlock { Style = (Style)Application.Current.Resources["Hint"], Margin = new Thickness(0, 6, 0, 0), MinHeight = 18 };
            var ok = new Button { Content = "Salvar", IsDefault = true, Style = (Style)Application.Current.Resources["Primary"], MinWidth = 90 };
            var cancel = new Button { Content = "Cancelar", IsCancel = true, MinWidth = 90, Margin = new Thickness(8, 0, 0, 0) };
            var lab = new TextBlock { Text = label, Style = (Style)Application.Current.Resources["Label"], Margin = new Thickness(0, 0, 0, 8) };
            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
            row.Children.Add(ok); row.Children.Add(cancel);
            var p = new StackPanel { Margin = new Thickness(20) };
            p.Children.Add(lab); p.Children.Add(box); p.Children.Add(err); p.Children.Add(row);
            w.Content = p;
            ok.Click += (s, e) => { var m = validate(box.Text); if (m == null) w.DialogResult = true; else { err.Text = m; box.Focus(); } };
            w.Loaded += (s, e) => { w.Activate(); box.Focus(); box.SelectAll(); };
            return w.ShowDialog() == true ? box.Text : null;
        }

        public static Image Icon(string path, double size)
        {
            var img = new Image { Width = size, Height = size, Stretch = Stretch.Uniform };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            Fill(img, path);
            return img;
        }

        static ImageSource _missing;

        static async void Fill(Image img, string path)
        {
            var src = await Shell.Icon(path);
            if (src == null)
            {
                if (_missing == null)
                {
                    var g = new DrawingGroup();
                    g.Children.Add(new GeometryDrawing(Brush("#5B606B"), null, new RectangleGeometry(new Rect(0, 0, 32, 32), 7, 7)));
                    g.Children.Add(new GeometryDrawing(null, new Pen(Brushes.White, 2.6) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, Geometry.Parse("M10,10 L22,22 M22,10 L10,22")));
                    _missing = new DrawingImage(g);
                    _missing.Freeze();
                }
                src = _missing;
            }
            img.Source = src;
        }

        static double WidthOf(string text, double font)
        {
            var t = new TextBlock { Text = text, FontFamily = Font, FontSize = font };
            t.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            return t.DesiredSize.Width;
        }

        /// <summary>A letra que faz o texto caber numa linha, sem passar do mínimo.</summary>
        public static double FitFont(string text, double width, double font, double min)
        {
            double w = WidthOf(text, font);
            return w <= width ? font : Math.Max(min, Math.Floor(font * width / w * 4) / 4);
        }

        /// <summary>Nome inteiro, em quantas linhas precisar. Palavra larga demais diminui a letra em vez de quebrar no meio.</summary>
        public static TextBlock NameText(string name, double width, double font)
        {
            foreach (var word in name.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries)) font = Math.Min(font, FitFont(word, width, font, 8.5));
            var t = DesktopText(name);
            t.TextTrimming = TextTrimming.None;
            t.TextWrapping = TextWrapping.Wrap;
            t.FontSize = font;
            t.Width = width;
            return t;
        }

        public static double NameHeight(string name, double width, double font)
        {
            var t = NameText(name, width, font);
            t.Measure(new Size(width, double.PositiveInfinity));
            return Math.Ceiling(t.DesiredSize.Height);
        }

        /// <summary>Texto legível sobre qualquer papel de parede, como os rótulos do Windows.</summary>
        public static TextBlock DesktopText(string text) => new TextBlock
        {
            Text = text, Foreground = Brushes.White, FontSize = 12, FontFamily = Font,
            TextTrimming = TextTrimming.CharacterEllipsis, TextAlignment = TextAlignment.Center,
            Effect = new DropShadowEffect { BlurRadius = 3, ShadowDepth = 1, Opacity = 0.9, Color = Colors.Black }
        };

        public static MenuItem Menu(string text, Action a, bool check = false)
        {
            var m = new MenuItem { Header = text, IsChecked = check };
            if (a != null) m.Click += (s, e) => a();
            return m;
        }
    }
}
