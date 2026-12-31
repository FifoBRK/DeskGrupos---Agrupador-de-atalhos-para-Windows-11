using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;

namespace DeskGrupos
{
    /// <summary>Um grupo sobre a área de trabalho, atrás das outras janelas e preso à grade de ícones.</summary>
    public class GroupWindow : Window
    {
        const double TitleHeight = 20;
        public static bool Dragging { get; private set; }
        public readonly Group Group;

        readonly Border _panel = new Border { CornerRadius = new CornerRadius(14), Margin = new Thickness(4, 4, 4, 0), Padding = new Thickness(5), BorderThickness = new Thickness(1) };
        /// <summary>Fundo do grupo recolhido enquanto está aberto: cobre o que ficou embaixo, inclusive no nome.</summary>
        readonly Border _back = new Border { CornerRadius = new CornerRadius(14), Margin = new Thickness(4, 4, 4, 0), Visibility = Visibility.Collapsed };
        readonly TextBlock _title = Ui.DesktopText("");
        readonly Border _grip;
        IntPtr _hwnd;
        ExpandedWindow _open;
        bool _mini;
        bool _pressed; // botão do mouse já apertado: arrastar para fora não é clicar fora
        Cells? _dragCells; // onde a janela está durante o redimensionamento de um grupo aberto

        /// <summary>Grupo recolhido que está aberto no tamanho configurado.</summary>
        public bool IsOpen { get; private set; }
        bool Shut => Group.Collapsed && !IsOpen;

        enum Mode { None, Pressed, Move, Resize }
        Mode _mode;
        POINT _start;
        Cells _startCells;
        Screen _startScreen;

        static App App => App.Current;

        public GroupWindow(Group g)
        {
            Group = g;
            Title = "DeskGrupos";
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            ShowActivated = false;
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = Top = 0;
            Width = Height = 50;
            UseLayoutRounding = true;

            _grip = new Border
            {
                Width = 20, Height = 20, Background = Ui.Brush("#000000", 1), Cursor = Cursors.SizeNWSE, Visibility = Visibility.Collapsed,
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 4, 0),
                Child = new Path { Data = Geometry.Parse("M3,13 A10,10 0 0 0 13,3"), Stroke = Brushes.White, StrokeThickness = 3, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round },
                ToolTip = "Arraste para mudar o tamanho"
            };
            _title.Height = TitleHeight;
            _title.Padding = new Thickness(4, 2, 4, 0);
            _title.Background = Ui.Brush("#000000", 1);

            var root = new Grid();
            root.RowDefinitions.Add(new RowDefinition());
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(TitleHeight) });
            Grid.SetRowSpan(_back, 2);
            root.Children.Add(_back);
            root.Children.Add(_panel);
            root.Children.Add(_grip);
            Grid.SetRow(_title, 1);
            root.Children.Add(_title);
            Content = root;

            Tiles.AcceptDrops(root, g, on => _panel.BorderBrush = on ? Brushes.White : Ui.Brush("#FFFFFF", 18));
            MouseEnter += (s, e) => ShowGrip();
            PreviewMouseDown += (s, e) => _pressed = true;
            Deactivated += (s, e) => CloseUp();
            PreviewKeyDown += (s, e) => { if (e.Key == Key.Escape) CloseUp(); };
            MouseLeave += (s, e) => { if (_mode == Mode.None) _grip.Visibility = Visibility.Collapsed; };
            MouseLeftButtonDown += (s, e) => Press(_grip.IsMouseOver ? Mode.Resize : Mode.Pressed);
            MouseMove += (s, e) => Drag();
            MouseLeftButtonUp += (s, e) => Release(true);
            LostMouseCapture += (s, e) => Release(false);
            MouseRightButtonUp += (s, e) => Tiles.ShowMenu(Menu(), root, this);
            SizeChanged += (s, e) => Render();
            DpiChanged += (s, e) => Dispatcher.BeginInvoke(new Action(Place));
        }

        // ---- grupo recolhido ----

        void ShowGrip() => _grip.Visibility = App.Store.Config.Locked || Shut ? Visibility.Collapsed : Visibility.Visible;

        void OpenUp()
        {
            IsOpen = true;
            Place();
            Render();
            ShowGrip();
            Activate(); // perder o foco é o sinal de que clicaram fora
            WatchOutside();
        }

        /// <summary>
        /// Garantia para o clique fora: se o Windows não tiver dado o foco ao grupo, também não
        /// avisa que ele o perdeu. Cliques em janelas do próprio app (menus, diálogos) não contam.
        /// </summary>
        void WatchOutside()
        {
            _pressed = true; // o clique que abriu
            var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) };
            t.Tick += (s, e) =>
            {
                if (!IsOpen) { t.Stop(); return; }
                int left = Native.GetAsyncKeyState(1), right = Native.GetAsyncKeyState(2);
                bool held = ((left | right) & 0x8000) != 0, hit = ((left | right) & 0x8001) != 0;
                if (hit && !_pressed)
                {
                    Native.GetCursorPos(out var p);
                    Native.GetWindowThreadProcessId(Native.WindowFromPoint(p), out var pid);
                    if (pid != (uint)System.Diagnostics.Process.GetCurrentProcess().Id) CloseUp();
                }
                _pressed = held;
            };
            t.Start();
        }

        void CloseUp()
        {
            if (!IsOpen || _mode != Mode.None) return;
            IsOpen = false;
            _grip.Visibility = Visibility.Collapsed;
            Place();
            Render();
        }

        // ---- janela ----

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            var helper = new WindowInteropHelper(this);
            _hwnd = helper.Handle;
            // Fora do Alt+Tab; e filha da área de trabalho, para continuar visível no Win+D.
            Native.SetWindowLong(_hwnd, Native.GWL_EXSTYLE, Native.GetWindowLong(_hwnd, Native.GWL_EXSTYLE) | Native.WS_EX_TOOLWINDOW);
            if (DesktopGrid.DesktopWindow != IntPtr.Zero) helper.Owner = DesktopGrid.DesktopWindow;
            HwndSource.FromHwnd(_hwnd).AddHook(Hook);
            Place();
        }

        static readonly System.Collections.Generic.HashSet<IntPtr> _ours = new System.Collections.Generic.HashSet<IntPtr>();

        protected override void OnClosed(EventArgs e)
        {
            _ours.Remove(_hwnd);
            _open?.Close();
            base.OnClosed(e);
        }

        IntPtr Hook(IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled)
        {
            if (msg == Native.WM_WINDOWPOSCHANGING)
            {
                var p = (Native.WINDOWPOS)Marshal.PtrToStructure(l, typeof(Native.WINDOWPOS));
                if ((p.Flags & Native.SWP_NOZORDER) == 0)
                {
                    p.After = JustAboveDesktop();
                    p.Flags |= Native.SWP_NOOWNERZORDER; // a área de trabalho em si não muda de lugar
                    Marshal.StructureToPtr(p, l, false);
                }
            }
            return IntPtr.Zero;
        }

        /// <summary>A janela logo acima da área de trabalho; ficar depois dela é ficar atrás de todo o resto.</summary>
        static IntPtr JustAboveDesktop()
        {
            const uint PREV = 3;
            var desk = DesktopGrid.DesktopWindow;
            if (desk == IntPtr.Zero || !Native.IsWindow(desk)) return new IntPtr(1); // HWND_BOTTOM
            var h = Native.GetWindow(desk, PREV);
            for (int i = 0; i < 500 && h != IntPtr.Zero && _ours.Contains(h); i++) h = Native.GetWindow(h, PREV);
            return h; // zero = HWND_TOP: nada acima da área de trabalho
        }

        public void Sink()
        {
            if (_hwnd != IntPtr.Zero)
                Native.SetWindowPos(_hwnd, new IntPtr(1), 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
        }

        /// <summary>As células que a janela ocupa agora; aberto perto da borda, recua para caber na tela.</summary>
        Cells Current(Screen s) => (IsOpen ? new Cells(Group.Col, Group.Row, Group.Cols, Group.Rows) : Group.Footprint).Fit(s.Cols, s.Rows);

        /// <summary>Posiciona em pixels da tela, exatamente sobre as células.</summary>
        public void Place()
        {
            if (_hwnd == IntPtr.Zero || DesktopGrid.Screens.Count == 0) return;
            _ours.Add(_hwnd);
            var s = DesktopGrid.Find(Group.Monitor);
            var c = _dragCells ?? Current(s);
            Native.SetWindowPos(_hwnd, new IntPtr(1), s.X + c.Col * DesktopGrid.Cx, s.Y + c.Row * DesktopGrid.Cy,
                c.Cols * DesktopGrid.Cx, c.Rows * DesktopGrid.Cy, Native.SWP_NOACTIVATE);
        }

        // ---- conteúdo ----

        public void Render()
        {
            _title.Text = Group.Name;
            if (!Group.Collapsed) IsOpen = false; // a opção foi desligada com ele aberto
            _back.Visibility = IsOpen ? Visibility.Visible : Visibility.Collapsed;
            _back.Background = Ui.Solid(Group.Color);
            _panel.Background = IsOpen ? Ui.Brush("#000000", 8) : Ui.Brush(Group.Color, Group.Opacity);
            _panel.BorderBrush = Ui.Brush("#FFFFFF", 18);
            _title.FontSize = Ui.FitFont(Group.Name, Math.Max(20, ActualWidth - 8), 12, 8.5);
            _title.ToolTip = Group.Name;
            bool single = Shut || Group.Cols * Group.Rows == 1;
            bool named = Group.ShowNames && !single;
            _panel.Padding = named ? new Thickness(2, 5, 2, 5) : new Thickness(5); // o nome aproveita a largura toda
            double w = ActualWidth - 8 - (named ? 6 : 12), h = ActualHeight - TitleHeight - 4 - 12;
            if (w <= 0 || h <= 0) return;
            var s = Slots.Compute(w, h, Group.IconSize, Group.Items.Count, single);
            _mini = s.Mini && !named;

            if (Group.Items.Count == 0)
            {
                bool wide = w >= 110;
                var hint = Ui.DesktopText(wide ? "Arraste atalhos\npara cá" : "+");
                hint.TextWrapping = TextWrapping.Wrap;
                hint.VerticalAlignment = VerticalAlignment.Center;
                if (!wide) hint.FontSize = 24;
                _panel.Child = hint;
            }
            else if (named)
            {
                RenderNamed(w, h);
            }
            else if (s.Mini)
            {
                _panel.Child = Tiles.Miniatures(Group, 0, Group.Items.Count <= 4 ? 2 : 3, Math.Min(w, h));
            }
            else
            {
                var grid = new UniformGrid { Columns = s.Cols, Rows = s.Rows };
                foreach (var it in Group.Items.Take(s.Direct))
                    grid.Children.Add(Tiles.Create(Group, it, s.Icon, 0, 0, this, CloseUp));
                if (s.Overflow > 0) grid.Children.Add(More(s.Direct, s.Icon));
                _panel.Child = grid;
            }
            _open?.Render();
        }

        void RenderNamed(double w, double h)
        {
            var l = NamedLayout.Compute(w, h, Group.IconSize, Group.Items.Count, (i, width, font) => Ui.NameHeight(Group.Items[i].Name, width, font));
            var grid = new Grid { VerticalAlignment = VerticalAlignment.Top };
            for (int c = 0; c < l.Cols; c++) grid.ColumnDefinitions.Add(new ColumnDefinition());
            foreach (var row in l.RowHeights) grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(row) });
            for (int i = 0; i < l.Direct + (l.Overflow > 0 ? 1 : 0); i++)
            {
                var t = i < l.Direct ? Tiles.Create(Group, Group.Items[i], l.Icon, l.ColWidth - 2, l.Font, this, CloseUp) : More(i, l.Icon);
                Grid.SetColumn(t, i % l.Cols);
                Grid.SetRow(t, i / l.Cols);
                grid.Children.Add(t);
            }
            _panel.Child = grid;
        }

        /// <summary>O último espaço, com miniaturas do que não coube.</summary>
        Border More(int skip, double icon)
        {
            var more = new Border { Background = Ui.Brush("#000000", 12), CornerRadius = new CornerRadius(6), Margin = new Thickness(1), Cursor = Cursors.Hand, ToolTip = "Mais " + (Group.Items.Count - skip) };
            more.Child = Tiles.Miniatures(Group, skip, 2, icon);
            bool down = false;
            more.MouseLeftButtonDown += (o, e) => { down = true; e.Handled = true; };
            more.MouseLeftButtonUp += (o, e) => { e.Handled = true; if (down) Expand(); down = false; };
            more.MouseLeave += (o, e) => down = false;
            return more;
        }

        void Expand()
        {
            if (Shut && Group.Cols * Group.Rows > 1) { OpenUp(); return; }
            if (_open != null) return;
            _open = new ExpandedWindow(Group, _hwnd);
            _open.Closed += (s, e) => _open = null;
            _open.Show();
            _open.Activate();
        }

        // ---- mover e redimensionar ----

        void Press(Mode m)
        {
            if (m == Mode.Resize && App.Store.Config.Locked) return;
            Native.GetCursorPos(out _start);
            _startScreen = DesktopGrid.Find(Group.Monitor);
            _startCells = Current(_startScreen);
            _mode = m;
            if (m == Mode.Resize) Dragging = true;
            CaptureMouse();
        }

        void Drag()
        {
            if (_mode == Mode.None) return;
            Native.GetCursorPos(out var p);
            int dx = p.X - _start.X, dy = p.Y - _start.Y;
            if (_mode == Mode.Pressed)
            {
                if (App.Store.Config.Locked || Math.Abs(dx) + Math.Abs(dy) < 8) return;
                _mode = Mode.Move;
                Dragging = true;
                Cursor = Cursors.SizeAll;
            }
            int cx = DesktopGrid.Cx, cy = DesktopGrid.Cy;
            var c = _startCells;
            var screen = _startScreen;
            if (_mode == Mode.Resize)
            {
                c.Cols = Math.Max(1, Math.Min(screen.Cols - c.Col, c.Cols + Round(dx, cx)));
                c.Rows = Math.Max(1, Math.Min(screen.Rows - c.Row, c.Rows + Round(dy, cy)));
            }
            else
            {
                screen = DesktopGrid.At(p) ?? _startScreen;
                c.Col = Math.Max(0, Round(_startScreen.X + c.Col * cx + dx - screen.X, cx));
                c.Row = Math.Max(0, Round(_startScreen.Y + c.Row * cy + dy - screen.Y, cy));
                c = c.Fit(screen.Cols, screen.Rows);
            }
            if (Group.Collapsed && _mode == Mode.Resize)
            {
                // Aberto por cima dos outros: muda só o tamanho, sem tirar do lugar o ícone fechado.
                if (c.Cols == Group.Cols && c.Rows == Group.Rows) return;
                _dragCells = c;
                Group.Cols = c.Cols; Group.Rows = c.Rows;
                Place();
                return;
            }
            var foot = Group.Collapsed ? new Cells(c.Col, c.Row, 1, 1) : c;
            if (App.OthersOn(screen, Group).Any(o => o.Hits(foot))) return; // ocupado por outro grupo
            bool resized = !Group.Collapsed && (c.Cols != Group.Cols || c.Rows != Group.Rows);
            if (screen.Id == Group.Monitor && c.Col == Group.Col && c.Row == Group.Row && !resized) return;
            Group.Monitor = screen.Id;
            Group.Col = c.Col; Group.Row = c.Row;
            if (!Group.Collapsed) { Group.Cols = c.Cols; Group.Rows = c.Rows; }
            Place();
        }

        static int Round(int v, int step) => (int)Math.Round(v / (double)step);

        void Release(bool click)
        {
            if (_mode == Mode.None) return;
            var was = _mode;
            _mode = Mode.None;
            Dragging = false;
            _dragCells = null;
            Cursor = null;
            ReleaseMouseCapture();
            if (was != Mode.Pressed) App.Changed(Group);
            else if (click && Group.Items.Count == 0) Tiles.ShowMenu(Menu(), _panel, this);
            else if (click && _mini) Expand();
        }

        ContextMenu Menu()
        {
            var g = Group;
            var m = new ContextMenu();
            m.Items.Add(Ui.Menu("Adicionar aplicativo…", () => App.AddApps(g)));
            m.Items.Add(Ui.Menu("Adicionar arquivo…", () => App.AddFiles(g)));
            m.Items.Add(Ui.Menu("Adicionar pasta…", () => App.AddFolder(g)));
            m.Items.Add(Ui.Menu("Adicionar site…", () => App.AddSite(g)));
            m.Items.Add(new Separator());
            var size = Ui.Menu("Tamanho", null);
            foreach (var t in new[] { (1, 1), (2, 1), (1, 2), (2, 2), (3, 2), (2, 3), (3, 3), (4, 2) })
                size.Items.Add(Ui.Menu(t.Item1 + " × " + t.Item2, () => App.Resize(g, t.Item1, t.Item2), g.Cols == t.Item1 && g.Rows == t.Item2));
            m.Items.Add(size);
            m.Items.Add(Ui.Menu("Manter recolhido", () => App.SetCollapsed(g, !g.Collapsed), g.Collapsed));
            var icons = Ui.Menu("Ícones", null);
            foreach (var t in new[] { ("P", "Pequenos"), ("M", "Médios"), ("G", "Grandes") })
                icons.Items.Add(Ui.Menu(t.Item2, () => { g.IconSize = t.Item1; App.Changed(g); }, g.IconSize == t.Item1));
            icons.Items.Add(new Separator());
            icons.Items.Add(Ui.Menu("Mostrar nomes", () => { g.ShowNames = !g.ShowNames; App.Changed(g); }, g.ShowNames));
            m.Items.Add(icons);
            if (DesktopGrid.Screens.Count > 1)
            {
                var scr = Ui.Menu("Mover para a tela", null);
                foreach (var s in DesktopGrid.Screens) scr.Items.Add(Ui.Menu(s.Label, () => App.MoveToScreen(g, s), DesktopGrid.Find(g.Monitor) == s));
                m.Items.Add(scr);
            }
            m.Items.Add(Ui.Menu("Editar grupo…", () => App.ShowManager(g)));
            m.Items.Add(new Separator());
            m.Items.Add(Ui.Menu("Novo grupo", () => App.ShowManager(App.NewGroup(DesktopGrid.Find(g.Monitor)))));
            m.Items.Add(Ui.Menu("Excluir grupo…", () => App.DeleteGroup(g)));
            return m;
        }
    }
}
