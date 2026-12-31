using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace DeskGrupos
{
    /// <summary>A pasta aberta, com todos os atalhos e nomes. Fecha ao clicar fora.</summary>
    public class ExpandedWindow : Window
    {
        const double Slot = 88;
        readonly Group _g;
        readonly IntPtr _near;
        readonly WrapPanel _wrap = new WrapPanel();
        readonly TextBlock _title;
        bool _closing;

        public ExpandedWindow(Group g, IntPtr near)
        {
            _g = g;
            _near = near;
            Title = g.Name;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            Topmost = true;
            SizeToContent = SizeToContent.WidthAndHeight;
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = Top = -10000;

            _title = Ui.DesktopText("");
            _title.FontSize = 16;
            _title.FontWeight = FontWeights.SemiBold;
            _title.Margin = new Thickness(0, 0, 0, 10);
            var stack = new DockPanel();
            DockPanel.SetDock(_title, Dock.Top);
            stack.Children.Add(_title);
            stack.Children.Add(new ScrollViewer { Content = _wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = Slot * 5 });
            var box = new Border { CornerRadius = new CornerRadius(18), Padding = new Thickness(14), Background = Ui.Brush("#24272E", 95), BorderBrush = Ui.Brush("#FFFFFF", 18), BorderThickness = new Thickness(1), Child = stack };
            Content = box;
            Tiles.AcceptDrops(box, g, on => box.BorderBrush = on ? Brushes.White : Ui.Brush("#FFFFFF", 18));
            Render();

            SizeChanged += (s, e) => PlaceNear();
            Deactivated += (s, e) => Dismiss();
            Closing += (s, e) => _closing = true;
            PreviewKeyDown += (s, e) => { if (e.Key == Key.Escape) Dismiss(); };
        }

        void Dismiss() { if (!_closing) { _closing = true; Close(); } }

        public void Render()
        {
            if (_closing) return;
            _title.Text = _g.Name;
            _wrap.Width = Slot * Math.Max(2, Math.Min(5, (int)Math.Ceiling(Math.Sqrt(_g.Items.Count)))) + 10;
            _wrap.Children.Clear();
            foreach (var it in _g.Items)
            {
                var t = Tiles.Create(_g, it, 48, Slot - 6, 12, this, Dismiss);
                t.Width = Slot - 2;
                t.MinHeight = Slot - 2;
                t.Padding = new Thickness(0, 6, 0, 6);
                _wrap.Children.Add(t);
            }
        }

        void PlaceNear()
        {
            // Tudo em pixels da tela: a janela do grupo pode estar num monitor com outra escala.
            var hwnd = new WindowInteropHelper(this).Handle;
            var src = PresentationSource.FromVisual(this);
            if (hwnd == IntPtr.Zero || src?.CompositionTarget == null) return;
            var scale = src.CompositionTarget.TransformToDevice;
            int w = (int)(ActualWidth * scale.M11), h = (int)(ActualHeight * scale.M22);
            var s = DesktopGrid.Find(_g.Monitor);
            var c = _g.Footprint.Fit(s.Cols, s.Rows);
            int mx = s.X + c.Col * DesktopGrid.Cx + c.Cols * DesktopGrid.Cx / 2, my = s.Y + c.Row * DesktopGrid.Cy + c.Rows * DesktopGrid.Cy / 2;
            int x = Math.Max(s.Work.Left + 8, Math.Min(mx - w / 2, s.Work.Right - w - 8));
            int y = Math.Max(s.Work.Top + 8, Math.Min(my - h / 2, s.Work.Bottom - h - 8));
            Native.SetWindowPos(hwnd, IntPtr.Zero, x, y, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
        }
    }
}
