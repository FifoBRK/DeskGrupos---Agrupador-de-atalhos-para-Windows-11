using System;
using System.Collections.Generic;
using System.Linq;

namespace DeskGrupos
{
    /// <summary>Quantos ícones cabem no painel e o que vai para a miniatura final.</summary>
    public struct Slots
    {
        public int Cols, Rows, Direct, Overflow;
        public double Icon;
        /// <summary>Pasta fechada: só miniaturas, o clique abre.</summary>
        public bool Mini;

        public static Slots Compute(double w, double h, string size, int count, bool singleCell)
        {
            double slot = size == "P" ? 38 : size == "G" ? 64 : 50;
            double icon = size == "P" ? 28 : size == "G" ? 50 : 38;
            var s = new Slots();
            s.Cols = Math.Max(1, (int)(w / slot));
            s.Rows = Math.Max(1, (int)(h / slot));
            s.Icon = Math.Max(12, Math.Min(icon, Math.Min(w / s.Cols, h / s.Rows) - 6));
            int cap = s.Cols * s.Rows;
            if (singleCell || (cap == 1 && count > 1))
            {
                s.Mini = true;
                s.Overflow = count;
                return s;
            }
            s.Direct = count <= cap ? count : cap - 1;
            s.Overflow = count - s.Direct;
            return s;
        }
    }

    /// <summary>
    /// Disposição com nomes inteiros: cada linha tem a altura do seu nome mais comprido. Se não
    /// couber, diminui primeiro os ícones, depois a letra; só então o resto vai para a miniatura.
    /// </summary>
    public class NamedLayout
    {
        public const double Gap = 3, Pad = 4;
        public int Cols, Direct, Overflow;
        public double Icon, Font, ColWidth;
        public List<double> RowHeights = new List<double>();

        /// <param name="textHeight">Altura do nome do atalho i, com quebra de linha, na largura e letra dadas.</param>
        public static NamedLayout Compute(double w, double h, string size, int count, Func<int, double, double, double> textHeight)
        {
            double nominal = size == "P" ? 28 : size == "G" ? 50 : 38;
            int cols = Math.Max(1, (int)(w / (size == "G" ? 68 : 66)));
            double colW = w / cols;
            nominal = Math.Min(nominal, colW - 6);
            var memo = new Dictionary<(int, double), double>();
            double Text(int i, double font)
            {
                if (!memo.TryGetValue((i, font), out var v)) memo[(i, font)] = v = textHeight(i, colW - 2, font);
                return v;
            }

            NamedLayout Try(double icon, double font, int direct, bool more)
            {
                var l = new NamedLayout { Cols = cols, ColWidth = colW, Icon = icon, Font = font, Direct = direct, Overflow = count - direct };
                int cells = direct + (more ? 1 : 0);
                for (int r = 0; r * cols < cells; r++)
                {
                    double t = 0;
                    for (int i = r * cols; i < Math.Min(direct, (r + 1) * cols); i++) t = Math.Max(t, Text(i, font));
                    l.RowHeights.Add(icon + Gap + t + Pad);
                }
                return l;
            }

            foreach (var (iconScale, font) in new[] { (1.0, 12.0), (0.9, 12.0), (0.8, 12.0), (0.8, 11.0), (0.7, 11.0), (0.7, 10.0), (0.6, 10.0), (0.5, 10.0) })
            {
                var l = Try(Math.Round(Math.Max(16, nominal * iconScale)), font, count, false);
                if (l.RowHeights.Sum() <= h) return l.Spread(h);
            }
            for (int direct = count - 1; direct > 0; direct--)
            {
                var l = Try(Math.Round(Math.Max(16, nominal * 0.7)), 11, direct, true);
                if (l.RowHeights.Sum() <= h) return l.Spread(h);
            }
            return new NamedLayout { Cols = 1, ColWidth = w, Icon = Math.Max(12, Math.Min(nominal, h - 4)), Font = 11, Direct = 0, Overflow = count, RowHeights = { h } };
        }

        /// <summary>Distribui a sobra entre as linhas, sem espalhar demais.</summary>
        NamedLayout Spread(double h)
        {
            if (RowHeights.Count == 0) return this;
            double each = Math.Min(14, (h - RowHeights.Sum()) / RowHeights.Count);
            for (int i = 0; i < RowHeights.Count; i++) RowHeights[i] += each;
            return this;
        }
    }

    public struct Cells
    {
        public int Col, Row, Cols, Rows;
        public Cells(int c, int r, int w, int h) { Col = c; Row = r; Cols = w; Rows = h; }
        public bool Hits(Cells o) => Col < o.Col + o.Cols && o.Col < Col + Cols && Row < o.Row + o.Rows && o.Row < Row + Rows;

        /// <summary>Encaixa numa tela de gw x gh células sem mudar o que está salvo.</summary>
        public Cells Fit(int gw, int gh)
        {
            int w = Math.Max(1, Math.Min(Cols, gw)), h = Math.Max(1, Math.Min(Rows, gh));
            return new Cells(Math.Max(0, Math.Min(Col, gw - w)), Math.Max(0, Math.Min(Row, gh - h)), w, h);
        }

        /// <summary>Primeiro espaço livre, coluna a coluna, como o Windows organiza os ícones.</summary>
        public static Cells? FindFree(int gw, int gh, int w, int h, ICollection<Cells> busy)
        {
            for (int c = 0; c + w <= gw; c++)
                for (int r = 0; r + h <= gh; r++)
                {
                    var t = new Cells(c, r, w, h);
                    if (!busy.Any(b => b.Hits(t))) return t;
                }
            return null;
        }

        /// <summary>A célula livre mais próxima; a própria, se estiver livre.</summary>
        public static Cells? Nearest(int gw, int gh, Cells want, ICollection<Cells> busy)
        {
            Cells? best = null;
            int dist = int.MaxValue;
            for (int c = 0; c < gw; c++)
                for (int r = 0; r < gh; r++)
                {
                    int d = (c - want.Col) * (c - want.Col) + (r - want.Row) * (r - want.Row);
                    var t = new Cells(c, r, 1, 1);
                    if (d < dist && !busy.Any(b => b.Hits(t))) { best = t; dist = d; }
                }
            return best;
        }

        /// <summary>
        /// Deslocamento da grade a partir das posições reais dos ícones; 0 se eles não
        /// concordam entre si (alinhamento à grade desligado).
        /// </summary>
        public static int GridOffset(IList<int> positions, int step)
        {
            if (positions.Count == 0 || step <= 0) return 0;
            var mods = positions.Select(p => ((p % step) + step) % step).ToList();
            int best = 0, votes = 0;
            foreach (var m in mods)
            {
                int v = mods.Count(o => { int d = Math.Abs(o - m); return Math.Min(d, step - d) <= 2; });
                if (v > votes) { votes = v; best = m; }
            }
            if (votes * 10 < mods.Count * 6) return 0;
            return best > step * 3 / 4 ? 0 : best;
        }
    }

    public static class IconBits
    {
        /// <summary>
        /// Programa que só tem ícone pequeno volta do shell perdido num quadro grande, às vezes com
        /// uma moldura em volta. Acha o quadrado que contém só o ícone; falso se ele já está bom.
        /// </summary>
        public static bool Crop(byte[] bgra, int w, int h, out int x, out int y, out int side)
        {
            x = y = 0; side = Math.Min(w, h);
            bool On(int px, int py) => bgra[(py * w + px) * 4 + 3] > 12;
            bool Bounds(int l, int t, int r, int b, out int x0, out int y0, out int x1, out int y1)
            {
                x0 = r; y0 = b; x1 = l - 1; y1 = t - 1;
                for (int j = t; j < b; j++)
                    for (int i = l; i < r; i++)
                        if (On(i, j)) { x0 = Math.Min(x0, i); x1 = Math.Max(x1, i); y0 = Math.Min(y0, j); y1 = Math.Max(y1, j); }
                return x1 >= x0;
            }
            if (!Bounds(0, 0, w, h, out int ax, out int ay, out int bx, out int by)) return false;

            // Parte acesa de um anel "inset" pixels para dentro da borda do desenho.
            double Ring(int inset)
            {
                int l = ax + inset, t = ay + inset, r = bx - inset, b = by - inset, on = 0, n = 0;
                if (r <= l || b <= t) return 1;
                for (int i = l; i <= r; i++) { n += 2; if (On(i, t)) on++; if (On(i, b)) on++; }
                for (int j = t; j <= b; j++) { n += 2; if (On(l, j)) on++; if (On(r, j)) on++; }
                return on / (double)n;
            }
            if (Ring(0) > 0.93)
                for (int inset = 1; inset <= w * 0.15; inset++)
                    if (Ring(inset) == 0)
                    {
                        if (Bounds(ax + inset, ay + inset, bx - inset + 1, by - inset + 1, out int ix, out int iy, out int jx, out int jy)
                            && Math.Max(jx - ix, jy - iy) < w * 0.6) { ax = ix; ay = iy; bx = jx; by = jy; }
                        break;
                    }

            int size = Math.Max(bx - ax, by - ay) + 1;
            if (size >= w * 0.6 || size < 8) return false;
            side = size;
            x = Math.Max(0, Math.Min((ax + bx + 1 - size) / 2, w - size));
            y = Math.Max(0, Math.Min((ay + by + 1 - size) / 2, h - size));
            return true;
        }
    }
}
