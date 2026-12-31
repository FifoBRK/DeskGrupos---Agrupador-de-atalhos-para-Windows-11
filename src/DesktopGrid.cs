using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace DeskGrupos
{
    public class Screen
    {
        public string Id, Label;
        public RECT Bounds, Work;
        public bool Primary;
        /// <summary>Canto da célula (0,0), em pixels da tela.</summary>
        public int X, Y;
        public int Cols, Rows;
    }

    /// <summary>A grade de ícones do Windows, lida do próprio Explorer, em cada tela.</summary>
    static class DesktopGrid
    {
        public static int Cx = 76, Cy = 100;
        public static List<Screen> Screens = new List<Screen>();
        static List<POINT> _icons = new List<POINT>();
        static string _signature;

        /// <summary>Janela de topo que contém os ícones (Progman ou WorkerW).</summary>
        public static IntPtr DesktopWindow { get; private set; }
        static IntPtr _view, _list;

        static void FindDesktop()
        {
            if (_list != IntPtr.Zero && Native.IsWindow(_list)) return;
            IntPtr top = Native.FindWindow("Progman", null);
            _view = top == IntPtr.Zero ? IntPtr.Zero : Native.FindWindowEx(top, IntPtr.Zero, "SHELLDLL_DefView", null);
            if (_view == IntPtr.Zero)
                Native.EnumWindows((h, _) =>
                {
                    var v = Native.FindWindowEx(h, IntPtr.Zero, "SHELLDLL_DefView", null);
                    if (v == IntPtr.Zero) return true;
                    var sb = new StringBuilder(64);
                    Native.GetClassName(h, sb, 64);
                    if (sb.ToString() != "WorkerW") return true;
                    top = h; _view = v;
                    return false;
                }, IntPtr.Zero);
            DesktopWindow = top;
            _list = _view == IntPtr.Zero ? IntPtr.Zero : Native.FindWindowEx(_view, IntPtr.Zero, "SysListView32", null);
        }

        static bool ReadSpacing(out int cx, out int cy)
        {
            cx = cy = 0;
            const uint LVM_GETITEMSPACING = 0x1033, ABORTIFHUNG = 2;
            if (_list != IntPtr.Zero &&
                Native.SendMessageTimeout(_list, LVM_GETITEMSPACING, IntPtr.Zero, IntPtr.Zero, ABORTIFHUNG, 300, out var r) != IntPtr.Zero)
            {
                long v = r.ToInt64();
                cx = (int)(v & 0xFFFF);
                cy = (int)((v >> 16) & 0xFFFF);
            }
            return cx >= 30 && cy >= 30;
        }

        /// <summary>Relê telas e espaçamento. Verdadeiro se algo mudou desde a última vez.</summary>
        public static bool Refresh()
        {
            FindDesktop();
            if (!ReadSpacing(out int cx, out int cy))
            {
                if (_signature != null && _list != IntPtr.Zero) { cx = Cx; cy = Cy; } // Explorer ocupado: mantém o que havia
                else { cx = Math.Max(60, Native.GetSystemMetrics(38)); cy = Math.Max(80, Native.GetSystemMetrics(39) + 24); }
            }
            var screens = ReadScreens();
            if (screens.Count == 0) return false;
            var sig = cx + "x" + cy + "|" + _list + "|" + string.Join("|", screens.Select(s => s.Id + s.Work.Left + "," + s.Work.Top + "," + s.Work.Right + "," + s.Work.Bottom));
            if (sig == _signature) return false;
            _signature = sig;
            Cx = cx; Cy = cy;
            Screens = screens;
            Calibrate();
            return true;
        }

        static List<Screen> ReadScreens()
        {
            var list = new List<Screen>();
            Native.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr m, IntPtr dc, ref RECT r, IntPtr d) =>
            {
                var mi = new Native.MONITORINFOEX { Size = Marshal.SizeOf(typeof(Native.MONITORINFOEX)) };
                if (!Native.GetMonitorInfo(m, ref mi)) return true;
                // O caminho do dispositivo identifica o monitor mesmo que o Windows renumere as telas.
                var dd = new Native.DISPLAY_DEVICE { Size = Marshal.SizeOf(typeof(Native.DISPLAY_DEVICE)) };
                bool ok = Native.EnumDisplayDevices(mi.Device, 0, ref dd, 1);
                list.Add(new Screen { Id = ok && !string.IsNullOrEmpty(dd.Id) ? dd.Id : mi.Device, Bounds = mi.Bounds, Work = mi.Work, Primary = (mi.Flags & 1) != 0 });
                return true;
            }, IntPtr.Zero);
            list = list.OrderBy(s => s.Bounds.Left).ThenBy(s => s.Bounds.Top).ToList();
            for (int i = 0; i < list.Count; i++)
                list[i].Label = "Tela " + (i + 1) + (list[i].Primary ? " (principal)" : "");
            return list;
        }

        /// <summary>Descobre onde a grade começa em cada tela a partir dos ícones que já estão nela.</summary>
        static void Calibrate()
        {
            _icons = ReadIconCells();
            foreach (var s in Screens)
            {
                var mine = _icons.Where(p => s.Bounds.Contains(new POINT { X = p.X + Cx / 2, Y = p.Y + Cy / 2 })).ToList();
                s.X = s.Work.Left + Cells.GridOffset(mine.Select(p => p.X - s.Work.Left).ToList(), Cx);
                s.Y = s.Work.Top + Cells.GridOffset(mine.Select(p => p.Y - s.Work.Top).ToList(), Cy);
                s.Cols = Math.Max(1, (s.Work.Right - s.X) / Cx);
                s.Rows = Math.Max(1, (s.Work.Bottom - s.Y) / Cy);
            }
        }

        static List<POINT> ReadIconCells()
        {
            var res = new List<POINT>();
            if (_view == IntPtr.Zero || _list == IntPtr.Zero) return res;
            try
            {
                var fv = FolderView();
                fv.GetViewModeAndIconSize(out _, out int icon);
                fv.ItemCount(2 /* SVGIO_ALLVIEW */, out int n);
                for (int i = 0; i < Math.Min(n, 1000); i++)
                {
                    fv.Item(i, out var pidl);
                    if (pidl == IntPtr.Zero) continue;
                    try
                    {
                        fv.GetItemPosition(pidl, out var p);
                        Native.ClientToScreen(_list, ref p);
                        p.X -= Math.Max(0, (Cx - icon) / 2); // a posição é a da imagem; a célula começa antes
                        p.Y -= 2;
                        res.Add(p);
                    }
                    finally { Native.CoTaskMemFree(pidl); }
                }
            }
            catch (Exception e) { Log.Write("Grade: posições dos ícones indisponíveis, usando o canto da tela", e); res.Clear(); }
            return res;
        }

        /// <summary>
        /// Leva ícones da área de trabalho para células visíveis: os de paths para perto de near;
        /// com paths nulo, todos os que estão atrás de grupos. Devolve quantos moveu, ou -1 se o
        /// Windows não deixa (organização automática ligada).
        /// </summary>
        public static int PlaceIcons(ICollection<string> paths, POINT? near, Func<Screen, List<Cells>> groups)
        {
            if (_view == IntPtr.Zero || _list == IntPtr.Zero) return 0;
            var fv = FolderView();
            if (fv.GetAutoArrange() == 0) return -1;
            fv.GetViewModeAndIconSize(out _, out int icon);
            var iidFolder = new Guid("000214e6-0000-0000-c000-000000000046");
            fv.GetFolder(ref iidFolder, out var folder);
            var pidls = new List<IntPtr>();
            try
            {
                fv.ItemCount(2, out int n);
                var pos = new List<POINT>();
                for (int i = 0; i < n; i++)
                {
                    fv.Item(i, out var pidl);
                    if (pidl == IntPtr.Zero) continue;
                    pidls.Add(pidl);
                    fv.GetItemPosition(pidl, out var p);
                    Native.ClientToScreen(_list, ref p);
                    pos.Add(new POINT { X = p.X + icon / 2, Y = p.Y - 2 + Cy / 2 }); // centro da célula
                }
                Cells CellOf(Screen s, POINT p) => new Cells(Math.Max(0, Math.Min(s.Cols - 1, (p.X - s.X) / Cx)), Math.Max(0, Math.Min(s.Rows - 1, (p.Y - s.Y) / Cy)), 1, 1);
                int moved = 0;
                for (int i = 0; i < pidls.Count; i++)
                {
                    var from = At(pos[i]) ?? Find(null);
                    if (paths == null ? !groups(from).Any(g => g.Hits(CellOf(from, pos[i]))) : !paths.Contains(FilePath(folder, pidls[i]), StringComparer.OrdinalIgnoreCase)) continue;
                    var target = near ?? pos[i];
                    var s = At(target) ?? from;
                    var busy = groups(s);
                    for (int j = 0; j < pos.Count; j++) if (j != i && s.Bounds.Contains(pos[j])) busy.Add(CellOf(s, pos[j]));
                    var free = Cells.Nearest(s.Cols, s.Rows, CellOf(s, target), busy);
                    if (free == null) continue;
                    int x = s.X + free.Value.Col * Cx, y = s.Y + free.Value.Row * Cy;
                    pos[i] = new POINT { X = x + Cx / 2, Y = y + Cy / 2 };
                    var pt = new POINT { X = x + Math.Max(0, (Cx - icon) / 2), Y = y + 2 };
                    Native.ScreenToClient(_list, ref pt);
                    var id = pidls[i];
                    fv.SelectAndPositionItems(1, ref id, ref pt, 0x80 /* SVSI_POSITIONITEM */);
                    moved++;
                }
                return moved;
            }
            finally
            {
                foreach (var p in pidls) Native.CoTaskMemFree(p);
                Marshal.Release(folder);
            }
        }

        static string FilePath(IntPtr folder, IntPtr pidl)
        {
            var iid = typeof(IShellItem).GUID;
            IShellItem it;
            try { Native.SHCreateItemWithParent(IntPtr.Zero, folder, pidl, ref iid, out it); }
            catch (COMException) { return ""; }
            if (it.GetDisplayName(0x80058000 /* SIGDN_FILESYSPATH */, out var p) != 0 || p == IntPtr.Zero) return "";
            try { return Marshal.PtrToStringUni(p); } finally { Native.CoTaskMemFree(p); }
        }

        /// <summary>O ponto está sobre a área de trabalho livre, sem nenhuma janela na frente?</summary>
        public static bool IsDesktop(POINT p)
        {
            var top = Native.GetAncestor(Native.WindowFromPoint(p), 2 /* GA_ROOT */);
            if (top == IntPtr.Zero || top == Native.GetDesktopWindow()) return true;
            var sb = new StringBuilder(64);
            Native.GetClassName(top, sb, 64);
            return sb.ToString() == "Progman" || sb.ToString() == "WorkerW";
        }

        static IFolderView2 FolderView()
        {
            var windows = (IShellWindows)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("9ba05972-f6a8-11cf-a442-00a0c90a8f39")));
            object loc = 0 /* CSIDL_DESKTOP */, root = null;
            var disp = windows.FindWindowSW(ref loc, ref root, 8 /* SWC_DESKTOP */, out _, 1 /* SWFO_NEEDDISPATCH */);
            var sid = new Guid("4c96be40-915c-11cf-99d3-00aa004ae837");
            var iid = typeof(IShellBrowser).GUID;
            ((IServiceProviderCom)disp).QueryService(ref sid, ref iid, out var browser);
            ((IShellBrowser)browser).QueryActiveShellView(out var view);
            return (IFolderView2)view;
        }

        public static Screen Find(string id) =>
            Screens.FirstOrDefault(s => s.Id == id) ?? Screens.FirstOrDefault(s => s.Primary) ?? Screens[0];

        public static Screen At(POINT p) => Screens.FirstOrDefault(s => s.Bounds.Contains(p));

        /// <summary>Células ocupadas por ícones do Windows, para um grupo novo não nascer em cima deles.</summary>
        public static List<Cells> IconCells(Screen s)
        {
            _icons = ReadIconCells();
            return _icons.Select(p => new { X = p.X + Cx / 2, Y = p.Y + Cy / 2 })
                .Where(p => s.Bounds.Contains(new POINT { X = p.X, Y = p.Y }))
                .Select(p => new Cells(Math.Max(0, (p.X - s.X) / Cx), Math.Max(0, (p.Y - s.Y) / Cy), 1, 1)).ToList();
        }
    }

    static class Log
    {
        public static string File;
        public static void Write(string what, Exception e)
        {
            try
            {
                var fi = new System.IO.FileInfo(File);
                if (fi.Exists && fi.Length > 500_000) fi.Delete();
                System.IO.File.AppendAllText(File, DateTime.Now.ToString("s") + " " + what + "\r\n" + e + "\r\n\r\n");
            }
            catch (Exception) { /* sem log, o app continua */ }
        }
    }
}
