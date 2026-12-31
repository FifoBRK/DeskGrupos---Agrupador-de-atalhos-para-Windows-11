using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DeskGrupos
{
    public class InstalledApp { public string Name { get; set; } public string Path { get; set; } }

    /// <summary>Ícones, nomes, abertura e lista de aplicativos, tudo pelo shell do Windows.</summary>
    static class Shell
    {
        static readonly BlockingCollection<Action> _queue = new BlockingCollection<Action>();
        static readonly ConcurrentDictionary<string, Task<ImageSource>> _icons = new ConcurrentDictionary<string, Task<ImageSource>>(StringComparer.OrdinalIgnoreCase);

        static Shell()
        {
            // Extensões de shell pedem STA; uma thread só para elas mantém a interface livre.
            var t = new Thread(() => { foreach (var a in _queue.GetConsumingEnumerable()) a(); }) { IsBackground = true, Name = "shell" };
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
        }

        static Task<T> Run<T>(Func<T> f)
        {
            var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
            _queue.Add(() => { try { tcs.SetResult(f()); } catch (Exception e) { tcs.SetException(e); } });
            return tcs.Task;
        }

        static object Item(string path, Guid iid)
        {
            Native.SHCreateItemFromParsingName(path, IntPtr.Zero, ref iid, out var o);
            return o;
        }

        static string NameOf(IShellItem item, uint sigdn)
        {
            if (item.GetDisplayName(sigdn, out var p) != 0 || p == IntPtr.Zero) return null;
            try { return Marshal.PtrToStringUni(p); } finally { Native.CoTaskMemFree(p); }
        }

        public static string DisplayName(string path)
        {
            string name = null;
            try { name = NameOf((IShellItem)Item(path, typeof(IShellItem).GUID), 0); }
            catch (Exception e) when (e is COMException || e is IOException || e is ArgumentException || e is UnauthorizedAccessException) { }
            if (string.IsNullOrEmpty(name)) name = Path.GetFileName(path.TrimEnd('\\'));
            if (string.IsNullOrEmpty(name)) name = path;
            foreach (var ext in new[] { ".lnk", ".url", ".exe" })
                if (name.EndsWith(ext, StringComparison.OrdinalIgnoreCase)) name = name.Substring(0, name.Length - ext.Length);
            return name;
        }

        /// <summary>Tudo o que aparece no menu Iniciar, inclusive aplicativos da Microsoft Store.</summary>
        public static Task<List<InstalledApp>> InstalledApps() => Run(() =>
        {
            var res = new List<InstalledApp>();
            try { AppsFolder(res); }
            catch (Exception e) { Log.Write("shell:AppsFolder indisponível, lendo o menu Iniciar", e); }
            if (res.Count == 0) StartMenu(res);
            return res.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        });

        static void AppsFolder(List<InstalledApp> res)
        {
            var folder = (IShellItem)Item("shell:AppsFolder", typeof(IShellItem).GUID);
            Guid bhid = new Guid("94f60519-2850-4924-aa5a-d15e84868039"), iid = typeof(IEnumShellItems).GUID;
            folder.BindToHandler(IntPtr.Zero, ref bhid, ref iid, out var o);
            var en = (IEnumShellItems)o;
            while (en.Next(1, out var it, out var n) == 0 && n == 1)
            {
                var name = NameOf(it, 0);
                var id = NameOf(it, 0x80018001); // nome relativo: o identificador do aplicativo
                if (!string.IsNullOrEmpty(name) && !string.IsNullOrEmpty(id))
                    res.Add(new InstalledApp { Name = name, Path = "shell:AppsFolder\\" + id });
            }
        }

        static void StartMenu(List<InstalledApp> res)
        {
            foreach (var root in new[] { Environment.SpecialFolder.CommonPrograms, Environment.SpecialFolder.Programs })
                try
                {
                    var dir = Environment.GetFolderPath(root);
                    if (Directory.Exists(dir))
                        foreach (var f in Directory.EnumerateFiles(dir, "*.lnk", SearchOption.AllDirectories))
                            res.Add(new InstalledApp { Name = Path.GetFileNameWithoutExtension(f), Path = f });
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { Log.Write("Menu Iniciar", e); }
        }

        public static Task<ImageSource> Icon(string path) => _icons.GetOrAdd(path, p => Run(() =>
        {
            try { return Load(p); }
            catch (Exception e) { Log.Write("Ícone de " + p, e); return null; }
        }));

        public static void Forget(string path) => _icons.TryRemove(path, out _);

        static ImageSource Load(string path)
        {
            var f = (IShellItemImageFactory)Item(path, typeof(IShellItemImageFactory).GUID);
            return Image(f, 128) ?? Image(f, 48) ?? Classic(path);
        }

        /// <summary>Ícone comum de 32 px, para quando o shell não entrega o grande.</summary>
        static ImageSource Classic(string path)
        {
            var fi = new Native.SHFILEINFO();
            if (Native.SHGetFileInfo(path, 0, ref fi, Marshal.SizeOf(typeof(Native.SHFILEINFO)), 0x100) == IntPtr.Zero || fi.Icon == IntPtr.Zero) return null;
            try
            {
                var src = System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(fi.Icon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                src.Freeze();
                return src;
            }
            finally { Native.DestroyIcon(fi.Icon); }
        }

        static BitmapSource Image(IShellItemImageFactory f, int px)
        {
            if (f.GetImage(new SIZE { W = px, H = px }, 0, out var hb) != 0 || hb == IntPtr.Zero) return null;
            return FromHBitmap(hb);
        }

        /// <summary>Copia o bitmap preservando a transparência e o libera.</summary>
        static BitmapSource FromHBitmap(IntPtr hb)
        {
            try
            {
                Native.GetObject(hb, Marshal.SizeOf(typeof(Native.BITMAP)), out var bm);
                int w = bm.Width, h = Math.Abs(bm.Height);
                var bi = new Native.BITMAPINFO { Size = 40, Width = w, Height = -h, Planes = 1, BitCount = 32 };
                var bits = new byte[w * h * 4];
                var dc = Native.GetDC(IntPtr.Zero);
                int lines = Native.GetDIBits(dc, hb, 0, (uint)h, bits, ref bi, 0);
                Native.ReleaseDC(IntPtr.Zero, dc);
                if (lines == 0) return null;

                bool alpha = false; // sem nenhum alfa = bitmap opaco
                for (int i = 3; i < bits.Length && !alpha; i += 4) alpha = bits[i] != 0;
                if (!alpha && bits.All(b => b == 0)) return null; // veio em branco
                BitmapSource src = BitmapSource.Create(w, h, 96, 96, alpha ? PixelFormats.Pbgra32 : PixelFormats.Bgr32, null, bits, w * 4);
                if (alpha && IconBits.Crop(bits, w, h, out int x, out int y, out int side))
                    src = new CroppedBitmap(src, new Int32Rect(x, y, side, side));
                src.Freeze();
                return src;
            }
            finally { Native.DeleteObject(hb); }
        }

        public static bool IsFile(string path) => !path.StartsWith("shell:", StringComparison.OrdinalIgnoreCase);

        public static void Open(Shortcut it, bool admin = false)
        {
            try
            {
                var psi = new ProcessStartInfo(it.Path) { UseShellExecute = true };
                if (IsFile(it.Path) && File.Exists(it.Path) && !it.Managed) psi.WorkingDirectory = Path.GetDirectoryName(it.Path);
                if (admin) psi.Verb = "runas";
                Process.Start(psi);
            }
            catch (System.ComponentModel.Win32Exception e) when (e.NativeErrorCode == 1223) { /* o usuário cancelou o UAC */ }
            catch (Exception e)
            {
                Log.Write("Abrir " + it.Path, e);
                Ui.Error("Não foi possível abrir “" + it.Name + "”.\n\n" + e.Message + "\n\n" + it.Path);
            }
        }

        /// <summary>Cria um .lnk para qualquer coisa que o shell conheça: programa, pasta ou aplicativo da Store.</summary>
        public static void CreateLink(string target, string lnk)
        {
            Native.SHParseDisplayName(target, IntPtr.Zero, out var pidl, 0, out _);
            try
            {
                var link = (IShellLink)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("00021401-0000-0000-c000-000000000046")));
                link.SetIDList(pidl);
                ((System.Runtime.InteropServices.ComTypes.IPersistFile)link).Save(lnk, true);
            }
            finally { Native.CoTaskMemFree(pidl); }
        }

        /// <summary>Lixeira, Este Computador etc. que já estão visíveis na área de trabalho.</summary>
        public static bool IsVisibleSystemIcon(string path)
        {
            int i = path.IndexOf("::{", StringComparison.Ordinal);
            if (i < 0 || path.IndexOf('\\', i) >= 0) return false;
            var clsid = path.Substring(i + 2);
            var v = Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\HideDesktopIcons\NewStartPanel", clsid, null);
            bool recycleBin = clsid.Equals("{645FF040-5081-101B-9F08-00AA002F954E}", StringComparison.OrdinalIgnoreCase);
            return v is int n ? n == 0 : recycleBin; // sem registro, o Windows só mostra a Lixeira
        }

        public static void Reveal(string path) => Process.Start("explorer.exe", "/select,\"" + path + "\"");

        /// <summary>O que foi solto: arquivos, itens do shell (menu Iniciar, Este Computador) ou um link do navegador.</summary>
        public static List<string> Dropped(IDataObject data, out string url)
        {
            url = null;
            if (data.GetDataPresent(DataFormats.FileDrop) && data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0)
                return files.ToList();
            var res = new List<string>();
            if (data.GetDataPresent("Shell IDList Array") && data is System.Runtime.InteropServices.ComTypes.IDataObject com)
            {
                try
                {
                    var iid = typeof(IShellItemArray).GUID;
                    Native.SHCreateShellItemArrayFromDataObject(com, ref iid, out var arr);
                    arr.GetCount(out var n);
                    for (uint i = 0; i < n; i++)
                    {
                        arr.GetItemAt(i, out var it);
                        var p = NameOf(it, 0x80028000); // SIGDN_DESKTOPABSOLUTEPARSING
                        if (string.IsNullOrEmpty(p)) continue;
                        const string apps = "::{4234d49b-0245-4df3-b780-3893943456e1}\\";
                        if (p.StartsWith(apps, StringComparison.OrdinalIgnoreCase)) p = "shell:AppsFolder\\" + p.Substring(apps.Length);
                        else if (p.StartsWith("::")) p = "shell:" + p;
                        res.Add(p);
                    }
                }
                catch (Exception e) { Log.Write("Soltar itens do shell", e); }
                if (res.Count > 0) return res;
            }
            if (data.GetDataPresent(DataFormats.UnicodeText) && data.GetData(DataFormats.UnicodeText) is string text)
                url = Site(text.Trim().Split('\r', '\n')[0], true);
            return res;
        }

        public static bool CanDrop(IDataObject d) =>
            d.GetDataPresent(DataFormats.FileDrop) || d.GetDataPresent("Shell IDList Array") || d.GetDataPresent(DataFormats.UnicodeText);

        /// <summary>Normaliza um endereço; nulo se não for http(s).</summary>
        public static string Site(string text, bool strict = false)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            text = text.Trim();
            if (!strict && !text.Contains("://")) text = "https://" + text;
            return Uri.TryCreate(text, UriKind.Absolute, out var u) && (u.Scheme == "http" || u.Scheme == "https") && u.Host.Contains(".") ? u.AbsoluteUri : null;
        }
    }
}
