using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DeskGrupos;

int failed = 0;
void Test(string name, Action a)
{
    try { a(); Console.WriteLine("ok    " + name); }
    catch (Exception e) { failed++; Console.WriteLine("FALHA " + name + ": " + e.Message); }
}
void Eq<T>(T want, T got) { if (!EqualityComparer<T>.Default.Equals(want, got)) throw new Exception($"esperado {want}, veio {got}"); }
(Store s, string desk, Group g) New()
{
    var root = Directory.CreateTempSubdirectory("dg").FullName;
    var desk = Path.Combine(root, "Desktop");
    Directory.CreateDirectory(desk);
    var s = new Store(Path.Combine(root, "data"), desk);
    var g = new Group { Name = "Jogos" };
    s.Config.Groups.Add(g);
    return (s, desk, g);
}
string Touch(string dir, string name) { Directory.CreateDirectory(dir); var p = Path.Combine(dir, name); File.WriteAllText(p, name); return p; }

Test("salva e relê a configuração com acentos", () =>
{
    var (s, _, g) = New();
    g.Name = "Produção ✓"; g.Cols = 3; g.Monitor = @"\\?\DISPLAY#X";
    s.Save(); s.Save();
    var r = new Store(s.Dir, s.DesktopDir);
    Eq(null, r.Load());
    Eq("Produção ✓", r.Config.Groups[0].Name); Eq(3, r.Config.Groups[0].Cols); Eq(g.Monitor, r.Config.Groups[0].Monitor);
});
Test("arquivo corrompido é preservado", () =>
{
    var (s, _, _) = New();
    foreach (var bad in new[] { "{ isto não é json", "", "[]x", "null" })
    {
        File.WriteAllText(Path.Combine(s.Dir, "config.json"), bad);
        var r = new Store(s.Dir, s.DesktopDir);
        var copy = r.Load();
        if (bad != "null" && (copy == null || File.ReadAllText(copy) != bad)) throw new Exception("sem cópia para: " + bad);
        Eq(0, r.Config.Groups.Count);
    }
});
Test("campos ausentes ganham valores válidos", () =>
{
    var (s, _, _) = New();
    File.WriteAllText(Path.Combine(s.Dir, "config.json"), "{\"Groups\":[{\"Name\":\"A\",\"Cols\":0,\"Items\":[{\"Path\":null},{\"Path\":\"C:\\\\x\"}]}]}");
    Eq(null, s.Load());
    var g = s.Config.Groups[0];
    Eq(1, g.Cols); Eq("M", g.IconSize); Eq(1, g.Items.Count); Eq("", g.Items[0].Name);
});
Test("atalho da área de trabalho entra no grupo e volta ao remover", () =>
{
    var (s, desk, g) = New();
    var p = Touch(desk, "Jogo.lnk");
    var it = s.Add(g, p, "Jogo");
    Eq(false, File.Exists(p)); Eq(true, File.Exists(it.Path)); Eq(true, it.FromDesktop);
    s.Remove(g, it);
    Eq("Jogo.lnk", File.ReadAllText(p)); Eq(false, File.Exists(it.Path)); Eq(0, g.Items.Count);
});
Test("devolver não sobrescreve um atalho de mesmo nome", () =>
{
    var (s, desk, g) = New();
    var it = s.Add(g, Touch(desk, "Jogo.lnk"), "Jogo");
    File.WriteAllText(Path.Combine(desk, "Jogo.lnk"), "outro");
    s.Remove(g, it);
    Eq("outro", File.ReadAllText(Path.Combine(desk, "Jogo.lnk")));
    Eq("Jogo.lnk", File.ReadAllText(Path.Combine(desk, "Jogo (2).lnk")));
});
Test("com a opção desligada, o atalho original fica", () =>
{
    var (s, desk, g) = New();
    s.Config.MoveFromDesktop = false;
    var p = Touch(desk, "Jogo.lnk");
    var it = s.Add(g, p, "Jogo");
    Eq(true, File.Exists(p)); Eq(false, it.FromDesktop);
    s.Remove(g, it);
    Eq(true, File.Exists(p));
});
Test("arquivos comuns nunca são movidos nem apagados", () =>
{
    var (s, desk, g) = New();
    var p = Touch(desk, "relatorio.docx");
    var it = s.Add(g, p, "relatorio");
    Eq(p, it.Path); Eq(false, it.Managed);
    Eq(null, s.Add(g, p, "relatorio"));
    s.RemoveGroup(g);
    Eq(true, File.Exists(p));
});
Test("atalho de fora da área de trabalho é copiado", () =>
{
    var (s, _, g) = New();
    var p = Touch(Path.Combine(s.Dir, "..", "Outros"), "App.lnk");
    s.Add(g, p, "App");
    s.RemoveGroup(g);
    Eq(true, File.Exists(p)); Eq(0, Directory.GetFiles(s.LinksDir).Length); Eq(0, s.Config.Groups.Count);
});
Test("site vira .url com nome seguro", () =>
{
    var (s, _, g) = New();
    var it = s.AddSite(g, "https://exemplo.com/a?b=1", "a/b:c");
    Eq("a_b_c.url", Path.GetFileName(it.Path)); Eq(true, File.ReadAllText(it.Path).Contains("URL=https://exemplo.com/a?b=1"));
});
Test("reordena e move entre grupos", () =>
{
    var (s, _, g) = New();
    var o = new Group(); s.Config.Groups.Add(o);
    foreach (var n in "abc") s.Add(g, "C:\\" + n, n.ToString());
    s.MoveItem(g, g.Items[2], g, g.Items[0]);
    Eq("cab", string.Concat(g.Items.Select(i => i.Name)));
    s.MoveItem(g, g.Items[1], o, null);
    Eq("cb", string.Concat(g.Items.Select(i => i.Name))); Eq("a", o.Items[0].Name);
});
Test("grupo cabe numa tela menor", () =>
{
    var c = new Cells(20, 8, 4, 3).Fit(10, 5);
    Eq((6, 2, 4, 3), (c.Col, c.Row, c.Cols, c.Rows));
    c = new Cells(0, 0, 9, 9).Fit(4, 3);
    Eq((0, 0, 4, 3), (c.Col, c.Row, c.Cols, c.Rows));
});
Test("procura espaço livre coluna a coluna", () =>
{
    var busy = new List<Cells> { new Cells(0, 0, 1, 3), new Cells(1, 0, 1, 1) };
    var f = Cells.FindFree(5, 4, 2, 2, busy).Value;
    Eq((1, 1), (f.Col, f.Row));
    Eq(true, Cells.FindFree(2, 2, 3, 1, busy) == null);
});
Test("início da grade a partir dos ícones", () =>
{
    Eq(5, Cells.GridOffset(new[] { 5, 81, 157, 6 }, 76));
    Eq(0, Cells.GridOffset(new[] { 3, 40, 100, 199, 260 }, 76)); // desalinhados
    Eq(0, Cells.GridOffset(new[] { 75, 151 }, 76));
    Eq(0, Cells.GridOffset(new int[0], 76));
});
Test("divisão dos ícones no painel", () =>
{
    var one = Slots.Compute(56, 64, "M", 7, true);
    Eq((true, 7), (one.Mini, one.Overflow));
    var g = Slots.Compute(132, 164, "M", 6, false);
    Eq((2, 3, 6, 0), (g.Cols, g.Rows, g.Direct, g.Overflow));
    g = Slots.Compute(132, 164, "M", 9, false);
    Eq((5, 4), (g.Direct, g.Overflow));
    for (int w = 40; w < 900; w += 13) for (int h = 40; h < 700; h += 17) for (int n = 0; n < 60; n += 7)
        foreach (var size in "PMG")
        {
            var x = Slots.Compute(w, h, size.ToString(), n, false);
            if (x.Direct + x.Overflow != n || (!x.Mini && x.Direct + (x.Overflow > 0 ? 1 : 0) > x.Cols * x.Rows) || x.Icon <= 0) throw new Exception($"{w}x{h} {size} {n}");
        }
});
Test("mover para a área de trabalho: atalho guardado, programa e item que já está lá", () =>
{
    var (s, desk, g) = New();
    string linked = null;
    Action<string, string> link = (t, l) => { linked = t; File.WriteAllText(l, "lnk"); };
    var copy = s.Add(g, Touch(Path.Combine(s.Dir, "x"), "App.lnk"), "App");
    Eq(Path.Combine(desk, "App.lnk"), s.ToDesktop(g, copy, link)); Eq(false, File.Exists(copy.Path)); Eq(null, linked);
    var app = s.Add(g, "shell:AppsFolder\\Nintendo!App", "Nintendo: Music");
    Eq(Path.Combine(desk, "Nintendo_ Music.lnk"), s.ToDesktop(g, app, link)); Eq("shell:AppsFolder\\Nintendo!App", linked);
    linked = null;
    var doc = s.Add(g, Touch(desk, "notas.txt"), "notas");
    Eq(Path.Combine(desk, "notas.txt"), s.ToDesktop(g, doc, link)); Eq(null, linked); Eq(0, g.Items.Count);
});
Test("falha ao criar o atalho mantém o item no grupo", () =>
{
    var (s, _, g) = New();
    var app = s.Add(g, "C:\\x.exe", "x");
    try { s.ToDesktop(g, app, (t, l) => throw new IOException("negado")); throw new Exception("não falhou"); } catch (IOException) { }
    Eq(1, g.Items.Count);
});
Test("não duplica atalho que continua na área de trabalho pública", () =>
{
    var (s0, desk, _) = New();
    var pub = Path.Combine(s0.Dir, "Publico");
    var s = new Store(s0.Dir, desk, pub); var g = new Group(); s.Config.Groups.Add(g);
    var p = Touch(pub, "Steam.lnk");
    var it = s.Add(g, p, "Steam");
    Eq(p, s.ToDesktop(g, it, null)); Eq(0, Directory.GetFiles(desk).Length); Eq(true, File.Exists(p));
});
Test("célula livre mais próxima", () =>
{
    var busy = new List<Cells> { new Cells(0, 0, 3, 1) };
    var c = Cells.Nearest(5, 4, new Cells(1, 0, 1, 1), busy).Value; Eq((1, 1), (c.Col, c.Row));
    c = Cells.Nearest(5, 4, new Cells(4, 3, 1, 1), busy).Value; Eq((4, 3), (c.Col, c.Row));
    Eq(true, Cells.Nearest(3, 1, new Cells(0, 0, 1, 1), busy) == null);
});
Test("recorte de ícone pequeno, com e sem moldura", () =>
{
    byte[] Draw(params (int x, int y, int w, int h, byte a)[] rs)
    {
        var b = new byte[128 * 128 * 4];
        foreach (var r in rs) for (int y = r.y; y < r.y + r.h; y++) for (int x = r.x; x < r.x + r.w; x++) b[(y * 128 + x) * 4 + 3] = r.a;
        return b;
    }
    (bool, int, int, int) Crop(byte[] b) { var ok = IconBits.Crop(b, 128, 128, out int x, out int y, out int s); return (ok, x, y, s); }
    foreach (int t in new[] { 1, 2, 5 }) foreach (int m in new[] { 0, 3 }) // espessura e margem da moldura
        Eq((true, 40, 40, 48), Crop(Draw((m, m, 128 - 2 * m, 128 - 2 * m, 255), (m + t, m + t, 128 - 2 * (m + t), 128 - 2 * (m + t), 0), (40, 40, 48, 48, 255))));
    Eq((true, 48, 48, 32), Crop(Draw((48, 48, 32, 32, 255))));                      // sem moldura
    Eq((true, 40, 40, 48), Crop(Draw((40, 50, 48, 28, 255))));                      // retangular vira quadrado
    Eq(false, Crop(Draw((0, 0, 128, 128, 255))).Item1);                             // ícone cheio
    Eq(false, Crop(Draw((0, 0, 128, 128, 255), (6, 6, 116, 116, 0))).Item1);        // só um contorno: é o próprio ícone
    Eq(false, Crop(Draw((0, 0, 128, 128, 255), (4, 4, 120, 120, 0), (16, 16, 96, 96, 255))).Item1); // contorno faz parte do desenho
    Eq(false, Crop(Draw()).Item1);
});
Test("grupo recolhido ocupa uma célula e guarda o tamanho aberto", () =>
{
    var (s, _, g) = New();
    g.Col = 2; g.Row = 1; g.Cols = 4; g.Rows = 3; g.Collapsed = true; s.Save();
    var r = new Store(s.Dir, s.DesktopDir); r.Load(); var o = r.Config.Groups[0];
    Eq((2, 1, 1, 1), (o.Footprint.Col, o.Footprint.Row, o.Footprint.Cols, o.Footprint.Rows)); Eq(4, o.Cols);
    o.Collapsed = false; Eq(4, o.Footprint.Cols);
});
Test("nomes inteiros sempre cabem na área do grupo", () =>
{
    // 7 px por letra na letra 12; altura de linha 1,33
    double Height(int len, double width, double font) => Math.Ceiling(len * 7 * font / 12 / width) * Math.Ceiling(font * 1.33);
    var rnd = new Random(1);
    for (int w = 55; w < 700; w += 37) for (int h = 55; h < 900; h += 29) foreach (var size in "PMG") for (int n = 1; n < 40; n += 6)
    {
        var len = Enumerable.Range(0, n).Select(_ => rnd.Next(3, 45)).ToArray();
        var l = NamedLayout.Compute(w, h, size.ToString(), n, (i, cw, f) => Height(len[i], cw, f));
        string at = $"{w}x{h} {size} n={n}";
        if (l.RowHeights.Sum() > h + 0.01) throw new Exception("passou da área: " + at);
        if (l.Direct + l.Overflow != n || l.Icon <= 0) throw new Exception("contagem: " + at);
        if (l.Direct + (l.Overflow > 0 ? 1 : 0) > l.Cols * l.RowHeights.Count) throw new Exception("sem lugar: " + at);
        for (int i = 0; i < l.Direct; i++)
            if (l.Icon + NamedLayout.Gap + Height(len[i], l.ColWidth - 2, l.Font) > l.RowHeights[i / l.Cols]) throw new Exception("nome cortado: " + at);
    }
});
Console.WriteLine(failed == 0 ? "TODOS PASSARAM" : failed + " FALHARAM");
return failed;
