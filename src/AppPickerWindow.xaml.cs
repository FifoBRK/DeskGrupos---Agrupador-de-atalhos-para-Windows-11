using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace DeskGrupos
{
    public partial class AppPickerWindow : Window
    {
        readonly Group _g;
        readonly HashSet<InstalledApp> _chosen = new HashSet<InstalledApp>();
        List<InstalledApp> _all = new List<InstalledApp>();
        bool _filtering;

        public AppPickerWindow(Group g)
        {
            InitializeComponent();
            _g = g;
            Title = "Adicionar a “" + g.Name + "”";
            PreviewKeyDown += (s, e) => { if (e.Key == Key.Escape) Close(); };
            Loaded += async (s, e) =>
            {
                Search.Focus();
                try
                {
                    _all = await Shell.InstalledApps();
                    Filter();
                    if (_all.Count == 0) Status.Text = "Nenhum aplicativo encontrado.";
                }
                catch (Exception x) { Log.Write("Lista de aplicativos", x); Status.Text = "Não foi possível ler a lista. Use “Arquivo” para escolher o programa."; }
            };
        }

        void Filter()
        {
            var words = Search.Text.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            var cmp = CultureInfo.CurrentCulture.CompareInfo;
            _filtering = true;
            List.ItemsSource = _all.Where(a => words.All(w => cmp.IndexOf(a.Name, w, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0)).ToList();
            foreach (InstalledApp a in List.Items) if (_chosen.Contains(a)) List.SelectedItems.Add(a);
            _filtering = false;
            Count();
        }

        void Count()
        {
            AddButton.IsEnabled = _chosen.Count > 0;
            Status.Text = _chosen.Count == 0 ? (List.Items.Count == 0 ? "Nada com esse nome." : "Clique para marcar um ou mais.")
                : _chosen.Count == 1 ? "1 marcado" : _chosen.Count + " marcados";
        }

        void OnSearch(object sender, TextChangedEventArgs e) { if (_all.Count > 0) Filter(); }

        void OnSelect(object sender, SelectionChangedEventArgs e)
        {
            if (_filtering) return; // trocar a lista filtrada não desmarca o que já foi escolhido
            foreach (InstalledApp a in e.AddedItems) _chosen.Add(a);
            foreach (InstalledApp a in e.RemovedItems) _chosen.Remove(a);
            Count();
        }

        void OnRow(object sender, RoutedEventArgs e)
        {
            var c = (ContentControl)sender;
            if (c.DataContext is InstalledApp a) c.Content = Ui.Icon(a.Path, 28);
        }

        void OnAdd(object sender, RoutedEventArgs e)
        {
            Close();
            if (App.Current.Store.Config.Groups.Contains(_g)) App.Current.AddPaths(_g, _chosen.OrderBy(a => a.Name).Select(a => a.Path));
        }
    }
}
