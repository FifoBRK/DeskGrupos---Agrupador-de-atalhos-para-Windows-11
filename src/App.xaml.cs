using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using WF = System.Windows.Forms;

namespace DeskGrupos
{
    public partial class App : Application
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        public static new App Current => (App)Application.Current;

        public Store Store;
        readonly Dictionary<string, GroupWindow> _windows = new Dictionary<string, GroupWindow>();
        ManagerWindow _manager;
        WF.NotifyIcon _tray;
        Mutex _mutex;
        EventWaitHandle _show;
        HwndSource _listener;
        Native.WinEventProc _winEvent; // referência viva: o Windows guarda só o ponteiro
        DispatcherTimer _watch;

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            _mutex = new Mutex(true, "DeskGrupos.App", out bool first);
            _show = new EventWaitHandle(false, EventResetMode.AutoReset, "DeskGrupos.Show");
            if (!first) { _show.Set(); Shutdown(); return; }

            var dir = Environment.GetEnvironmentVariable("DESKGRUPOS_DIR");
            if (string.IsNullOrEmpty(dir)) dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DeskGrupos");
            Directory.CreateDirectory(dir);
            Log.File = Path.Combine(dir, "log.txt");
            DispatcherUnhandledException += (s, a) =>
            {
                a.Handled = true;
                Log.Write("Erro inesperado", a.Exception);
                Ui.Error("Algo deu errado:\n\n" + a.Exception.Message + "\n\nDetalhes em " + Log.File);
            };

            ApplyTheme();
            SystemEvents.UserPreferenceChanged += (s, a) => Dispatcher.BeginInvoke(new Action(ApplyTheme));

            Store = new Store(dir, Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory));
            var bad = Store.Load();
            if (bad != null) Ui.Error("O arquivo de grupos estava danificado e foi guardado em:\n\n" + bad + "\n\nO DeskGrupos vai começar vazio.");

            DesktopGrid.Refresh();
            foreach (var g in Store.Config.Groups) OpenWindow(g);

            BuildTray();
            if (StartsWithWindows) StartsWithWindows = true; // o .exe pode ter mudado de pasta

            ThreadPool.RegisterWaitForSingleObject(_show, (o, t) => Dispatcher.BeginInvoke(new Action(() => ShowManager())), null, -1, false);

            // Se o Explorer reiniciar, ele leva junto as janelas dos grupos: recria todas.
            _listener = new HwndSource(new HwndSourceParameters("DeskGrupos.Listener") { Width = 0, Height = 0, WindowStyle = 0 });
            uint created = Native.RegisterWindowMessage("TaskbarCreated");
            _listener.AddHook((IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled) =>
            {
                if ((uint)msg == created) After(1500, RecreateAll);
                return IntPtr.Zero;
            });

            _winEvent = (hook, ev, hwnd, a, b, c, d) => { foreach (var w in _windows.Values.OrderBy(w => w.IsOpen)) w.Sink(); };
            Native.SetWinEventHook(3, 3, IntPtr.Zero, _winEvent, 0, 0, 0);

            // Telas, barra de tarefas e tamanho dos ícones mudam sem um aviso único confiável; a consulta é barata.
            _watch = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            _watch.Tick += (s, a) => { if (!GroupWindow.Dragging && DesktopGrid.Refresh()) { PlaceAll(); _manager?.Reload(); } };
            _watch.Start();

            if (Store.Config.Groups.Count == 0 || e.Args.Contains("--gerenciar")) ShowManager();
        }

        static void After(int ms, Action a)
        {
            var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
            t.Tick += (s, e) => { t.Stop(); a(); };
            t.Start();
        }

        void ApplyTheme()
        {
            bool light = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 0) is int v && v == 1;
            void Set(string key, string l, string d) { var b = Ui.Brush(light ? l : d); if (!(Resources[key] is SolidColorBrush o) || o.Color != b.Color) Resources[key] = b; }
            Set("Window", "#F6F7F9", "#1F2126");
            Set("Side", "#ECEEF2", "#191B1F");
            Set("Control", "#FFFFFF", "#2B2E35");
            Set("Line", "#CFD3DB", "#3E424B");
            Set("Text", "#1B1D22", "#F1F2F5");
            Set("Muted", "#5B606B", "#A5ABB7");
            Set("Hover", "#E2E5EB", "#2D3038");
            Set("Selected", "#D3E3FD", "#2B4468");
            Set("Accent", "#1D5FD1", "#6AA6FF");
            Set("OnAccent", "#FFFFFF", "#0B1D3A");
        }

        void BuildTray()
        {
            using (var s = GetResourceStream(new Uri("pack://application:,,,/app.ico")).Stream)
                _tray = new WF.NotifyIcon { Icon = new System.Drawing.Icon(s, WF.SystemInformation.SmallIconSize), Text = "DeskGrupos", Visible = true };
            var m = new WF.ContextMenuStrip();
            m.Items.Add("Gerenciar grupos…", null, (s, e) => ShowManager());
            m.Items.Add("Novo grupo", null, (s, e) => ShowManager(NewGroup()));
            m.Items.Add("Mostrar ícones escondidos atrás dos grupos", null, (s, e) => RevealHidden());
            m.Items.Add(new WF.ToolStripSeparator());
            var locked = new WF.ToolStripMenuItem("Bloquear posição e tamanho", null, (s, e) => { Store.Config.Locked = !Store.Config.Locked; Changed(); });
            m.Items.Add(locked);
            m.Opening += (s, e) => locked.Checked = Store.Config.Locked;
            m.Items.Add(new WF.ToolStripSeparator());
            m.Items.Add("Sair", null, (s, e) => Shutdown());
            _tray.ContextMenuStrip = m;
            _tray.MouseClick += (s, e) => { if (e.Button == WF.MouseButtons.Left) ShowManager(); };
        }

        protected override void OnExit(ExitEventArgs e)
        {
            if (_tray != null) { _tray.Visible = false; _tray.Dispose(); }
            base.OnExit(e);
        }

        public bool StartsWithWindows
        {
            get { using (var k = Registry.CurrentUser.OpenSubKey(RunKey)) return k?.GetValue("DeskGrupos") != null; }
            set
            {
                using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
                    if (value) k.SetValue("DeskGrupos", "\"" + System.Diagnostics.Process.GetCurrentProcess().MainModule.FileName + "\"");
                    else k.DeleteValue("DeskGrupos", false);
            }
        }

        // ---- grupos ----

        void OpenWindow(Group g)
        {
            var w = new GroupWindow(g);
            _windows[g.Id] = w;
            w.Show();
            w.Place();
        }

        void RecreateAll()
        {
            foreach (var w in _windows.Values.ToList()) w.Close();
            _windows.Clear();
            DesktopGrid.Refresh();
            foreach (var g in Store.Config.Groups) OpenWindow(g);
        }

        void PlaceAll() { foreach (var w in _windows.Values) w.Place(); }

        public void ShowManager(Group select = null)
        {
            if (_manager == null)
            {
                _manager = new ManagerWindow();
                _manager.Closed += (s, e) => _manager = null;
                _manager.Show();
            }
            if (_manager.WindowState == WindowState.Minimized) _manager.WindowState = WindowState.Normal;
            _manager.Reload(select);
            _manager.Activate();
        }

        public Group NewGroup(Screen on = null)
        {
            var screen = on ?? (Native.GetCursorPos(out var p) ? DesktopGrid.At(p) : null) ?? DesktopGrid.Find(null);
            var g = new Group { Monitor = screen.Id };
            for (int n = 2; Store.Config.Groups.Any(o => o.Name == g.Name); n++) g.Name = "Novo grupo " + n;
            PutInFreeSpace(g, screen);
            Store.Config.Groups.Add(g);
            Store.Save();
            OpenWindow(g);
            _manager?.Reload(g);
            return g;
        }

        void PutInFreeSpace(Group g, Screen s)
        {
            var groups = OthersOn(s, g);
            var spot = Cells.FindFree(s.Cols, s.Rows, g.Footprint.Cols, g.Footprint.Rows, groups.Concat(DesktopGrid.IconCells(s)).ToList())
                       ?? Cells.FindFree(s.Cols, s.Rows, g.Footprint.Cols, g.Footprint.Rows, groups);
            g.Monitor = s.Id;
            g.Col = spot?.Col ?? 0;
            g.Row = spot?.Row ?? 0;
        }

        /// <summary>Células dos outros grupos que estão aparecendo nesta tela.</summary>
        public List<Cells> OthersOn(Screen s, Group except) =>
            Store.Config.Groups.Where(o => o != except && DesktopGrid.Find(o.Monitor) == s)
                .Select(o => o.Footprint.Fit(s.Cols, s.Rows)).ToList();

        public void MoveToScreen(Group g, Screen s) { PutInFreeSpace(g, s); Changed(g); }

        /// <summary>Muda o tamanho; se não couber onde está, procura outro lugar na mesma tela.</summary>
        public void Resize(Group g, int cols, int rows)
        {
            var s = DesktopGrid.Find(g.Monitor);
            g.Cols = Math.Min(cols, s.Cols);
            g.Rows = Math.Min(rows, s.Rows);
            var fit = g.Footprint.Fit(s.Cols, s.Rows);
            if (OthersOn(s, g).Any(o => o.Hits(fit))) PutInFreeSpace(g, s);
            else { g.Col = fit.Col; g.Row = fit.Row; }
            Changed(g);
        }

        public void SetCollapsed(Group g, bool on)
        {
            g.Collapsed = on;
            Resize(g, g.Cols, g.Rows); // ao deixar de ser recolhido, pode não caber mais onde está
        }

        public void DeleteGroup(Group g)
        {
            int back = g.Items.Count(i => i.FromDesktop);
            var msg = "Excluir o grupo “" + g.Name + "”?";
            if (back > 0) msg += "\n\n" + (back == 1 ? "1 atalho volta" : back + " atalhos voltam") + " para a área de trabalho.";
            if (!Ui.Confirm(msg)) return;
            var returned = new List<string>();
            Ui.Try("excluir o grupo", () => returned = Store.RemoveGroup(g));
            if (!Store.Config.Groups.Contains(g) && _windows.TryGetValue(g.Id, out var w)) { _windows.Remove(g.Id); w.Close(); }
            Changed(g);
            Settle(returned, CenterOf(g));
        }

        /// <summary>Salva e atualiza a janela do grupo (todas, se nulo) e o painel.</summary>
        public void Changed(Group g = null, bool fromManager = false)
        {
            Store.Save();
            foreach (var w in _windows.Values)
                if (g == null || w.Group == g) { w.Place(); w.Render(); }
            if (!fromManager) _manager?.Reload();
        }

        // ---- atalhos ----

        public void AddPaths(Group g, IEnumerable<string> paths, int index = -1)
        {
            foreach (var p in paths)
                Ui.Try("adicionar " + p, () =>
                {
                    if (Store.Add(g, p, Shell.DisplayName(p), index) != null && index >= 0) index++;
                });
            Changed(g);
        }

        public void AddApps(Group g)
        {
            var w = new AppPickerWindow(g);
            w.Show();
            w.Activate();
        }

        public void AddFiles(Group g)
        {
            var d = new OpenFileDialog { Title = "Adicionar a “" + g.Name + "”", Multiselect = true, DereferenceLinks = false, Filter = "Programas e atalhos|*.exe;*.lnk;*.url;*.bat;*.cmd;*.msc|Todos os arquivos|*.*" };
            if (d.ShowDialog() == true) AddPaths(g, d.FileNames);
        }

        public void AddFolder(Group g)
        {
            using (var d = new WF.FolderBrowserDialog { Description = "Pasta para adicionar a “" + g.Name + "”" })
                if (d.ShowDialog() == WF.DialogResult.OK) AddPaths(g, new[] { d.SelectedPath });
        }

        public void AddSite(Group g, string url = null)
        {
            if (url == null)
            {
                var text = Ui.Prompt("Adicionar site", "Endereço do site", "", t => Shell.Site(t) == null ? "Digite um endereço válido, como exemplo.com" : null);
                if (text == null) return;
                url = Shell.Site(text);
            }
            var host = new Uri(url).Host;
            if (host.StartsWith("www.")) host = host.Substring(4);
            Ui.Try("adicionar o site", () => Store.AddSite(g, url, host));
            Changed(g);
        }

        public void RenameItem(Group g, Shortcut it)
        {
            var n = Ui.Prompt("Renomear atalho", "Nome", it.Name, Ui.Required);
            if (n != null) { it.Name = n.Trim(); Changed(g); }
        }

        public void RemoveItem(Group g, Shortcut it)
        {
            string back = null;
            Ui.Try("remover o atalho", () => back = Store.Remove(g, it));
            Shell.Forget(it.Path);
            Changed(g);
            if (back != null) Settle(new List<string> { back }, CenterOf(g));
        }

        /// <summary>Tira do grupo e põe na área de trabalho, no ponto onde foi solto ou perto do grupo.</summary>
        public void ToDesktop(Group g, Shortcut it, POINT? at = null)
        {
            if (Shell.IsVisibleSystemIcon(it.Path)) { RemoveItem(g, it); return; }
            string path = null;
            Ui.Try("mover “" + it.Name + "” para a área de trabalho", () => path = Store.ToDesktop(g, it, Shell.CreateLink));
            if (path == null) return;
            Shell.Forget(it.Path);
            Changed(g);
            Settle(new List<string> { path }, at ?? CenterOf(g));
        }

        static POINT CenterOf(Group g)
        {
            var s = DesktopGrid.Find(g.Monitor);
            var c = g.Footprint.Fit(s.Cols, s.Rows);
            return new POINT { X = s.X + c.Col * DesktopGrid.Cx + c.Cols * DesktopGrid.Cx / 2, Y = s.Y + c.Row * DesktopGrid.Cy + c.Rows * DesktopGrid.Cy / 2 };
        }

        /// <summary>
        /// O Explorer põe ícone novo na primeira vaga, que pode ficar atrás de um grupo.
        /// Espera os ícones aparecerem e os leva para uma célula visível.
        /// </summary>
        void Settle(List<string> paths, POINT near, int tries = 10)
        {
            if (paths.Count == 0) return;
            if (tries == 10) foreach (var p in paths) Native.SHChangeNotify(2 /* SHCNE_CREATE */, 5 /* SHCNF_PATHW */, p, null);
            After(300, () =>
            {
                try
                {
                    int n = DesktopGrid.PlaceIcons(paths, near, s => OthersOn(s, null));
                    if (n >= 0 && n < paths.Count && tries > 1) Settle(paths, near, tries - 1);
                }
                catch (Exception e) { Log.Write("Posicionar ícones devolvidos", e); }
            });
        }

        public void RevealHidden()
        {
            try
            {
                int n = DesktopGrid.PlaceIcons(null, null, s => OthersOn(s, null));
                if (n < 0) Ui.Error("O Windows está com “Organizar ícones automaticamente” ligado e não deixa mover os ícones.\n\nDesligue em: botão direito na área de trabalho > Exibir.");
                else Ui.Info(n == 0 ? "Nenhum ícone escondido atrás dos grupos." : n == 1 ? "1 ícone voltou a aparecer." : n + " ícones voltaram a aparecer.");
            }
            catch (Exception e) { Log.Write("Mostrar ícones escondidos", e); Ui.Error("Não foi possível mover os ícones.\n\n" + e.Message); }
        }
    }
}
