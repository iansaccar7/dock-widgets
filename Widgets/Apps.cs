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
    public override bool Cartao => false;                                       // ícones soltos no dock, como na barra
    const float CEL = 40, ICO = 30, MAX = 46;                                   // como no Mac: perto do mouse o ícone cresce até 46

    record Grupo(string Exe, string Nome, string Abrir, List<(nint h, string t)> Js);
    List<(string nome, string alvo, string lnk)> fixados;
    List<Grupo> grupos = new();
    readonly Dictionary<string, Bitmap> icones = new(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<nint> arredondadas = new();
    float[] escala = [];                                                         // tamanho atual de cada ícone (anima suave)

    public override float Largura => CEL * (1 + Math.Max(grupos.Count, 3));

    public override void Tick()
    {
        fixados ??= Fixados();
        var abertas = Janelas().GroupBy(j => j.exe, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.Select(j => (j.h, j.t)).ToList(), StringComparer.OrdinalIgnoreCase);
        var l = new List<Grupo>();
        foreach (var f in fixados) { abertas.Remove(f.alvo, out var js); l.Add(new(f.alvo, f.nome, f.lnk, js ?? new())); }
        foreach (var (exe, js) in abertas) l.Add(new(exe, js[0].t, exe, js));
        grupos = l;
        // cantos arredondados nas janelas dos outros apps (o Windows não arredonda janelas maximizadas)
        if (arredondadas.Count > 400) arredondadas.Clear();
        foreach (var g in l) foreach (var (h, _) in g.Js) if (!W.IsZoomed(h) && arredondadas.Add(h)) { int v = 2; W.DwmSetWindowAttribute(h, 33, ref v, 4); }
    }

    public override void Desenhar(Ctx c, RectangleF r)
    {
        var fg = W.GetForegroundWindow(); int n = grupos.Count + 1;              // 0 = Iniciar
        if (escala.Length != n) escala = Enumerable.Repeat(1f, n).ToArray();
        bool perto = c.Mouse.X >= r.X && c.Mouse.X <= r.Right && c.Mouse.Y >= r.Y - 12 && c.Mouse.Y <= r.Bottom + 12;
        bool anima = false;
        for (int i = 0; i < n; i++)                                              // aumento estilo Mac, com transição suave
        {
            float d = Math.Abs(c.Mouse.X - (r.X + CEL * i + CEL / 2)), t = perto ? Math.Max(0, 1 - d / (CEL * 2.4f)) : 0;
            float alvo = 1 + (MAX / ICO - 1) * t * t * (3 - 2 * t);
            escala[i] += (alvo - escala[i]) * 0.45f;
            if (Math.Abs(alvo - escala[i]) > 0.01f) anima = true; else escala[i] = alvo;
        }
        if (anima) c.Pedir();
        for (int i = 0; i < n; i++)                                              // clique e dica pelas células fixas
        {
            var cel = new RectangleF(r.X + CEL * i, r.Y, CEL, r.Height);
            if (c.Sobre(cel)) c.Dica = i == 0 ? "Iniciar" : grupos[i - 1].Js.Count > 0 ? string.Join("\n", grupos[i - 1].Js.Select(j => j.t)) : grupos[i - 1].Nome;
            if (c.Clicou(cel)) { if (i == 0) W.Tecla(0x5B); else Clicar(grupos[i - 1]); }
        }
        foreach (int i in Enumerable.Range(0, n).OrderBy(i => escala[i]))      // os maiores por cima
        {
            float sz = ICO * escala[i], cx = r.X + CEL * i + CEL / 2;
            var s = new RectangleF(cx - sz / 2, r.Bottom - 8 - sz, sz, sz);     // cresce para cima, apoiado embaixo
            if (i == 0) Iniciar(c, s); else c.G.DrawImage(Icone(grupos[i - 1].Exe, c.Escala), s);
            if (i > 0 && grupos[i - 1].Js.Count > 0)                             // ponto azul: aberto (mais largo: em foco)
            { float w = grupos[i - 1].Js.Exists(j => j.h == fg) ? 9 : 3.4f; c.Ret(new RectangleF(cx - w / 2, r.Bottom - 4.5f, w, 3.2f), Ctx.Azul, 1.6f); }
        }
    }

    static void Iniciar(Ctx c, RectangleF s)                                     // quadrado escuro com o logo de 4 quadrados
    {
        c.IconeApp(s, Color.FromArgb(30, 30, 33));
        c.Borda(RectangleF.Inflate(s, -0.4f, -0.4f), Color.FromArgb(50, 255, 255, 255), s.Width * 0.26f, 0.8f);
        float l = s.Width * 0.215f, e = s.Width * 0.042f, x0 = s.X + (s.Width - 2 * l - e) / 2, y0 = s.Y + (s.Height - 2 * l - e) / 2;
        foreach (var (dx, dy) in new[] { (0f, 0f), (l + e, 0f), (0f, l + e), (l + e, l + e) }) c.Ret(new RectangleF(x0 + dx, y0 + dy, l, l), Color.FromArgb(225, 232, 232, 236), l * 0.2f);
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
            try { using var ic = Icon.ExtractIcon(p, 0, (int)(MAX * escala)) ?? Icon.ExtractAssociatedIcon(p); b = ic.ToBitmap(); }   // no tamanho máximo: nítido quando aumenta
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

// Tile com "^"; o clique abre um card com os ícones da bandeja numa grade (clique direito como na barra do Windows).
class BandejaW : Widget
{
    public override string Id => "bandeja";
    public override string Nome => "Bandeja";
    public override string Categoria => Cat.Sistema;
    public override string Descricao => "Os ícones da bandeja num card; o clique direito funciona como na barra.";
    public override string Dica => "Mostrar os ícones da bandeja";
    public override float Largura => 44;
    const float CEL = 34; const int COLS = 5;
    static List<Bandeja.Ic> Vis => Bandeja.Icones.Where(b => !b.oculto && b.img != null).ToList();
    public override SizeF Painel { get { int n = Vis.Count; return n == 0 ? new(190, 34) : new(Math.Min(n, COLS) * CEL, (n + COLS - 1) / COLS * CEL); } }

    public override void Desenhar(Ctx c, RectangleF r) => c.Icone("", r, 13, c.T.Texto2);
    public override void DesenharPainel(Ctx c, RectangleF r)
    {
        var l = Vis;
        if (l.Count == 0) { c.Texto("Nenhum ícone na bandeja", r, 12, c.T.Texto2); return; }
        for (int i = 0; i < l.Count; i++)
        {
            var b = l[i]; var q = new RectangleF(r.X + i % COLS * CEL, r.Y + i / COLS * CEL, CEL, CEL);
            if (c.Botao(q, b.tip, 8)) Bandeja.Enviar(b, c.Duplo ? [0x203, 0x202] : [0x201, 0x202, 0x400]);
            if (c.Clicou(q, MouseButtons.Right)) Bandeja.Enviar(b, 0x204, 0x205, 0x7B);
            c.G.DrawImage(b.img, q.X + (CEL - 16) / 2, q.Y + (CEL - 16) / 2, 16, 16);
        }
    }
}
