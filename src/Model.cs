using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;

namespace DeskGrupos
{
    [DataContract]
    public class Shortcut
    {
        [DataMember] public string Id = Guid.NewGuid().ToString("N");
        [DataMember] public string Name = "";
        /// <summary>Arquivo, pasta ou nome do shell (shell:AppsFolder\...).</summary>
        [DataMember] public string Path = "";
        /// <summary>O .lnk/.url mora na pasta do DeskGrupos.</summary>
        [DataMember] public bool Managed;
        /// <summary>Saiu da área de trabalho; volta para lá quando for removido do grupo.</summary>
        [DataMember] public bool FromDesktop;
    }

    [DataContract]
    public class Group
    {
        [DataMember] public string Id = Guid.NewGuid().ToString("N");
        [DataMember] public string Name = "Novo grupo";
        [DataMember] public string Monitor = "";
        [DataMember] public int Col;
        [DataMember] public int Row;
        [DataMember] public int Cols = 2;
        [DataMember] public int Rows = 2;
        [DataMember] public string IconSize = "M";
        [DataMember] public bool ShowNames;
        /// <summary>Fica do tamanho de um ícone; o clique abre em Cols x Rows.</summary>
        [DataMember] public bool Collapsed;
        [DataMember] public string Color = "#9AA0AA";
        [DataMember] public int Opacity = 55;
        [DataMember] public List<Shortcut> Items = new List<Shortcut>();

        /// <summary>O que o grupo ocupa na grade quando ninguém está mexendo nele.</summary>
        public Cells Footprint => Collapsed ? new Cells(Col, Row, 1, 1) : new Cells(Col, Row, Cols, Rows);
    }

    [DataContract]
    public class Config
    {
        [DataMember] public int Version = 1;
        [DataMember] public bool Locked;
        [DataMember] public bool MoveFromDesktop = true;
        [DataMember] public List<Group> Groups = new List<Group>();
    }

    /// <summary>Configuração e pasta de atalhos. Sem dependência de interface, para poder ser testado.</summary>
    public class Store
    {
        public readonly string Dir, LinksDir, DesktopDir, PublicDesktopDir;
        public Config Config = new Config();
        string ConfigPath => Path.Combine(Dir, "config.json");

        public Store(string dir, string desktopDir, string publicDesktopDir = null)
        {
            PublicDesktopDir = publicDesktopDir;
            Dir = dir;
            DesktopDir = desktopDir;
            LinksDir = Path.Combine(dir, "Atalhos");
            Directory.CreateDirectory(LinksDir);
        }

        /// <summary>Devolve o caminho da cópia de segurança se o arquivo estava corrompido.</summary>
        public string Load()
        {
            if (!File.Exists(ConfigPath)) return null;
            try
            {
                using (var s = File.OpenRead(ConfigPath))
                    Config = (Config)new DataContractJsonSerializer(typeof(Config)).ReadObject(s) ?? new Config();
                Normalize();
                return null;
            }
            catch (Exception e) when (e is SerializationException || e is FormatException || e is InvalidCastException || e is System.Xml.XmlException)
            {
                var bad = Path.Combine(Dir, "config-corrompido-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".json");
                File.Copy(ConfigPath, bad, true);
                Config = new Config();
                return bad;
            }
        }

        void Normalize()
        {
            // O desserializador não roda os inicializadores: campos ausentes chegam nulos.
            Config.Groups = Config.Groups ?? new List<Group>();
            Config.Groups.RemoveAll(g => g == null);
            foreach (var g in Config.Groups)
            {
                g.Id = g.Id ?? Guid.NewGuid().ToString("N");
                g.Name = g.Name ?? "";
                g.Monitor = g.Monitor ?? "";
                g.Cols = Math.Max(1, g.Cols);
                g.Rows = Math.Max(1, g.Rows);
                g.Col = Math.Max(0, g.Col);
                g.Row = Math.Max(0, g.Row);
                if (g.IconSize != "P" && g.IconSize != "G") g.IconSize = "M";
                g.Color = g.Color ?? "#9AA0AA";
                g.Opacity = Math.Max(5, Math.Min(100, g.Opacity));
                g.Items = g.Items ?? new List<Shortcut>();
                g.Items.RemoveAll(i => i == null || string.IsNullOrEmpty(i.Path));
                foreach (var i in g.Items)
                {
                    i.Id = i.Id ?? Guid.NewGuid().ToString("N");
                    i.Name = i.Name ?? "";
                }
            }
        }

        public void Save()
        {
            var tmp = ConfigPath + ".tmp";
            using (var s = File.Create(tmp))
            using (var w = JsonReaderWriterFactory.CreateJsonWriter(s, Encoding.UTF8, false, true))
                new DataContractJsonSerializer(typeof(Config)).WriteObject(w, Config);
            if (File.Exists(ConfigPath)) File.Replace(tmp, ConfigPath, null);
            else File.Move(tmp, ConfigPath);
        }

        static bool IsLink(string path)
        {
            var ext = Path.GetExtension(path);
            return ext.Equals(".lnk", StringComparison.OrdinalIgnoreCase) || ext.Equals(".url", StringComparison.OrdinalIgnoreCase);
        }

        static string UniquePath(string dir, string fileName)
        {
            var name = Path.GetFileNameWithoutExtension(fileName);
            var ext = Path.GetExtension(fileName);
            var p = Path.Combine(dir, fileName);
            for (int n = 2; File.Exists(p) || Directory.Exists(p); n++) p = Path.Combine(dir, name + " (" + n + ")" + ext);
            return p;
        }

        /// <summary>Adiciona um arquivo, pasta ou nome do shell. Nulo se já estava no grupo.</summary>
        public Shortcut Add(Group g, string path, string name, int index = -1)
        {
            if (g.Items.Any(i => i.Path.Equals(path, StringComparison.OrdinalIgnoreCase))) return null;
            var it = new Shortcut { Path = path, Name = name };
            if (IsLink(path) && File.Exists(path))
            {
                var dest = UniquePath(LinksDir, Path.GetFileName(path));
                if (Same(Path.GetDirectoryName(path), DesktopDir) && Config.MoveFromDesktop) { File.Move(path, dest); it.FromDesktop = true; }
                else File.Copy(path, dest);
                it.Path = dest;
                it.Managed = true;
            }
            Insert(g, it, index);
            Save();
            return it;
        }

        static string SafeName(string name)
        {
            var file = new string(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) || "\\/:*?\"<>|".IndexOf(c) >= 0 ? '_' : c).ToArray()).Trim(' ', '.');
            return file.Length == 0 ? "Atalho" : file.Length > 80 ? file.Substring(0, 80) : file;
        }

        public Shortcut AddSite(Group g, string url, string name)
        {
            var file = SafeName(name);
            var dest = UniquePath(LinksDir, file + ".url");
            File.WriteAllText(dest, "[InternetShortcut]\r\nURL=" + url + "\r\n", new UTF8Encoding(false));
            var it = new Shortcut { Path = dest, Name = name, Managed = true };
            g.Items.Add(it);
            Save();
            return it;
        }

        static void Insert(Group g, Shortcut it, int index)
        {
            if (index < 0 || index > g.Items.Count) g.Items.Add(it); else g.Items.Insert(index, it);
        }

        /// <summary>Tira do grupo. O que veio da área de trabalho volta para ela, e o caminho é devolvido.</summary>
        public string Remove(Group g, Shortcut it)
        {
            string back = null;
            if (it.Managed && File.Exists(it.Path))
            {
                if (it.FromDesktop) back = PutBack(it.Path);
                else File.Delete(it.Path);
            }
            g.Items.Remove(it);
            Save();
            return back;
        }

        /// <summary>Tira do grupo e deixa na área de trabalho, venha de onde vier. link cria um .lnk para o caminho.</summary>
        public string ToDesktop(Group g, Shortcut it, Action<string, string> link)
        {
            string dest;
            if (it.Managed) dest = PutBack(it.Path);
            else if (OnDesktop(it.Path)) dest = it.Path;
            else link(it.Path, dest = UniquePath(DesktopDir, SafeName(it.Name) + ".lnk"));
            g.Items.Remove(it);
            Save();
            return dest;
        }

        bool OnDesktop(string path)
        {
            if (path.IndexOf("::") >= 0 || path.StartsWith("shell:", StringComparison.OrdinalIgnoreCase)) return false;
            var dir = Path.GetDirectoryName(path);
            return Same(dir, DesktopDir) || Same(dir, PublicDesktopDir);
        }

        static bool Same(string a, string b) =>
            !string.IsNullOrEmpty(a) && !string.IsNullOrEmpty(b) && a.TrimEnd('\\', '/').Equals(b.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);

        string PutBack(string path)
        {
            // Se o original ficou lá (atalho de todos os usuários, por exemplo), não duplica.
            foreach (var dir in new[] { DesktopDir, PublicDesktopDir })
            {
                if (string.IsNullOrEmpty(dir)) continue;
                var twin = Path.Combine(dir, Path.GetFileName(path));
                if (File.Exists(twin) && File.ReadAllBytes(twin).SequenceEqual(File.ReadAllBytes(path))) { File.Delete(path); return twin; }
            }
            var dest = UniquePath(DesktopDir, Path.GetFileName(path));
            File.Move(path, dest);
            return dest;
        }

        /// <summary>Exclui o grupo e diz o que voltou para a área de trabalho.</summary>
        public List<string> RemoveGroup(Group g)
        {
            var back = g.Items.ToList().Select(it => Remove(g, it)).Where(p => p != null).ToList();
            Config.Groups.Remove(g);
            Save();
            return back;
        }

        /// <summary>Move um atalho dentro do grupo ou entre grupos; before nulo = fim.</summary>
        public void MoveItem(Group from, Shortcut it, Group to, Shortcut before)
        {
            if (it == before) return;
            from.Items.Remove(it);
            Insert(to, it, before == null ? -1 : to.Items.IndexOf(before));
            Save();
        }
    }
}
