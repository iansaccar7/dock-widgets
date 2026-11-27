using System.Reflection;
using System.Text;

// Iniciar + apps fixados + janelas abertas (o papel da barra de tarefas).
class Apps : Widget
{
    public override string Id => "apps";
    public override string Nome => "Apps";
    public override string Categoria => Cat.Apps;
    public override string Descricao => "Iniciar, seus apps fixados e todas as janelas abertas.";
    public override bool RealceProprio => true;
    const float CEL = 42;

    record Grupo(string Exe, string Nome, string Abrir, List<(nint h, string t)> Js);
    List<(string nome, string alvo, string lnk)> fixados;
    List<Grupo> grupos = new(); int separador;
    readonly Dictionary<string, Bitmap> icones = new(StringComparer.OrdinalIgnoreCase);

    public override float Largura => CEL * (1 + Math.Max(grupos.Count, 3)) + (separador > 0 && separador < grupos.Count ? 9 : 0);

    public override void Tick()
    {
        fixados ??= Fixados();
        var abertas = Janelas().GroupBy(j => j.exe, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.Select(j => (j.h, j.t)).ToList(), StringComparer.OrdinalIgnoreCase);
        var l = new List<Grupo>();
        foreach (var f in fixados) { abertas.Remove(f.alvo, out var js); l.Add(new(f.alvo, f.nome, f.lnk, js ?? new())); }
        separador = l.Count;
        foreach (var (exe, js) in abertas) l.Add(new(exe, js[0].t, exe, js));
        grupos = l;
    }

    public override void Desenhar(Ctx c, RectangleF r)
    {
        var fg = W.GetForegroundWindow();
        var q = new RectangleF(r.X, r.Y, CEL, r.Height);
        if (c.Botao(q, "Iniciar", 10)) W.Tecla(0x5B);
        float s = 8.5f, e = 1.5f, x0 = q.X + (CEL - 2 * s - e) / 2, y0 = q.Y + (q.Height - 2 * s - e) / 2;
        foreach (var (dx, dy) in new[] { (0f, 0f), (s + e, 0f), (0f, s + e), (s + e, s + e) }) c.Ret(new RectangleF(x0 + dx, y0 + dy, s, s), c.T.Destaque, 2);
        float x = q.Right;
        for (int i = 0; i < grupos.Count; i++)
        {
            if (i == separador && i > 0) { c.Ret(new RectangleF(x + 4, r.Y + 10, 1, r.Height - 20), c.T.Borda); x += 9; }
            var g = grupos[i]; var cel = new RectangleF(x, r.Y, CEL, r.Height); x += CEL;
            bool ativo = g.Js.Exists(j => j.h == fg);
            if (c.Botao(cel, g.Js.Count > 0 ? string.Join("\n", g.Js.Select(j => j.t)) : g.Nome, 10)) Clicar(g);
            float sz = 28; c.G.DrawImage(Icone(g.Exe, c.Escala), cel.X + (CEL - sz) / 2, cel.Y + (cel.Height - sz) / 2 - 2, sz, sz);
            if (g.Js.Count > 0) { float w = ativo ? 14 : 5; c.Ret(new RectangleF(cel.X + (CEL - w) / 2, cel.Bottom - 4, w, 3), ativo ? c.T.Destaque : c.T.Texto2, 1.5f); }
        }
    }

    static void Clicar(Grupo g)
    {
        if (g.Js.Count == 0 || Control.ModifierKeys == Keys.Shift) { W.Abrir(g.Abrir); return; }   // Shift+clique abre outra janela
        var fg = W.GetForegroundWindow(); int i = g.Js.FindIndex(j => j.h == fg);
        if (i >= 0 && g.Js.Count == 1) { W.ShowWindow(fg, 6); return; }                       // já está na frente: minimiza
        var h = g.Js[(i + 1) % g.Js.Count].h;                                                   // senão alterna entre as janelas
        if (W.IsIconic(h)) W.ShowWindow(h, 9);
        W.SetForegroundWindow(h);
    }

    Bitmap Icone(string p, float escala)
    {
        if (!icones.TryGetValue(p, out var b))
        {
            try { using var ic = Icon.ExtractIcon(p, 0, (int)(28 * escala)) ?? Icon.ExtractAssociatedIcon(p); b = ic.ToBitmap(); }
            catch { b = SystemIcons.Application.ToBitmap(); }
            icones[p] = b;
        }
        return b;
    }

    static List<(string, string, string)> Fixados()
    {
        var dir = Environment.ExpandEnvironmentVariables(@"%AppData%\Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar");
        if (!Directory.Exists(dir)) return new();
        var t = Type.GetTypeFromProgID("WScript.Shell"); var sh = Activator.CreateInstance(t);
        return Directory.GetFiles(dir, "*.lnk").Select(f =>
        {
            var lnk = t.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, sh, [f]);
            var alvo = lnk.GetType().InvokeMember("TargetPath", BindingFlags.GetProperty, null, lnk, null) as string;
            return (Path.GetFileNameWithoutExtension(f), File.Exists(alvo) ? alvo : f, f);
        }).ToList();
    }

    static List<(nint h, string t, string exe)> Janelas()
    {
        var l = new List<(nint, string, string)>(); var shell = W.GetShellWindow();
        W.EnumWindows((h, _) =>
        {
            int ex = W.GetWindowLong(h, -20);
            bool app = (ex & 0x40000) != 0 || W.GetWindow(h, 4) == 0 && (ex & 0x08000080) == 0;
            if (app && h != shell && W.IsWindowVisible(h) && W.DwmGetWindowAttribute(h, 14, out int oculta, 4) == 0 && oculta == 0)
            {
                var sb = new StringBuilder(256);
                if (W.GetWindowText(h, sb, 256) > 0) { W.GetWindowThreadProcessId(h, out uint pid); l.Add((h, sb.ToString(), W.Caminho(pid))); }
            }
            return true;
        }, 0);
        return l;
    }
}

// Ícones da bandeja numa grade de duas linhas; clique direito funciona como na barra do Windows.
class BandejaW : Widget
{
    public override string Id => "bandeja";
    public override string Nome => "Bandeja";
    public override string Categoria => Cat.Sistema;
    public override string Descricao => "Os ícones da bandeja numa grade; o clique direito funciona como na barra.";
    public override bool RealceProprio => true;
    static List<Bandeja.Ic> Vis => Bandeja.Icones.Where(b => !b.oculto && b.img != null).ToList();
    public override float Largura => Math.Max(2, (Vis.Count + 1) / 2) * 22 + 6;

    public override void Desenhar(Ctx c, RectangleF r)
    {
        var l = Vis;
        if (l.Count == 0) { c.Icone("", r, 14, c.T.Texto2); return; }
        for (int i = 0; i < l.Count; i++)
        {
            var b = l[i]; var q = new RectangleF(r.X + 3 + i / 2 * 22, r.Y + 1 + i % 2 * 21, 22, 21);
            if (c.Botao(q, b.tip, 6)) Bandeja.Enviar(b, c.Duplo ? [0x203, 0x202] : [0x201, 0x202, 0x400]);
            if (c.Clicou(q, MouseButtons.Right)) Bandeja.Enviar(b, 0x204, 0x205, 0x7B);
            c.G.DrawImage(b.img, q.X + 3, q.Y + 2.5f, 16, 16);
        }
    }
}
