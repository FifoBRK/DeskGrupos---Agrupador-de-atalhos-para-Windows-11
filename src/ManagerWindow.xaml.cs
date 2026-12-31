using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace DeskGrupos
{
    /// <summary>Cadastro dos grupos. Cada alteração vale na hora.</summary>
    public partial class ManagerWindow : Window
    {
        static readonly (string Hex, string Name)[] Palette =
        {
            ("#9AA0AA", "Cinza"), ("#111318", "Preto"), ("#F4F5F7", "Branco"), ("#3B82F6", "Azul"),
            ("#14B8A6", "Turquesa"), ("#22A45D", "Verde"), ("#E8A317", "Âmbar"), ("#E5484D", "Vermelho"), ("#8B5CF6", "Violeta")
        };
        static App App => App.Current;
        Group _g;
        bool _loading;

        public ManagerWindow()
        {
            InitializeComponent();
            for (int i = 0; i < 48; i++)
            {
                int c = i % 8 + 1, r = i / 8 + 1;
                var b = new Border { CornerRadius = new CornerRadius(3), Margin = new Thickness(0, 0, 4, 4), BorderThickness = new Thickness(1), Cursor = Cursors.Hand };
                b.MouseEnter += (s, e) => PaintSize(c, r);
                b.MouseLeftButtonUp += (s, e) => { App.Resize(_g, c, r); };
                SizePicker.Children.Add(b);
            }
            foreach (var (hex, name) in Palette)
            {
                var b = new RadioButton { Tag = hex, ToolTip = name, GroupName = "Color", Margin = new Thickness(0, 0, 8, 0), FocusVisualStyle = (Style)Application.Current.Resources["Focus"], Template = Swatch(hex), Cursor = Cursors.Hand };
                System.Windows.Automation.AutomationProperties.SetName(b, name);
                b.Click += (s, e) => { _g.Color = hex; App.Changed(_g, true); };
                Colors.Children.Add(b);
            }
        }

        static ControlTemplate Swatch(string hex)
        {
            var ring = new FrameworkElementFactory(typeof(Border), "ring");
            ring.SetValue(Border.CornerRadiusProperty, new CornerRadius(8));
            ring.SetValue(Border.BorderThicknessProperty, new Thickness(2));
            ring.SetValue(Border.BorderBrushProperty, Brushes.Transparent);
            ring.SetValue(Border.PaddingProperty, new Thickness(2));
            var fill = new FrameworkElementFactory(typeof(Border));
            fill.SetValue(WidthProperty, 24.0);
            fill.SetValue(HeightProperty, 24.0);
            fill.SetValue(Border.CornerRadiusProperty, new CornerRadius(5));
            fill.SetValue(Border.BackgroundProperty, Ui.Brush(hex));
            fill.SetValue(Border.BorderThicknessProperty, new Thickness(1));
            fill.SetResourceReference(Border.BorderBrushProperty, "Line");
            ring.AppendChild(fill);
            var t = new ControlTemplate(typeof(RadioButton)) { VisualTree = ring };
            var on = new Trigger { Property = System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty, Value = true };
            on.Setters.Add(new Setter(Border.BorderBrushProperty, new DynamicResourceExtension("Accent"), "ring"));
            t.Triggers.Add(on);
            return t;
        }

        public void Reload(Group select = null)
        {
            _loading = true;
            var cfg = App.Store.Config;
            _g = select ?? (cfg.Groups.Contains(_g) ? _g : cfg.Groups.FirstOrDefault());
            Groups.ItemsSource = null;
            Groups.ItemsSource = cfg.Groups.Select(g => new Row { Group = g }).ToList();
            Groups.SelectedItem = Groups.Items.Cast<Row>().FirstOrDefault(r => r.Group == _g);
            AutoStart.IsChecked = App.StartsWithWindows;
            Locked.IsChecked = cfg.Locked;
            MoveLinks.IsChecked = cfg.MoveFromDesktop;
            Empty.Visibility = _g == null ? Visibility.Visible : Visibility.Collapsed;
            Editor.Visibility = _g == null ? Visibility.Collapsed : Visibility.Visible;
            if (_g != null) LoadGroup();
            _loading = false;
        }

        class Row { public Group Group; public string Name => Group.Name.Length == 0 ? "(sem nome)" : Group.Name; }

        void LoadGroup()
        {
            if (NameBox.Text != _g.Name) NameBox.Text = _g.Name;
            PaintSize(_g.Cols, _g.Rows);
            Collapsed.IsChecked = _g.Collapsed;
            SizeP.IsChecked = _g.IconSize == "P";
            SizeM.IsChecked = _g.IconSize == "M";
            SizeG.IsChecked = _g.IconSize == "G";
            Names.IsChecked = _g.ShowNames;
            foreach (RadioButton b in Colors.Children) b.IsChecked = string.Equals((string)b.Tag, _g.Color, StringComparison.OrdinalIgnoreCase);
            OpacitySlider.Value = _g.Opacity;
            OpacityText.Text = _g.Opacity + "%";

            var screens = DesktopGrid.Screens;
            ScreenArea.Visibility = screens.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
            ScreensPanel.Children.Clear();
            foreach (var s in screens)
            {
                var b = new RadioButton { Content = s.Label, GroupName = "Screen", Style = (Style)FindResource("Segment"), IsChecked = DesktopGrid.Find(_g.Monitor) == s };
                b.Click += (o, e) => App.MoveToScreen(_g, s);
                ScreensPanel.Children.Add(b);
            }

            Items.Children.Clear();
            NoItems.Visibility = _g.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            foreach (var it in _g.Items)
            {
                var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2), LastChildFill = true };
                var icon = Ui.Icon(it.Path, 26);
                icon.Margin = new Thickness(0, 0, 10, 0);
                var remove = new Button { Content = "Remover", Style = (Style)FindResource("Quiet"), Padding = new Thickness(10, 4, 10, 4) };
                var rename = new Button { Content = "Renomear", Style = (Style)FindResource("Quiet"), Padding = new Thickness(10, 4, 10, 4) };
                var out_ = new Button { Content = "Pôr na área de trabalho", Style = (Style)FindResource("Quiet"), Padding = new Thickness(10, 4, 10, 4) };
                out_.Click += (s, e) => App.ToDesktop(_g, it);
                DockPanel.SetDock(out_, Dock.Right);
                remove.Click += (s, e) => App.RemoveItem(_g, it);
                rename.Click += (s, e) => App.RenameItem(_g, it);
                DockPanel.SetDock(remove, Dock.Right);
                DockPanel.SetDock(rename, Dock.Right);
                var name = new TextBlock { Text = it.Name, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = it.Path };
                name.SetResourceReference(TextBlock.ForegroundProperty, "Text");
                row.Children.Add(icon);
                row.Children.Add(it.FromDesktop ? out_ : remove);
                if (!it.FromDesktop) row.Children.Add(out_);
                row.Children.Add(rename);
                row.Children.Add(name);
                Items.Children.Add(row);
            }
        }

        void PaintSize(int cols, int rows)
        {
            for (int i = 0; i < SizePicker.Children.Count; i++)
            {
                var b = (Border)SizePicker.Children[i];
                bool on = i % 8 < cols && i / 8 < rows;
                b.SetResourceReference(Border.BackgroundProperty, on ? "Accent" : "Control");
                b.SetResourceReference(Border.BorderBrushProperty, on ? "Accent" : "Line");
            }
            SizeText.Text = cols + " × " + rows;
            SizeHint.Text = _g != null && _g.Collapsed && cols * rows > 1
                ? "Tamanho com o grupo aberto. Fechado, ele ocupa o espaço de 1 ícone."
                : cols * rows == 1
                ? "Ocupa o espaço de 1 ícone. Mostra miniaturas e abre com um clique."
                : "Ocupa o espaço de " + cols * rows + " ícones. Também dá para arrastar o canto do grupo.";
        }

        void OnSizeLeave(object s, MouseEventArgs e) { if (_g != null) PaintSize(_g.Cols, _g.Rows); }
        void OnNew(object s, RoutedEventArgs e) { App.NewGroup(); NameBox.Focus(); NameBox.SelectAll(); }
        void OnDelete(object s, RoutedEventArgs e) => App.DeleteGroup(_g);

        void OnPick(object s, SelectionChangedEventArgs e)
        {
            if (!_loading && Groups.SelectedItem is Row r) Dispatcher.BeginInvoke(new Action(() => { if (App.Store.Config.Groups.Contains(r.Group)) Reload(r.Group); }));
        }

        void OnName(object s, TextChangedEventArgs e)
        {
            if (_loading || _g == null) return;
            _g.Name = NameBox.Text;
            App.Changed(_g, true);
            _loading = true;
            Groups.Items.Refresh();
            _loading = false;
        }

        void OnCollapsed(object s, RoutedEventArgs e) => App.SetCollapsed(_g, Collapsed.IsChecked == true);
        void OnIcon(object s, RoutedEventArgs e) { _g.IconSize = (string)((RadioButton)s).Tag; App.Changed(_g, true); }
        void OnNames(object s, RoutedEventArgs e) { _g.ShowNames = Names.IsChecked == true; App.Changed(_g, true); }

        void OnOpacity(object s, RoutedPropertyChangedEventArgs<double> e)
        {
            if (_loading || _g == null) return;
            _g.Opacity = (int)OpacitySlider.Value;
            OpacityText.Text = _g.Opacity + "%";
            App.Changed(_g, true);
        }

        void OnSettings(object s, RoutedEventArgs e)
        {
            if (s == AutoStart) App.StartsWithWindows = AutoStart.IsChecked == true;
            App.Store.Config.Locked = Locked.IsChecked == true;
            App.Store.Config.MoveFromDesktop = MoveLinks.IsChecked == true;
            App.Store.Save();
        }

        void OnReveal(object s, RoutedEventArgs e) => App.RevealHidden();
        void OnAddApp(object s, RoutedEventArgs e) => App.AddApps(_g);
        void OnAddFile(object s, RoutedEventArgs e) => App.AddFiles(_g);
        void OnAddFolder(object s, RoutedEventArgs e) => App.AddFolder(_g);
        void OnAddSite(object s, RoutedEventArgs e) => App.AddSite(_g);
    }
}
