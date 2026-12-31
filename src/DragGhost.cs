using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;

namespace DeskGrupos
{
    /// <summary>O ícone que acompanha o mouse durante o arraste, com o que acontece ao soltar.</summary>
    class DragGhost : Window
    {
        readonly TextBlock _text = new TextBlock { FontFamily = Ui.Font, FontSize = 12, Foreground = Brushes.White };
        readonly Border _label;
        IntPtr _hwnd;

        public DragGhost(Shortcut it)
        {
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            ShowActivated = false;
            Topmost = true;
            IsHitTestVisible = false;
            SizeToContent = SizeToContent.WidthAndHeight;
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = Top = -10000;
            _label = new Border { Child = _text, Background = Ui.Brush("#1F2126", 94), BorderBrush = Ui.Brush("#FFFFFF", 25), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(5), Padding = new Thickness(8, 4, 8, 4), Margin = new Thickness(0, 4, 0, 0) };
            var icon = Ui.Icon(it.Path, 44);
            icon.HorizontalAlignment = HorizontalAlignment.Left;
            var p = new StackPanel();
            p.Children.Add(icon);
            p.Children.Add(_label);
            Content = p;
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            _hwnd = new WindowInteropHelper(this).Handle;
            // Transparente ao mouse: quem recebe o arraste é o que está embaixo.
            Native.SetWindowLong(_hwnd, Native.GWL_EXSTYLE, Native.GetWindowLong(_hwnd, Native.GWL_EXSTYLE) | Native.WS_EX_TOOLWINDOW | Native.WS_EX_TRANSPARENT | Native.WS_EX_NOACTIVATE);
        }

        public void Follow(POINT p)
        {
            if (_hwnd != IntPtr.Zero)
                Native.SetWindowPos(_hwnd, IntPtr.Zero, p.X + 12, p.Y + 14, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
        }

        public void Say(string text, bool ok)
        {
            Opacity = ok ? 1 : 0.75;
            _label.Visibility = text == null ? Visibility.Collapsed : Visibility.Visible;
            if (text != null) _text.Text = text;
        }
    }
}
