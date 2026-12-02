using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;

// Iniciar + apps fixados + janelas abertas: o papel da barra de tarefas.
class Apps : Widget
{
    public override string Id => "apps";
    public override string Nome => "Apps";
    public override string Categoria => Cat.Apps;
    public override string Descricao => "Iniciar, seus apps fixados e todas as janelas abertas.";
    public override bool RealceProprio => true;
    public override bool Cartao => false;                                       // ícones soltos no dock, como na barra
    float CEL = 40, ICO = 30, MAX = 46, VEL = 0.45f; bool iniciar = true; string indicador = "ponto";   // Configurações > Dock
    int ini => iniciar ? 0 : 1;                                                  // 1 = botão Iniciar escondido

    // Chave = exe que junta as janelas; Abrir = o que o clique abre (atalho, exe, pasta ou arquivo)
    record Grupo(string Chave, string Nome, string Abrir, bool Fixo, List<(nint h, string t)> Js);
    List<string> fixados;                                                       // caminhos fixados no dock (no config)
    List<Grupo> grupos = new();
    readonly Dictionary<string, string> alvos = new(StringComparer.OrdinalIgnoreCase);   // atalho → exe
    readonly Dictionary<string, Bitmap> icones = new(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<nint> arredondadas = new();
    Dictionary<string, string> meus;                                             // ícones que você escolheu: app → arquivo de imagem
    float[] escala = [];                                                         // tamanho atual de cada ícone (anima suave)
    RectangleF area; int sobre = -1; long desde; string arrastado;
    static readonly Regex Contador = new(@"\((\d{1,4})\)");                     // "(3) WhatsApp", "Telegram (5)"

    public override float Largura => CEL * (1 - ini + Math.Max(grupos.Count, 3));

    public override void Tick()
    {
        fixados ??= Ler<List<string>>("fixados", null) ?? FixadosDoWindows();
        ICO = Cfg.Ler("dock.iconeTam", 30f); CEL = ICO + 10; MAX = ICO * Cfg.Ler("dock.aumentoFator", 1.53f); VEL = Cfg.Ler("dock.aumentoVel", 0.45f);
        iniciar = Cfg.Ler("dock.iniciar", true); indicador = Cfg.Ler("dock.indicador", "ponto");
        var abertas = Janelas().GroupBy(j => j.exe, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.Select(j => (j.h, j.t)).ToList(), StringComparer.OrdinalIgnoreCase);
        var l = new List<Grupo>();
        foreach (var f in fixados) { var k = Alvo(f); abertas.Remove(k, out var js); l.Add(new(k, Path.GetFileNameWithoutExtension(f.TrimEnd('\\')), f, true, js ?? new())); }
        foreach (var (exe, js) in abertas) l.Add(new(exe, js[0].t, exe, false, js));
        grupos = l;
        Doca.Atencao.Remove(W.GetForegroundWindow());
        // cantos arredondados nas janelas dos outros apps (o Windows não arredonda janelas maximizadas)
        if (arredondadas.Count > 400) arredondadas.Clear();
        foreach (var g in l) foreach (var (h, _) in g.Js) if (!W.IsZoomed(h) && arredondadas.Add(h)) { int v = 2; W.DwmSetWindowAttribute(h, 33, ref v, 4); }
    }

    void Salvar() { Por("fixados", fixados); Tick(); }

    public override void Desenhar(Ctx c, RectangleF r)
    {
        area = r; var fg = W.GetForegroundWindow(); int n = grupos.Count + 1;   // 0 = Iniciar
        if (escala.Length != n) escala = Enumerable.Repeat(1f, n).ToArray();
        bool perto = c.Mouse.X >= r.X && c.Mouse.X <= r.Right && c.Mouse.Y >= r.Y - 12 && c.Mouse.Y <= r.Bottom + 12;
        bool anima = false;
        for (int i = ini; i < n; i++)                                            // aumento estilo Mac, com transição suave
        {
            float d = Math.Abs(c.Mouse.X - (r.X + CEL * (i - ini) + CEL / 2)), t = perto ? Math.Max(0, 1 - d / (CEL * 2.4f)) : 0;
            float alvo = 1 + (MAX / ICO - 1) * t * t * (3 - 2 * t);
            escala[i] += (alvo - escala[i]) * VEL;
            if (Math.Abs(alvo - escala[i]) > 0.01f) anima = true; else escala[i] = alvo;
        }
        int h = -1;
        for (int i = ini; i < n; i++)                                            // cliques pelas células fixas
        {
            var cel = new RectangleF(r.X + CEL * (i - ini), r.Y, CEL, r.Height);
            if (i == 0)
            {
                if (c.Sobre(cel)) c.Dica = "Iniciar";
                if (c.Clicou(cel)) W.Tecla(0x5B);
                if (c.Clicou(cel, MouseButtons.Right)) W.Tecla(0x5B, 0x58);     // menu rápido do Windows (Win+X)
                continue;
            }
            var g = grupos[i - 1];
            if (c.Sobre(cel)) { if (g.Js.Count == 0) c.Dica = g.Nome; else h = i; }
            if (c.Clicou(cel)) Clicar(g);
            if (c.Clicou(cel, MouseButtons.Middle)) W.Abrir(g.Abrir);            // clique do meio: outra janela
            if (c.Clicou(cel, MouseButtons.Right)) { PreviaJanelas.Fechar0(); Menu(g); }
        }
        if (h != sobre) { sobre = h; desde = Environment.TickCount64; }          // parou o mouse num app aberto: prévia das janelas
        if (sobre > 0 && c.J != null && arrastado == null && PreviaJanelas.Chave != grupos[sobre - 1].Chave)
        {
            if (Environment.TickCount64 - desde < 450) anima = true;
            else
            {
                var cel = new RectangleF(r.X + CEL * (sobre - ini), r.Y, CEL, r.Height); float e = c.Escala;
                PreviaJanelas.Mostrar(grupos[sobre - 1].Chave, grupos[sobre - 1].Js, new Rectangle(c.J.Left + (int)(cel.X * e), c.J.Top + (int)(cel.Y * e), (int)(cel.Width * e), (int)(cel.Height * e)));
            }
        }
        if (anima) c.Pedir();
        foreach (int i in Enumerable.Range(ini, n - ini).OrderBy(i => escala[i]))      // os maiores por cima
        {
            float sz = ICO * escala[i], cx = r.X + CEL * (i - ini) + CEL / 2;
            var s = new RectangleF(cx - sz / 2, r.Bottom - 8 - sz, sz, sz);     // cresce para cima, apoiado embaixo
            if (i == 0) { Iniciar(c, s); continue; }
            var g = grupos[i - 1];
            if (g.Js.Exists(j => Doca.Atencao.Contains(j.h))) c.Ret(RectangleF.Inflate(s, 3, 3), Color.FromArgb(150, 255, 159, 10), sz * 0.3f);   // pede atenção
            c.G.DrawImage(Icone(g, c.Escala), s);
            if (g.Js.Count > 0)                                                  // ponto azul: aberto (mais largo: em foco)
            {
                bool foco = g.Js.Exists(j => j.h == fg); float w = indicador == "linha" ? sz * (foco ? 0.7f : 0.4f) : indicador == "pontoGrande" ? (foco ? 11 : 5) : (foco ? 9 : 3.4f), a = indicador == "pontoGrande" ? 5 : 3.2f;
                c.Ret(new RectangleF(cx - w / 2, r.Bottom - 2.5f - a, w, a), c.T.Destaque.GetBrightness() > 0.85f ? Ctx.Azul : c.T.Destaque, a / 2);   // indicador: ponto, ponto grande ou linha
            }
            int nl = g.Js.Max(j => Contador.Match(j.t) is { Success: true } m ? int.Parse(m.Groups[1].Value) : 0);   // não lidas, pelo título
            if (nl > 0)
            {
                var txt = nl > 99 ? "99+" : nl.ToString(); float bw = Math.Max(15, c.Medir(txt, 9.5f, P.Negrito).Width + 8);
                var b = new RectangleF(s.Right - bw + 4, s.Y - 4, bw, 15); c.Ret(b, Ctx.Vermelho, 7.5f); c.Texto(txt, b, 9.5f, Color.White, P.Negrito);
            }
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
        PreviaJanelas.Fechar0();
        if (g.Js.Count == 0 || Control.ModifierKeys == Keys.Shift) { W.Abrir(g.Abrir); return; }   // Shift+clique abre outra janela
        var fg = W.GetForegroundWindow(); int i = g.Js.FindIndex(j => j.h == fg);
        if (i >= 0 && g.Js.Count == 1) { W.ShowWindow(fg, 6); return; }                       // já está na frente: minimiza
        var h = g.Js[(i + 1) % g.Js.Count].h;                                                   // senão alterna entre as janelas
        if (W.IsIconic(h)) W.ShowWindow(h, 9);
        W.SetForegroundWindow(h);
    }

    void Menu(Grupo g)                                                           // clique direito, como na barra do Windows
    {
        var l = new List<(string, string, Action)> { ("Nova janela", "", () => W.Abrir(g.Abrir)) };
        l.Add(g.Fixo ? ("Desafixar do dock", "", () => { fixados.Remove(g.Abrir); Salvar(); }) : ("Fixar no dock", "", () => { fixados.Add(g.Chave); Salvar(); }));
        if (File.Exists(g.Chave) || Directory.Exists(g.Abrir)) l.Add(("Abrir local do arquivo", "", () => W.Abrir("explorer.exe", $"/select,\"{(File.Exists(g.Chave) ? g.Chave : g.Abrir)}\"")));
        if (g.Js.Count > 0)
        {
            l.Add((g.Js.Count > 1 ? "Fechar todas as janelas" : "Fechar janela", "", () => g.Js.ForEach(j => W.PostMessage(j.h, 0x10, 0, 0))));
            l.Add(("Finalizar tarefa", "", () => Finalizar(g)));
        }
        l.Add(meus.ContainsKey(g.Abrir) ? ("Ícone original", "", () => TrocarIcone(g, null)) : ("Trocar ícone…", "", () => TrocarIcone(g, "")));
        MenuDock.Mostrar(Cursor.Position, l.ToArray());
    }

    static void Finalizar(Grupo g)                                               // para app travado: encerra o processo
    {
        foreach (var pid in g.Js.Select(j => { W.GetWindowThreadProcessId(j.h, out uint p); return p; }).Distinct())
        { var h = W.OpenProcess(0x1, false, pid); if (h != 0) { W.TerminateProcess(h, 1); W.CloseHandle(h); } }
    }

    // ---- arrastar: reordenar fixados; soltar longe do dock tira; arquivos/apps do Explorador fixam ----
    int Indice(PointF p) => p.X < area.X || p.X >= area.Right ? -1 : (int)((p.X - area.X) / CEL) + ini;
    public override bool ArrastarItem(PointF p)
    {
        int i = Indice(p); if (i < 1 || i > grupos.Count) return false;          // Iniciar ou vazio: o dock move o widget inteiro
        arrastado = grupos[i - 1].Fixo ? grupos[i - 1].Abrir : null; PreviaJanelas.Fechar0(); return true;
    }
    public override void Arrastando(PointF p)
    {
        int i = Indice(p) - 1, de = arrastado == null ? -1 : fixados.IndexOf(arrastado);
        if (de < 0 || i < 0 || i >= fixados.Count || i == de) return;
        fixados.RemoveAt(de); fixados.Insert(i, arrastado); Salvar();
    }
    public override void SoltouItem(PointF p, bool fora) { if (fora && arrastado != null) { fixados.Remove(arrastado); Salvar(); } arrastado = null; }
    public override bool Soltar(string[] arquivos, PointF p)
    {
        fixados ??= new(); int pos = Math.Clamp(Indice(p) - 1, 0, fixados.Count);
        foreach (var a in arquivos) if (!fixados.Contains(a, StringComparer.OrdinalIgnoreCase)) fixados.Insert(pos++, a);
        Salvar(); return true;
    }

    string Alvo(string f)                                                        // atalho → exe de destino (para juntar as janelas)
    {
        if (!f.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)) return f;
        if (!alvos.TryGetValue(f, out var a))
        {
            try
            {
                var t = Type.GetTypeFromProgID("WScript.Shell"); var sh = Activator.CreateInstance(t);
                var lnk = t.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, sh, [f]);
                a = lnk.GetType().InvokeMember("TargetPath", BindingFlags.GetProperty, null, lnk, null) as string;
            }
            catch { }
            alvos[f] = a = File.Exists(a) ? a : f;
        }
        return a;
    }

    void TrocarIcone(Grupo g, string arq)                                        // "" = escolher arquivo; null = voltar ao original
    {
        if (arq == "")
        {
            using var d = new OpenFileDialog { Title = "Ícone para " + g.Nome, Filter = "Imagens e ícones|*.png;*.jpg;*.jpeg;*.ico;*.exe" };
            if (d.ShowDialog() != DialogResult.OK) return;
            arq = d.FileName;
        }
        if (arq == null) meus.Remove(g.Abrir); else meus[g.Abrir] = arq;
        Por("icones", meus); icones.Clear();
    }

    Bitmap Icone(Grupo g, float escala)
    {
        meus ??= Ler<Dictionary<string, string>>("icones", null) ?? new();
        var p = meus.TryGetValue(g.Abrir, out var meu) && File.Exists(meu) ? meu
              : g.Chave.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && File.Exists(g.Chave) ? g.Chave : g.Abrir;
        if (!icones.TryGetValue(p, out var b))
        {
            int t = (int)(MAX * escala);                                                              // no tamanho máximo: nítido quando aumenta
            try
            {
                if (p.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) { using var ic = Icon.ExtractIcon(p, 0, t); b = ic?.ToBitmap(); }
                else if (p.EndsWith(".ico", StringComparison.OrdinalIgnoreCase)) { using var ic = new Icon(p, t, t); b = ic.ToBitmap(); }
                else if (p == meu) { using var img = Image.FromFile(p); b = new Bitmap(img, t, t); }   // png/jpg escolhido por você
            }
            catch { }
            b ??= W.IconeDe(p) ?? SystemIcons.Application.ToBitmap();                                   // pastas, arquivos e atalhos
            icones[p] = b;
        }
        return b;
    }

    static List<string> FixadosDoWindows()                                       // na primeira vez, os fixados da barra do Windows
    {
        var dir = Environment.ExpandEnvironmentVariables(@"%AppData%\Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar");
        return Directory.Exists(dir) ? Directory.GetFiles(dir, "*.lnk").ToList() : new();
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

// Prévia ao vivo das janelas de um app (miniaturas desenhadas pelo próprio Windows), ao parar o mouse sobre o ícone.
class PreviaJanelas : Camada
{
    static PreviaJanelas atual;
    public static string Chave => atual?.chave;
    readonly string chave; readonly List<(nint h, string t)> js; readonly Rectangle ancora; readonly nint[] mini;
    readonly System.Windows.Forms.Timer vigia = new() { Interval = 150 };
    const float TW = 210, TH = 128, TOPO = 24, M = 10;

    public static void Mostrar(string chave, List<(nint, string)> js, Rectangle ancora) { Fechar0(); atual = new(chave, js.Take(6).ToList(), ancora); atual.Show(); }
    public static void Fechar0() { if (atual != null && !atual.IsDisposed) atual.Close(); atual = null; }
    PreviaJanelas(string k, List<(nint, string)> j, Rectangle a) { chave = k; js = j; ancora = a; mini = new nint[j.Count]; vigia.Tick += (_, _) => Vigiar(); }

    protected override bool SemFoco => true;
    protected override SizeF Tamanho() => new(M + js.Count * (TW + M), TOPO + TH + 2 * M);
    protected override Point Posicao(Size px)
    {
        var s = Screen.PrimaryScreen.Bounds; int g = (int)(8 * E);
        int x = Math.Clamp(ancora.X + ancora.Width / 2 - px.Width / 2, s.Left + g, s.Right - px.Width - g);
        return new(x, Cfg.D.Topo ? ancora.Bottom + 3 * g : ancora.Top - px.Height - 3 * g);
    }
    protected override void Desenhar(RectangleF r)
    {
        c.Ret(r, c.T.Painel, 14); c.Borda(RectangleF.Inflate(r, -0.5f, -0.5f), c.T.Borda, 14);
        for (int i = 0; i < js.Count; i++)
        {
            var q = new RectangleF(M + i * (TW + M), M, TW, TOPO + TH); var (h, t) = js[i];
            if (c.Sobre(q)) c.Ret(RectangleF.Inflate(q, 4, 4), c.T.Hover, 10);
            c.Texto(t, new RectangleF(q.X + 2, q.Y, TW - 26, 18), 12, null, P.Semi, Al.Ini);
            var x = new RectangleF(q.Right - 20, q.Y - 1, 20, 20);
            if (c.Botao(x, "Fechar janela", 10)) { W.PostMessage(h, 0x10, 0, 0); Fechar(); }
            c.Icone("", x, 10);
            var a = new RectangleF(q.X, q.Y + TOPO, TW, TH);
            if (c.Clicou(a)) { if (W.IsIconic(h)) W.ShowWindow(h, 9); W.SetForegroundWindow(h); Fechar(); }
            Miniatura(i, h, a);
        }
    }
    void Miniatura(int i, nint h, RectangleF a)                                  // posiciona a miniatura do Windows, mantendo a proporção
    {
        if (!IsHandleCreated || (mini[i] == 0 && W.DwmRegisterThumbnail(Handle, h, out mini[i]) != 0)) return;
        W.DwmQueryThumbnailSourceSize(mini[i], out var s); if (s.Width <= 0 || s.Height <= 0) return;
        float k = Math.Min(a.Width / s.Width, a.Height / s.Height), w = s.Width * k, hh = s.Height * k, x = a.X + (a.Width - w) / 2, y = a.Y + (a.Height - hh) / 2;
        var p = new W.THUMB { flags = 1 | 4 | 8, dest = new W.RECT { L = (int)(x * E), T = (int)(y * E), R = (int)((x + w) * E), B = (int)((y + hh) * E) }, opacidade = 255, visivel = 1 };
        W.DwmUpdateThumbnailProperties(mini[i], ref p);
    }
    void Vigiar() { if (!Rectangle.Union(Bounds, ancora).Contains(Cursor.Position)) Fechar0(); }   // fecha quando o mouse sai do ícone e da prévia
    protected override void OnShown(EventArgs e) { base.OnShown(e); vigia.Start(); }
    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        vigia.Dispose(); foreach (var m in mini) if (m != 0) W.DwmUnregisterThumbnail(m);
        if (atual == this) atual = null; base.OnFormClosed(e);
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
