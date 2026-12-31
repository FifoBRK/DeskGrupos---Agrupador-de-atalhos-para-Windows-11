using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace DeskGrupos
{
    /// <summary>Peças comuns ao grupo na área de trabalho e à pasta aberta.</summary>
    static class Tiles
    {
        const string Format = "DeskGrupos.Item";
        static readonly Brush HoverBrush = Ui.Brush("#FFFFFF", 22);
        static App App => App.Current;
        static Group _over; // grupo sob o mouse durante um arraste

        public static Border Create(Group g, Shortcut it, double icon, double nameWidth, double font, Window host, Action opened)
        {
            bool names = nameWidth > 0;
            var p = new StackPanel { VerticalAlignment = names ? VerticalAlignment.Top : VerticalAlignment.Center };
            p.Children.Add(Ui.Icon(it.Path, icon));
            if (names)
            {
                var t = Ui.NameText(it.Name, nameWidth, font);
                t.Margin = new Thickness(0, NamedLayout.Gap, 0, 0);
                p.Children.Add(t);
            }
            var b = new Border { Child = p, Tag = it, Background = Brushes.Transparent, CornerRadius = new CornerRadius(6), Margin = new Thickness(1), ToolTip = it.Name };
            b.MouseEnter += (s, e) => b.Background = HoverBrush;
            b.MouseLeave += (s, e) => b.Background = Brushes.Transparent;

            // Com captura, um arraste rápido que já sai do ícone no primeiro movimento também conta.
            Point? down = null;
            b.MouseLeftButtonDown += (s, e) => { e.Handled = true; if (b.CaptureMouse()) down = e.GetPosition(b); };
            b.LostMouseCapture += (s, e) => down = null;
            b.MouseMove += (s, e) =>
            {
                if (down == null) return;
                var d = e.GetPosition(b) - down.Value;
                if (Math.Abs(d.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(d.Y) < SystemParameters.MinimumVerticalDragDistance) return;
                b.ReleaseMouseCapture();
                DragItem(g, it, b);
            };
            b.MouseLeftButtonUp += (s, e) =>
            {
                if (down == null) return;
                e.Handled = true;
                b.ReleaseMouseCapture();
                opened?.Invoke();
                Shell.Open(it);
            };
            b.MouseRightButtonUp += (s, e) => { e.Handled = true; ShowMenu(ItemMenu(g, it, opened), b, host); };
            return b;
        }

        /// <summary>Arrasta para outra posição, outro grupo ou para fora, de volta à área de trabalho.</summary>
        static void DragItem(Group g, Shortcut it, Border b)
        {
            bool canceled = false;
            IntPtr arrow = Native.LoadCursor(IntPtr.Zero, new IntPtr(Native.IDC_ARROW)), no = Native.LoadCursor(IntPtr.Zero, new IntPtr(Native.IDC_NO));
            var ghost = new DragGhost(it);
            _over = g;
            QueryContinueDragEventHandler query = (s, e) =>
            {
                if (e.EscapePressed) canceled = true;
                Native.GetCursorPos(out var at);
                ghost.Follow(at);
            };
            GiveFeedbackEventHandler feedback = (s, e) =>
            {
                Native.GetCursorPos(out var at);
                ghost.Follow(at);
                bool group = e.Effects != DragDropEffects.None;
                bool desk = !group && DesktopGrid.IsDesktop(at);
                ghost.Say(desk ? "Soltar na área de trabalho" : !group ? "Solte em um grupo ou na área de trabalho" : _over == g || _over == null ? null : "Mover para " + _over.Name, group || desk);
                // Direto no Windows: o Mouse.SetCursor do WPF não vale fora das janelas do app, e a
                // área de trabalho, que não conhece o arraste, deixaria o cursor de "proibido".
                Native.SetCursor(group || desk ? arrow : no);
                e.UseDefaultCursors = false;
                e.Handled = true;
            };
            b.QueryContinueDrag += query;
            b.GiveFeedback += feedback;
            b.Background = Brushes.Transparent;
            b.Opacity = 0.3;
            var result = DragDropEffects.None;
            try
            {
                Native.GetCursorPos(out var start);
                ghost.Say(null, true);
                ghost.Show();
                ghost.Follow(start);
                result = DragDrop.DoDragDrop(b, new DataObject(Format, g.Id + "|" + it.Id), DragDropEffects.Move);
            }
            finally
            {
                ghost.Close();
                b.Opacity = 1;
                b.QueryContinueDrag -= query;
                b.GiveFeedback -= feedback;
            }
            Native.GetCursorPos(out var p);
            if (result == DragDropEffects.None && !canceled && g.Items.Contains(it) && DesktopGrid.IsDesktop(p)) App.ToDesktop(g, it, p);
        }

        static ContextMenu ItemMenu(Group g, Shortcut it, Action opened)
        {
            var m = new ContextMenu();
            m.Items.Add(Ui.Menu("Abrir", () => { opened?.Invoke(); Shell.Open(it); }));
            bool file = Shell.IsFile(it.Path) && File.Exists(it.Path);
            var ext = Path.GetExtension(it.Path).ToLowerInvariant();
            if (file && (ext == ".exe" || ext == ".lnk" || ext == ".bat" || ext == ".cmd"))
                m.Items.Add(Ui.Menu("Executar como administrador", () => { opened?.Invoke(); Shell.Open(it, true); }));
            if (file && !it.Managed) m.Items.Add(Ui.Menu("Mostrar na pasta", () => Shell.Reveal(it.Path)));
            m.Items.Add(new Separator());
            m.Items.Add(Ui.Menu("Renomear…", () => App.RenameItem(g, it)));
            var others = App.Store.Config.Groups.Where(o => o != g).ToList();
            if (others.Count > 0)
            {
                var move = Ui.Menu("Mover para", null);
                foreach (var o in others) move.Items.Add(Ui.Menu(o.Name, () => { App.Store.MoveItem(g, it, o, null); App.Changed(); }));
                m.Items.Add(move);
            }
            m.Items.Add(Ui.Menu("Mover para a área de trabalho", () => App.ToDesktop(g, it)));
            if (!it.FromDesktop) m.Items.Add(Ui.Menu("Remover do grupo", () => App.RemoveItem(g, it)));
            return m;
        }

        /// <summary>Ativa a janela antes, senão o menu não fecha ao clicar fora.</summary>
        public static void ShowMenu(ContextMenu m, UIElement at, Window host)
        {
            host.Activate();
            m.PlacementTarget = at;
            m.Placement = PlacementMode.MousePoint;
            m.IsOpen = true;
        }

        /// <summary>Miniaturas dos atalhos, como nas pastas do celular.</summary>
        public static UniformGrid Miniatures(Group g, int skip, int side, double size)
        {
            var u = new UniformGrid { Columns = side, Rows = side, Width = size, Height = size };
            double icon = size / side - Math.Max(2, size * 0.05);
            foreach (var it in g.Items.Skip(skip).Take(side * side)) u.Children.Add(Ui.Icon(it.Path, icon));
            return u;
        }

        /// <summary>Aceita arquivos, itens do menu Iniciar, links e atalhos de outros grupos.</summary>
        public static void AcceptDrops(FrameworkElement area, Group g, Action<bool> highlight)
        {
            area.AllowDrop = true;
            DragEventHandler over = (s, e) =>
            {
                e.Handled = true;
                bool inside = e.Data.GetDataPresent(Format);
                bool ok = inside || Shell.CanDrop(e.Data);
                // Nunca oferecer "mover" ao Explorer: ele apagaria o original por conta própria.
                e.Effects = !ok ? DragDropEffects.None : inside ? DragDropEffects.Move
                    : (e.AllowedEffects & DragDropEffects.Link) != 0 ? DragDropEffects.Link : DragDropEffects.Copy;
                highlight(ok);
                _over = g;
            };
            area.DragEnter += over;
            area.DragOver += over;
            area.DragLeave += (s, e) => highlight(false);
            area.Drop += (s, e) =>
            {
                e.Handled = true;
                highlight(false);
                var before = ItemAt(e.OriginalSource as DependencyObject, area);
                if (e.Data.GetData(Format) is string key)
                {
                    var ids = key.Split('|');
                    var from = App.Store.Config.Groups.FirstOrDefault(x => x.Id == ids[0]);
                    var it = from?.Items.FirstOrDefault(x => x.Id == ids[1]);
                    if (it == null) return;
                    // Soltar num vizinho à frente troca de lugar com ele, em vez de parar antes.
                    if (before != null && from == g && g.Items.IndexOf(it) < g.Items.IndexOf(before))
                    {
                        int i = g.Items.IndexOf(before);
                        before = i + 1 < g.Items.Count ? g.Items[i + 1] : null;
                    }
                    App.Store.MoveItem(from, it, g, before);
                    App.Changed();
                    return;
                }
                var paths = Shell.Dropped(e.Data, out var url);
                e.Effects = DragDropEffects.Link;
                int index = before == null ? -1 : g.Items.IndexOf(before);
                // Fora do evento: o Explorer fica preso até o Drop terminar.
                area.Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (paths.Count > 0) App.AddPaths(g, paths, index);
                    else if (url != null) App.AddSite(g, url);
                }));
            };
        }

        static Shortcut ItemAt(DependencyObject d, DependencyObject stop)
        {
            for (; d != null && d != stop; d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
                if (d is FrameworkElement f && f.Tag is Shortcut it) return it;
            return null;
        }
    }
}
