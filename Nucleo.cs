using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;

// ===================== Temas =====================
record Tema(string Nome, Color Fundo, Color Painel, Color Borda, Color Card, Color Texto, Color Texto2, Color Destaque, Color Hover, int Vidro)
{
    public static readonly Tema[] Todos =
    [
        new("Black", Color.FromArgb(242, 12, 12, 14), Color.FromArgb(250, 18, 18, 20), Color.FromArgb(38, 255, 255, 255), Color.FromArgb(255, 30, 30, 33), Color.White, Color.FromArgb(150, 150, 158), Color.FromArgb(10, 132, 255), Color.FromArgb(28, 255, 255, 255), 0),
        new("White", Color.FromArgb(245, 246, 246, 248), Color.FromArgb(252, 248, 248, 250), Color.FromArgb(30, 0, 0, 0), Color.FromArgb(255, 255, 255, 255), Color.FromArgb(28, 28, 30), Color.FromArgb(112, 112, 120), Color.FromArgb(0, 122, 255), Color.FromArgb(16, 0, 0, 0), 0),
        new("Liquid Glass", Color.FromArgb(70, 255, 255, 255), Color.FromArgb(215, 36, 36, 42), Color.FromArgb(110, 255, 255, 255), Color.FromArgb(46, 255, 255, 255), Color.White, Color.FromArgb(215, 255, 255, 255), Color.White, Color.FromArgb(40, 255, 255, 255), 3),
        new("iOS Glass", Color.FromArgb(175, 248, 248, 250), Color.FromArgb(235, 248, 248, 250), Color.FromArgb(140, 255, 255, 255), Color.FromArgb(170, 255, 255, 255), Color.FromArgb(22, 22, 24), Color.FromArgb(92, 92, 98), Color.FromArgb(0, 122, 255), Color.FromArgb(18, 0, 0, 0), 3),
        new("Midnight", Color.FromArgb(242, 9, 12, 28), Color.FromArgb(250, 12, 16, 34), Color.FromArgb(48, 130, 150, 255), Color.FromArgb(255, 20, 26, 50), Color.FromArgb(236, 240, 255), Color.FromArgb(128, 138, 180), Color.FromArgb(110, 140, 255), Color.FromArgb(30, 140, 160, 255), 0),
    ];
    public static Tema Atual => Array.Find(Todos, t => t.Nome == Cfg.D.Tema) ?? Todos[0];
}

// ===================== Configuração (%AppData%\Dock\config.json) =====================
class Dados
{
    public string Tema { get; set; } = "Black";
    public int Tamanho { get; set; } = 1;                 // 0 P, 1 M, 2 G
    public bool Topo { get; set; }
    public bool H12 { get; set; }
    public List<string> Widgets { get; set; } = ["apps", "bandeja", "cpu", "ram", "rede", "clima", "relogio"];
    public Dictionary<string, JsonElement> Extra { get; set; } = [];
}

static class Cfg
{
    static readonly string Pasta = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Dock");
    public static Dados D = Carregar();
    static bool sujo;
    static Dados Carregar() { try { return JsonSerializer.Deserialize<Dados>(File.ReadAllText(Arquivo("config.json"))) ?? new(); } catch { return new(); } }
    public static void Salvar() => sujo = true;
    public static void Gravar() { if (!sujo) return; sujo = false; try { File.WriteAllText(Arquivo("config.json"), JsonSerializer.Serialize(D)); } catch { } }
    public static T Ler<T>(string k, T padrao) { try { return D.Extra.TryGetValue(k, out var e) ? e.Deserialize<T>() : padrao; } catch { return padrao; } }
    public static void Por<T>(string k, T v) { D.Extra[k] = JsonSerializer.SerializeToElement(v); Salvar(); }
    public static float Escala => D.Tamanho switch { 0 => 0.86f, 2 => 1.18f, _ => 1f };
    public static string Arquivo(string nome) { Directory.CreateDirectory(Pasta); return Path.Combine(Pasta, nome); }
}

static class Net
{
    public static readonly HttpClient Http = Criar();
    static HttpClient Criar() { var h = new HttpClient { Timeout = TimeSpan.FromSeconds(15) }; h.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) Dock/2.0"); return h; }
}

static class Cat
{
    public const string Apps = "Apps e Arquivos", Sistema = "Sistema", Midia = "Mídia e Áudio", Produtividade = "Produtividade",
        Clima = "Clima", Mercado = "Ações e Cripto", Relogios = "Relógios";
}

// ===================== Widget =====================
abstract class Widget
{
    public abstract string Id { get; }
    public abstract string Nome { get; }
    public abstract string Categoria { get; }
    public virtual string Descricao => "";
    public virtual float Largura => 110;                  // largura lógica no dock (altura sempre 44)
    public virtual string Dica => Nome;
    public virtual bool RealceProprio => false;           // true: o widget desenha o próprio realce (vários botões)
    public virtual SizeF Painel => SizeF.Empty;           // tamanho do card que abre ao clicar (Empty = sem card)
    public abstract void Desenhar(Ctx c, RectangleF r);
    public virtual void DesenharPainel(Ctx c, RectangleF r) { }
    public virtual void Acao() { }                         // clique quando não há card
    public virtual void Tick() { }                         // a cada segundo, só enquanto está no dock (ou com o card aberto)
    protected T Ler<T>(string k, T padrao) => Cfg.Ler(Id + "." + k, padrao);
    protected void Por<T>(string k, T v) => Cfg.Por(Id + "." + k, v);

    public static readonly List<Widget> Todos = Assembly.GetExecutingAssembly().GetTypes()
        .Where(t => t.IsSubclassOf(typeof(Widget)) && !t.IsAbstract)
        .Select(t => (Widget)Activator.CreateInstance(t)).OrderBy(w => w.Nome).ToList();
    public static Widget Achar(string id) => Todos.Find(w => w.Id == id);
}

// ===================== Contexto de desenho (UI imediata, coordenadas lógicas) =====================
enum Al { Ini, Centro, Fim }
enum P { Normal, Semi, Negrito, Leve, Icone }

class Ctx
{
    public Graphics G; public Tema T = Tema.Todos[0]; public Camada J;
    public float Escala = 1;                               // pixels reais por unidade lógica
    public PointF Mouse = new(-1e4f, -1e4f);
    public PointF? Clique; public MouseButtons BotaoClique; public bool Duplo;
    public float RodaPendente;
    public string Dica;
    public static readonly Color Verde = Color.FromArgb(52, 199, 89), Laranja = Color.FromArgb(255, 159, 10), Vermelho = Color.FromArgb(255, 69, 58),
        Azul = Color.FromArgb(10, 132, 255), Amarelo = Color.FromArgb(255, 204, 0), Roxo = Color.FromArgb(191, 90, 242), Ciano = Color.FromArgb(100, 210, 255);

    static readonly Dictionary<(float, P), Font> fontes = new();
    public static Font Fonte(float tam, P p = P.Normal)
    {
        if (!fontes.TryGetValue((tam, p), out var f))
            fontes[(tam, p)] = f = new Font(p switch { P.Semi => "Segoe UI Semibold", P.Leve => "Segoe UI Light", P.Icone => "Segoe Fluent Icons", _ => "Segoe UI" },
                tam, p == P.Negrito ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);
        return f;
    }
    static readonly Dictionary<(Al, Al), StringFormat> formatos = new();
    static StringFormat Formato(Al h, Al v)
    {
        if (!formatos.TryGetValue((h, v), out var sf))
        {
            sf = (StringFormat)StringFormat.GenericTypographic.Clone();
            sf.FormatFlags |= StringFormatFlags.NoWrap; sf.Trimming = StringTrimming.EllipsisCharacter;
            sf.Alignment = (StringAlignment)h; sf.LineAlignment = (StringAlignment)v; formatos[(h, v)] = sf;
        }
        return sf;
    }

    // ---- interação ----
    public bool Sobre(RectangleF r) => r.Contains(Mouse);
    public bool Clicou(RectangleF r, MouseButtons b = MouseButtons.Left)
    {
        if (Clique is PointF p && BotaoClique == b && r.Contains(p)) { Clique = null; return true; }
        return false;
    }
    public bool Botao(RectangleF r, string dica = null, float raio = 8)      // realce ao passar o mouse + clique esquerdo
    {
        if (Sobre(r)) { Ret(r, T.Hover, raio); if (dica != null) Dica = dica; }
        return Clicou(r);
    }
    public float Roda(RectangleF r) { if (!Sobre(r) || RodaPendente == 0) return 0; var d = RodaPendente; RodaPendente = 0; return d; }
    public void Pedir() => J?.Pedir();                      // redesenha logo (animação)

    // ---- desenho ----
    public static GraphicsPath Caminho(RectangleF r, float raio)
    {
        var p = new GraphicsPath(); float d = Math.Min(raio * 2, Math.Min(r.Width, r.Height));
        if (d <= 0) { p.AddRectangle(r); return p; }
        p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure(); return p;
    }
    public void Ret(RectangleF r, Color cor, float raio = 0)
    {
        using var b = new SolidBrush(cor);
        if (raio <= 0) G.FillRectangle(b, r); else { using var p = Caminho(r, raio); G.FillPath(b, p); }
    }
    public void Borda(RectangleF r, Color cor, float raio = 0, float esp = 1) { using var pen = new Pen(cor, esp); using var p = Caminho(r, raio); G.DrawPath(pen, p); }
    public void Card(RectangleF r, float raio = 10) => Ret(r, T.Card, raio);
    public void Circulo(RectangleF r, Color cor) { using var b = new SolidBrush(cor); G.FillEllipse(b, r); }
    public void Linha(PointF a, PointF b, Color cor, float esp = 1.5f) { using var p = new Pen(cor, esp) { StartCap = LineCap.Round, EndCap = LineCap.Round }; G.DrawLine(p, a, b); }

    public void Texto(string s, RectangleF r, float tam, Color? cor = null, P peso = P.Normal, Al h = Al.Centro, Al v = Al.Centro)
    {
        if (string.IsNullOrEmpty(s)) return;
        var f = Fonte(tam, peso); float fh = f.GetHeight();
        if (r.Height < fh) r = RectangleF.Inflate(r, 0, (fh - r.Height) / 2);   // o GDI+ some com o texto se a caixa for mais baixa que a linha
        using var b = new SolidBrush(cor ?? T.Texto);
        G.DrawString(s, f, b, r, Formato(h, v));
    }
    public SizeF Medir(string s, float tam, P peso = P.Normal) => string.IsNullOrEmpty(s) ? SizeF.Empty : G.MeasureString(s, Fonte(tam, peso), PointF.Empty, StringFormat.GenericTypographic);
    public void Icone(string glifo, RectangleF r, float tam, Color? cor = null) => Texto(glifo, r, tam, cor, P.Icone);   // Segoe Fluent Icons

    public void Anel(RectangleF r, float frac, Color? cor = null, float esp = 3)
    {
        var q = RectangleF.Inflate(r, -esp / 2, -esp / 2);
        using var pt = new Pen(Color.FromArgb(40, T.Texto), esp); G.DrawEllipse(pt, q);
        using var pc = new Pen(cor ?? T.Destaque, esp) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        float a = 360 * Math.Clamp(frac, 0, 1); if (a > 0.5f) G.DrawArc(pc, q, -90, a);
    }
    public void Barra(RectangleF r, float frac, Color? cor = null)
    {
        Ret(r, Color.FromArgb(40, T.Texto), r.Height / 2);
        var f = r with { Width = r.Width * Math.Clamp(frac, 0, 1) };
        if (f.Width > 0.5f) Ret(f, cor ?? T.Destaque, r.Height / 2);
    }
    public void Grafico(RectangleF r, IReadOnlyList<float> v, Color? cor = null, bool area = true, float? min = null, float? max = null)
    {
        if (v == null || v.Count < 2 || r.Height <= 0) return;
        float lo = min ?? v.Min(), hi = max ?? v.Max(); if (hi - lo < 1e-6f) hi = lo + 1;
        var pts = new PointF[v.Count];
        for (int i = 0; i < v.Count; i++) pts[i] = new(r.X + r.Width * i / (v.Count - 1), r.Bottom - r.Height * Math.Clamp((v[i] - lo) / (hi - lo), 0, 1));
        var c = cor ?? T.Destaque;
        if (area)
        {
            using var p = new GraphicsPath(); p.AddLines(pts); p.AddLine(pts[^1], new PointF(r.Right, r.Bottom)); p.AddLine(new PointF(r.Right, r.Bottom), new PointF(r.X, r.Bottom)); p.CloseFigure();
            using var b = new LinearGradientBrush(RectangleF.Inflate(r, 0, 1), Color.FromArgb(90, c), Color.FromArgb(0, c), 90f); G.FillPath(b, p);
        }
        using var pen = new Pen(c, 1.6f) { LineJoin = LineJoin.Round }; G.DrawLines(pen, pts);
    }
    public void Imagem(Image img, RectangleF r, float raio = 6)
    {
        if (img == null) return;
        if (raio <= 0) { G.DrawImage(img, r); return; }
        using var tb = new TextureBrush(img, WrapMode.Clamp);
        tb.TranslateTransform(r.X, r.Y); tb.ScaleTransform(r.Width / img.Width, r.Height / img.Height);
        using var p = Caminho(r, raio); G.FillPath(tb, p);
    }

    // Campo de texto de uma linha (só em cards e janelas que recebem foco). Retorna o texto; enter = true quando apertou Enter.
    public string Entrada(RectangleF r, string id, string dica, out bool enter, string valor = "", bool limpar = false)
    {
        enter = false;
        if (J == null) { Ret(r, Color.FromArgb(22, T.Texto), 8); Texto(string.IsNullOrEmpty(valor) ? dica : valor, RectangleF.Inflate(r, -10, 0), 13, string.IsNullOrEmpty(valor) ? T.Texto2 : T.Texto, h: Al.Ini); return valor; }
        bool f = J.Foco == id;
        if (Clicou(r) && !f) { J.Foco = id; J.Buffer = valor ?? ""; f = true; }
        Ret(r, Color.FromArgb(f ? 36 : 20, T.Texto), 8);
        if (f) Borda(r, T.Destaque, 8, 1.2f);
        var t = f ? J.Buffer : valor; var ri = RectangleF.Inflate(r, -10, 0);
        if (string.IsNullOrEmpty(t)) Texto(dica, ri, 13, T.Texto2, h: Al.Ini);
        else Texto(t, ri, 13, T.Texto, h: Medir(t, 13).Width > ri.Width ? Al.Fim : Al.Ini);
        if (f) { float w = Math.Min(Medir(t, 13).Width, ri.Width); Ret(new RectangleF(ri.X + w + 1, r.Y + r.Height * 0.25f, 1.3f, r.Height * 0.5f), T.Texto); }
        if (f && J.Enter)
        {
            enter = true; J.Enter = false; var res = J.Buffer;
            if (limpar) J.Buffer = ""; else J.Foco = null;
            return res;
        }
        return t;
    }
}

// ===================== Janela em camadas (transparência por pixel + vidro) =====================
abstract class Camada : Form
{
    protected readonly Ctx c = new();
    public string Foco; public string Buffer = ""; public bool Enter;
    readonly ToolTip tip = new() { ShowAlways = true }; string dicaAtual;
    readonly System.Windows.Forms.Timer anim = new() { Interval = 30 };

    protected Camada()
    {
        FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; StartPosition = FormStartPosition.Manual; TopMost = true; c.J = this;
        anim.Tick += (_, _) => { anim.Stop(); Render(); };
    }
    protected virtual bool SemFoco => false;               // true: não rouba o foco (o dock)
    protected virtual bool UsaTamanhoDoDock => true;       // P/M/G vale para o dock e seus cards
    protected override CreateParams CreateParams { get { var cp = base.CreateParams; cp.ExStyle |= 0x80000 | 0x80 | (SemFoco ? 0x08000000 : 0); return cp; } }
    protected override bool ShowWithoutActivation => SemFoco;
    public float E => DeviceDpi / 96f * (UsaTamanhoDoDock ? Cfg.Escala : 1f);

    protected abstract SizeF Tamanho();                    // tamanho lógico
    protected abstract Point Posicao(Size px);             // posição na tela, em pixels
    protected abstract void Desenhar(RectangleF r);        // desenha com c (coordenadas lógicas)
    protected virtual void NaoConsumido(PointF p, MouseButtons b) { }

    public void Pedir() { if (!anim.Enabled) anim.Start(); }
    public void Fechar() => BeginInvoke(Close);            // seguro de chamar durante o desenho

    public void Render()
    {
        if (IsDisposed || !IsHandleCreated) return;
        var t = Tamanho(); float e = E;
        var px = new Size(Math.Max(1, (int)Math.Ceiling(t.Width * e)), Math.Max(1, (int)Math.Ceiling(t.Height * e)));
        var pos = Posicao(px);
        using var bmp = new Bitmap(px.Width, px.Height, PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.ScaleTransform(e, e);
            c.G = g; c.T = Tema.Atual; c.Escala = e; c.Dica = null;
            try { Desenhar(new RectangleF(0, 0, t.Width, t.Height)); } catch { }
            if (c.Clique is PointF p) { var b = c.BotaoClique; c.Clique = null; NaoConsumido(p, b); }
            c.RodaPendente = 0; c.Duplo = false; c.G = null;
        }
        if (IsDisposed) return;
        if (Bounds != new Rectangle(pos, px)) Bounds = new Rectangle(pos, px);
        var scr = W.GetDC(0); var mem = W.CreateCompatibleDC(scr); var hb = bmp.GetHbitmap(Color.FromArgb(0)); var old = W.SelectObject(mem, hb);
        var pt = pos; var sz = px; var sp = Point.Empty; var bl = new W.BLEND { Alpha = 255, Format = 1 };
        W.UpdateLayeredWindow(Handle, scr, ref pt, ref sz, mem, ref sp, 0, ref bl, 2);
        W.SelectObject(mem, old); W.DeleteObject(hb); W.DeleteDC(mem); W.ReleaseDC(0, scr);
        if (c.Dica != dicaAtual) { dicaAtual = c.Dica; tip.SetToolTip(this, dicaAtual); }
    }

    public SizeF DesenharEm(Graphics g)                    // usado pela prévia, sem janela
    {
        var t = Tamanho(); c.G = g; c.T = Tema.Atual; c.Escala = 1.5f;
        Desenhar(new RectangleF(0, 0, t.Width, t.Height)); c.G = null; return t;
    }

    public void AplicarVidro()
    {
        int v = Tema.Atual.Vidro;
        var ac = new W.ACCENT { Estado = v, Flags = 2, Cor = v > 0 ? 0x30101010 : 0 };
        var p = Marshal.AllocHGlobal(16); Marshal.StructureToPtr(ac, p, false);
        var d = new W.WCAD { Attr = 19, Data = p, Size = 16 }; W.SetWindowCompositionAttribute(Handle, ref d); Marshal.FreeHGlobal(p);
        int r = 2; W.DwmSetWindowAttribute(Handle, 33, ref r, 4);
    }

    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); AplicarVidro(); }
    protected override void OnShown(EventArgs e) { base.OnShown(e); Render(); }
    protected override void OnPaint(PaintEventArgs e) { }
    protected override void OnPaintBackground(PaintEventArgs e) { }
    protected override void OnMouseMove(MouseEventArgs e) { c.Mouse = new PointF(e.X / E, e.Y / E); Pedir(); base.OnMouseMove(e); }
    protected override void OnMouseLeave(EventArgs e) { c.Mouse = new(-1e4f, -1e4f); Pedir(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { c.Duplo = e.Clicks > 1; base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { c.Clique = new PointF(e.X / E, e.Y / E); c.BotaoClique = e.Button; Render(); Pedir(); base.OnMouseUp(e); }
    protected override void OnMouseWheel(MouseEventArgs e) { c.Mouse = new PointF(e.X / E, e.Y / E); c.RodaPendente += e.Delta / 120f; Render(); base.OnMouseWheel(e); }
    protected override void OnKeyPress(KeyPressEventArgs e)
    {
        if (Foco == null) return;
        if (e.KeyChar == '\b') { if (Buffer.Length > 0) Buffer = Buffer[..^1]; }
        else if (e.KeyChar == '\r') { if (ModifierKeys.HasFlag(Keys.Shift)) Buffer += "\n"; else Enter = true; }   // Shift+Enter pula linha
        else if (!char.IsControl(e.KeyChar)) Buffer += e.KeyChar;
        Render(); Pedir();
    }
    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Escape) { if (Foco != null) Foco = null; else Fechar(); }
        else if (e.Control && e.KeyCode == Keys.V && Foco != null) Buffer += Clipboard.GetText().ReplaceLineEndings(" ");
        Render(); base.OnKeyDown(e);
    }
}

// ===================== Card que abre ao clicar num widget =====================
class Painel : Camada
{
    public readonly Widget Wd; readonly Rectangle ancora; readonly bool paraBaixo;
    readonly System.Windows.Forms.Timer t = new() { Interval = 1000 };
    public Painel(Widget w, Rectangle a, bool baixo)
    {
        Wd = w; ancora = a; paraBaixo = baixo;
        t.Tick += (_, _) => { if (!Cfg.D.Widgets.Contains(Wd.Id)) try { Wd.Tick(); } catch { } Render(); }; t.Start();
    }
    protected override SizeF Tamanho() => new(Wd.Painel.Width + 28, Wd.Painel.Height + 28);
    protected override Point Posicao(Size px)
    {
        var s = Screen.PrimaryScreen.Bounds; int g = (int)(10 * E);
        int x = Math.Clamp(ancora.X + ancora.Width / 2 - px.Width / 2, s.Left + g, s.Right - px.Width - g);
        return new(x, paraBaixo ? ancora.Bottom + g + (int)(6 * E) : ancora.Top - px.Height - g - (int)(6 * E));
    }
    protected override void Desenhar(RectangleF r)
    {
        c.Ret(r, c.T.Painel, 18); c.Borda(RectangleF.Inflate(r, -0.5f, -0.5f), c.T.Borda, 18);
        Wd.DesenharPainel(c, RectangleF.Inflate(r, -14, -14));
    }
    protected override void OnDeactivate(EventArgs e) { base.OnDeactivate(e); Fechar(); }
    protected override void OnFormClosed(FormClosedEventArgs e) { t.Dispose(); base.OnFormClosed(e); }
}

// ===================== Prévia sem janela (para conferir o desenho): Dock.exe --previa saida.png [tema] [ids...] =====================
static class Previa
{
    public static void Gerar(string saida, string[] args)
    {
        if (args.Length > 0 && Array.Exists(Tema.Todos, t => t.Nome == args[0])) { Cfg.D.Tema = args[0]; args = args[1..]; }
        if (args.Length > 0 && args[0] is "seletor" or "ajustes" or "menu")                // janelas grandes
        {
            using Camada j = args[0] switch { "seletor" => new Seletor(), "ajustes" => new Ajustes(), _ => new MenuDock(Point.Empty, [("Widgets…", "", null), ("Configurações…", "", null), ("Sair", "", null)]) };
            using var b = new Bitmap(1200, 900, PixelFormat.Format32bppPArgb); using var gr = Graphics.FromImage(b);
            gr.Clear(Color.FromArgb(70, 80, 110)); gr.SmoothingMode = SmoothingMode.AntiAlias; gr.TextRenderingHint = TextRenderingHint.AntiAliasGridFit; gr.ScaleTransform(1.5f, 1.5f);
            j.DesenharEm(gr); b.Save(saida); return;
        }
        var ws = args.Length > 0 ? args.Select(Widget.Achar).Where(w => w != null).ToList() : Widget.Todos;
        for (int i = 0; i < 4; i++) { foreach (var w in ws) try { w.Tick(); } catch { } Thread.Sleep(1200); }
        var T = Tema.Atual; float e = 1.5f;
        float larg = 40 + ws.Max(w => w.Largura + 40 + Math.Max(w.Painel.Width, 0) + 40);
        float alt = 20 + ws.Sum(w => Math.Max(56, w.Painel.Height + 28) + 34);
        using var bmp = new Bitmap((int)(larg * e), (int)(alt * e), PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(bmp);
        g.Clear(Color.FromArgb(70, 80, 110)); g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.ScaleTransform(e, e);
        var c = new Ctx { G = g, T = T, Escala = e }; float y = 20;
        foreach (var w in ws)
        {
            c.Texto($"{w.Id} — {w.Nome} ({w.Categoria})", new RectangleF(20, y, larg - 40, 18), 12, Color.White, P.Semi, Al.Ini); y += 22;
            var dock = new RectangleF(20, y, w.Largura + 12, 56); c.Ret(dock, T.Fundo, 18);
            try { w.Desenhar(c, new RectangleF(26, y + 6, w.Largura, 44)); } catch (Exception ex) { c.Texto(ex.Message, dock, 10, Ctx.Vermelho); }
            if (w.Painel != SizeF.Empty)
            {
                var pr = new RectangleF(dock.Right + 30, y, w.Painel.Width + 28, w.Painel.Height + 28); c.Ret(pr, T.Painel, 18);
                try { w.DesenharPainel(c, RectangleF.Inflate(pr, -14, -14)); } catch (Exception ex) { c.Texto(ex.Message, pr, 10, Ctx.Vermelho); }
            }
            y += Math.Max(56, w.Painel.Height + 28) + 12;
        }
        bmp.Save(saida);
    }
}
