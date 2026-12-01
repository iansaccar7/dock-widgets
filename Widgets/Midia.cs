using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

// ===================== O que está tocando (WinRT GlobalSystemMediaTransportControls, chamado cru por vtable) =====================
static unsafe class MidiaSessao
{
    public static volatile bool Tem, Tocando;
    public static string Titulo = "", Artista = "";
    public static long Ini, Fim, Pos, Quando;              // em 100 ns; Quando = FILETIME (UTC) em que Pos foi medida
    public static Bitmap Capa;                              // só a thread da interface troca/descarta
    static Bitmap capaNova; static volatile bool trocar, ocupado;
    static string chave; static int extra; static long ultimo;
    static nint gerente, sessao;
    static readonly object trava = new();
    [ThreadStatic] static bool iniciado;
    const string CLASSE = "Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager";

    [DllImport("combase")] static extern int RoInitialize(int t);
    [DllImport("combase")] static extern int RoGetActivationFactory(nint cls, in Guid iid, out nint f);
    [DllImport("combase", CharSet = CharSet.Unicode)] static extern int WindowsCreateString(string s, int n, out nint h);
    [DllImport("combase")] static extern char* WindowsGetStringRawBuffer(nint h, uint* n);
    [DllImport("combase")] static extern int WindowsDeleteString(nint h);
    [DllImport("shcore")] static extern int CreateStreamOverRandomAccessStream(nint s, in Guid iid, out nint st);

    // ---- vtable: slot 0 QueryInterface, 2 Release, 6+ métodos da interface (ordem do Windows.Media.winmd) ----
    static nint F(nint o, int i) => (*(nint**)o)[i];
    static void Rel(nint o) { if (o != 0) ((delegate* unmanaged<nint, uint>)F(o, 2))(o); }
    static nint Obj(nint o, int i) { nint r = 0; if (o != 0) ((delegate* unmanaged<nint, nint*, int>)F(o, i))(o, &r); return r; }
    static long Num(nint o, int i) { long r = 0; ((delegate* unmanaged<nint, long*, int>)F(o, i))(o, &r); return r; }
    static string Txt(nint o, int i)
    {
        nint h = Obj(o, i); if (h == 0) return "";
        uint n; var s = new string(WindowsGetStringRawBuffer(h, &n), 0, (int)n); WindowsDeleteString(h); return s;
    }
    // espera uma IAsyncOperation<T> (consultando IAsyncInfo.Status) e devolve GetResults; libera a operação
    static nint Esperar(nint op)
    {
        if (op == 0) return 0;
        nint info = 0, r = 0; long st = 0; var iid = new Guid("00000036-0000-0000-C000-000000000046");
        ((delegate* unmanaged<nint, Guid*, nint*, int>)F(op, 0))(op, &iid, &info);
        for (int i = 0; i < 500 && info != 0 && (st = Num(info, 7)) == 0; i++) Thread.Sleep(10);
        Rel(info);
        if (st == 1) ((delegate* unmanaged<nint, nint*, int>)F(op, 8))(op, &r);
        Rel(op); return r;
    }
    static void Iniciar() { if (!iniciado) { RoInitialize(1); iniciado = true; } }

    // posição atual (avança sozinha enquanto toca) e duração
    public static TimeSpan Duracao => TimeSpan.FromTicks(Math.Max(0, Fim - Ini));
    public static TimeSpan Agora
    {
        get
        {
            long p = Pos - Ini; if (Tocando && Quando > 0) p += DateTime.UtcNow.ToFileTimeUtc() - Quando;
            return TimeSpan.FromTicks(Math.Clamp(p, 0, Math.Max(0, Fim - Ini)));
        }
    }
    public static float Frac => Fim > Ini ? (float)(Agora.Ticks / (double)(Fim - Ini)) : 0;

    // na thread da interface, a cada segundo
    public static void Tick()
    {
        if (trocar) { trocar = false; Capa?.Dispose(); Capa = capaNova; capaNova = null; }
        if (ocupado || Environment.TickCount64 - ultimo < 900) return;
        ocupado = true; ultimo = Environment.TickCount64;
        Task.Run(() => { try { lock (trava) Ler(); } catch { } ocupado = false; });
    }

    // 20 = TryTogglePlayPauseAsync, 16 = TrySkipNextAsync, 17 = TrySkipPreviousAsync
    public static void Comando(int slot)
    {
        if (!Tem) return;
        if (slot == 20) Tocando = !Tocando;                 // resposta imediata; a leitura seguinte confirma
        Task.Run(() => { try { lock (trava) { Iniciar(); Esperar(Obj(sessao, slot)); } } catch { } ultimo = 0; });
    }

    static void Ler()
    {
        Iniciar();
        if (gerente == 0)
        {
            WindowsCreateString(CLASSE, CLASSE.Length, out var h);
            RoGetActivationFactory(h, new Guid("2050c4ee-11a0-57de-aed7-c97c70338245"), out var f); WindowsDeleteString(h);
            gerente = Esperar(Obj(f, 6)); Rel(f);           // RequestAsync
            if (gerente == 0) return;
        }
        Rel(sessao); sessao = Obj(gerente, 6);              // GetCurrentSession
        if (sessao == 0) { Tem = false; if (chave != null) { chave = null; capaNova = null; trocar = true; } return; }
        nint p = Esperar(Obj(sessao, 7));                    // TryGetMediaPropertiesAsync
        if (p != 0)
        {
            string t = Txt(p, 6), a = Txt(p, 9); if (a == "") a = Txt(p, 8);   // Title, Artist (ou AlbumArtist)
            if (t + "\n" + a != chave) { chave = t + "\n" + a; extra = 3; }
            if (extra > 0)                                   // faixa nova: carrega a capa (e confirma 2x, alguns apps mandam a capa depois)
            {
                extra--; var img = Imagem(Obj(p, 15));
                if (img != null || extra == 2) { capaNova = img; trocar = true; }
            }
            Titulo = t; Artista = a; Rel(p);
        }
        nint tl = Obj(sessao, 8);                            // GetTimelineProperties
        if (tl != 0) { Ini = Num(tl, 6); Fim = Num(tl, 7); Pos = Num(tl, 10); Quando = Num(tl, 11); Rel(tl); }
        nint pb = Obj(sessao, 9);                            // GetPlaybackInfo → PlaybackStatus (4 = tocando)
        if (pb != 0) { Tocando = Num(pb, 7) == 4; Rel(pb); }
        Tem = true;
    }

    // Thumbnail → OpenReadAsync → IStream → Bitmap quadrado 256 px
    static Bitmap Imagem(nint rf)
    {
        nint ras = Esperar(Obj(rf, 6)); Rel(rf);
        if (ras == 0) return null;
        CreateStreamOverRandomAccessStream(ras, new Guid("0000000C-0000-0000-C000-000000000046"), out var st); Rel(ras);
        if (st == 0) return null;
        var ms = new MemoryStream(); var buf = new byte[32768]; uint n;
        fixed (byte* b = buf) do { n = 0; ((delegate* unmanaged<nint, byte*, uint, uint*, int>)F(st, 3))(st, b, (uint)buf.Length, &n); ms.Write(buf, 0, (int)n); } while (n > 0);
        Rel(st);
        try
        {
            ms.Position = 0; using var img = Image.FromStream(ms); int l = Math.Min(img.Width, img.Height);
            var bmp = new Bitmap(256, 256); using var g = Graphics.FromImage(bmp);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.DrawImage(img, new Rectangle(0, 0, 256, 256), (img.Width - l) / 2, (img.Height - l) / 2, l, l, GraphicsUnit.Pixel);
            return bmp;
        }
        catch { return null; }
    }
}

// Base dos widgets de mídia: mesmo card (capa grande, progresso, controles) e os mesmos desenhos.
abstract class MidiaWidget : Widget
{
    public override string Categoria => Cat.Midia;
    public override bool RealceProprio => true;
    public override string Dica => MidiaSessao.Tem ? MidiaSessao.Titulo + (MidiaSessao.Artista == "" ? "" : " — " + MidiaSessao.Artista) : "Nada tocando";
    public override SizeF Painel => new(280, MidiaSessao.Tem ? 304 : 206);
    public override void Tick() => MidiaSessao.Tick();

    protected static string Tempo(TimeSpan t) => t.ToString(t.TotalHours >= 1 ? @"h\:mm\:ss" : @"m\:ss");
    protected static string GlifoTocar => MidiaSessao.Tocando ? "" : "";
    protected static void Capa(Ctx c, RectangleF r, float raio)
    {
        if (MidiaSessao.Capa != null) { c.Imagem(MidiaSessao.Capa, r, raio); return; }
        using (var p = Ctx.Caminho(r, raio)) using (var b = new LinearGradientBrush(r, Color.FromArgb(160, 160, 166), Color.FromArgb(26, 26, 30), 55f)) c.G.FillPath(b, p);   // disco genérico
        var d = RectangleF.Inflate(r, -r.Width * 0.24f, -r.Height * 0.24f); c.Borda(d, Color.FromArgb(170, 255, 255, 255), d.Width / 2, 0.8f);
        c.Circulo(RectangleF.Inflate(d, -d.Width * 0.44f, -d.Height * 0.44f), Color.White);
    }
    // título em negrito e artista em cinza (ou "Nada tocando"); cy = centro do título, dy = distância até o artista
    protected static void Faixa(Ctx c, float x, float cy, float w, float tamT, float tamA, float dy)
    {
        if (!MidiaSessao.Tem) { c.Texto("Nada tocando", new RectangleF(x, cy + dy / 2 - 9, w, 18), tamT, c.T.Texto2, P.Semi, Al.Ini); return; }
        c.Texto(MidiaSessao.Titulo, new RectangleF(x, cy - 9, w, 18), tamT, null, P.Negrito, Al.Ini);
        c.Texto(MidiaSessao.Artista, new RectangleF(x, cy + dy - 8, w, 16), tamA, c.T.Texto2, h: Al.Ini);
    }
    // capa quadrada à esquerda, faixa no meio e botão redondo de tocar/pausar à direita
    protected static void Linha(Ctx c, RectangleF r, float capa, float tamT, float tamA)
    {
        float m = (r.Height - capa) / 2, x = r.X + m + capa + 9, dy = tamT + 1.5f; var b = new RectangleF(r.Right - 34, r.Y + 9, 26, 26);
        Capa(c, new RectangleF(r.X + m + 1, r.Y + m, capa, capa), 7);
        Faixa(c, x, r.Y + r.Height / 2 - dy / 2, b.X - 6 - x, tamT, tamA, dy);
        if (MidiaSessao.Tem) { c.Circulo(b, Color.FromArgb(26, c.T.Texto)); Botao(c, b, 20, 10.5f); }
    }
    protected static void Botao(Ctx c, RectangleF r, int slot, float tam, Color? cor = null)
    {
        string d = slot == 20 ? (MidiaSessao.Tocando ? "Pausar" : "Tocar") : slot == 16 ? "Próxima" : "Anterior";
        if (c.Botao(r, d, r.Height / 2)) MidiaSessao.Comando(slot);
        c.Icone(slot == 20 ? GlifoTocar : slot == 16 ? "" : "", r, tam, cor);
    }

    public override void DesenharPainel(Ctx c, RectangleF r)
    {
        bool s = MidiaSessao.Tem; float l = 170;
        Capa(c, new RectangleF(r.X + (r.Width - l) / 2, r.Y, l, l), 14);
        c.Texto(s ? MidiaSessao.Titulo : "Nada tocando", new RectangleF(r.X, r.Y + l + 12, r.Width, 22), 16, s ? null : c.T.Texto2, P.Semi);
        if (!s) return;
        c.Texto(MidiaSessao.Artista, new RectangleF(r.X, r.Y + l + 34, r.Width, 18), 12, c.T.Texto2);
        float y = r.Y + l + 64;
        if (MidiaSessao.Fim > MidiaSessao.Ini)
        {
            c.Barra(new RectangleF(r.X, y, r.Width, 4), MidiaSessao.Frac, c.T.Texto);
            c.Texto(Tempo(MidiaSessao.Agora), new RectangleF(r.X, y + 8, 60, 14), 11, c.T.Texto2, h: Al.Ini);
            c.Texto(Tempo(MidiaSessao.Duracao), new RectangleF(r.Right - 60, y + 8, 60, 14), 11, c.T.Texto2, h: Al.Fim);
        }
        float cx = r.X + r.Width / 2, by = y + 26;
        Botao(c, new RectangleF(cx - 82, by + 4, 36, 36), 17, 17);
        var play = new RectangleF(cx - 22, by, 44, 44); c.Circulo(play, c.T.Texto);
        Botao(c, play, 20, 19, c.T.Painel);
        Botao(c, new RectangleF(cx + 46, by + 4, 36, 36), 16, 17);
    }
}

class MidiaAgora : MidiaWidget
{
    public override string Id => "agora";
    public override string Nome => "Tocando agora";
    public override string Descricao => "Capa, título, artista e controles do que está tocando em qualquer app.";
    public override float Largura => 210;
    public override void Desenhar(Ctx c, RectangleF r) => Linha(c, r, 34, 13, 11.5f);
}

class MidiaCompacto : MidiaWidget
{
    public override string Id => "agora_compacto";
    public override string Nome => "Tocando agora (compacto)";
    public override string Descricao => "Título, artista e tocar/pausar num tile menor.";
    public override float Largura => 200;
    public override void Desenhar(Ctx c, RectangleF r) => Linha(c, r, 32, 12, 10.5f);
}

class MidiaMini : MidiaWidget
{
    public override string Id => "agora_mini";
    public override string Nome => "Tocando agora mini";
    public override string Descricao => "Um botão redondo de tocar/pausar com o progresso da faixa em anel.";
    public override float Largura => 44;
    public override bool RealceProprio => false;
    public override SizeF Painel => SizeF.Empty;
    public override void Desenhar(Ctx c, RectangleF r)
    {
        var q = new RectangleF(r.X + (r.Width - 28) / 2, r.Y + 8, 28, 28);       // anel branco do progresso com o play no meio
        c.Anel(q, MidiaSessao.Frac, c.T.Texto, 2.5f);
        c.Icone(MidiaSessao.Tem ? GlifoTocar : "", q, 10, MidiaSessao.Tem ? null : c.T.Texto2);
    }
    public override void Acao() => MidiaSessao.Comando(20);
}

class MidiaBarra : MidiaWidget
{
    public override string Id => "agora_barra";
    public override string Nome => "Tocando agora em barra";
    public override string Descricao => "A faixa atual com barra de progresso e botão de pular.";
    public override float Largura => 224;
    public override void Desenhar(Ctx c, RectangleF r)                         // capa, título/artista, barra fina; play redondo e pular
    {
        float x = r.X + 48, w = r.Width - 48 - 66;
        Capa(c, new RectangleF(r.X + 6, r.Y + 5, 34, 34), 7);
        Faixa(c, x, r.Y + 12.5f, w, 12, 10, 10.5f);
        c.Barra(new RectangleF(x, r.Y + 32, w, 3), MidiaSessao.Frac, c.T.Texto);
        if (!MidiaSessao.Tem) return;
        var p = new RectangleF(r.Right - 56, r.Y + 10, 24, 24); c.Circulo(p, Color.FromArgb(26, c.T.Texto)); Botao(c, p, 20, 10);
        Botao(c, new RectangleF(r.Right - 29, r.Y + 11, 22, 22), 16, 11);
    }
}

// ===================== Core Audio (COM embutido): volume e mudo da saída e do microfone padrão =====================
static class MidiaAudio
{
    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IEnumerador { void _Enum(); [PreserveSig] int GetDefaultAudioEndpoint(int fluxo, int papel, out IDispositivo d); }
    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IDispositivo
    {
        [PreserveSig] int Activate(ref Guid iid, int ctx, nint p, [MarshalAs(UnmanagedType.IUnknown)] out object o);
        [PreserveSig] int OpenPropertyStore(int acesso, out IPropriedades p);
        [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
    }
    [ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IPropriedades { void _Count(); void _At(); [PreserveSig] int GetValue(ref Chave k, out Variante v); }
    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IVolume
    {
        void _Reg(); void _Unreg(); void _Canais(); void _SetDb();
        [PreserveSig] int SetMasterVolumeLevelScalar(float v, ref Guid ctx);
        void _GetDb();
        [PreserveSig] int GetMasterVolumeLevelScalar(out float v);
        void _a(); void _b(); void _c(); void _d();
        [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool m, ref Guid ctx);
        [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool m);
    }
    public struct Chave { public Guid G; public int Pid; }
    public struct Variante { public ushort Vt; ushort a, b, c; public nint P; nint q; }
    [DllImport("ole32")] static extern int PropVariantClear(ref Variante v);

    public class Disp { public string Nome = "—", Id; public float Vol; public bool Mudo; public IVolume V; }
    public static readonly Disp Saida = new(), Mic = new();
    static IEnumerador en;
    static Guid vazio;

    // fluxo 0 = saída, 1 = captura; papel 0 = dispositivo padrão
    public static void Ler(Disp e, int fluxo)
    {
        en ??= (IEnumerador)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")));
        if (en.GetDefaultAudioEndpoint(fluxo, 0, out var d) != 0 || d == null)
        {
            if (e.V != null) Marshal.ReleaseComObject(e.V);
            e.V = null; e.Id = null; e.Nome = fluxo == 0 ? "Sem saída de áudio" : "Sem microfone"; return;
        }
        d.GetId(out var id);
        if (id != e.Id)                                       // trocou de dispositivo (fones, caixa, HDMI...)
        {
            if (e.V != null) Marshal.ReleaseComObject(e.V);
            var iid = typeof(IVolume).GUID; d.Activate(ref iid, 23, 0, out var o);
            e.V = o as IVolume; e.Id = id; e.Nome = "—";
            if (d.OpenPropertyStore(0, out var ps) == 0)
            {
                var k = new Chave { G = new("a45c254e-df1c-4efd-8020-67d146a850e0"), Pid = 14 };   // PKEY_Device_FriendlyName
                if (ps.GetValue(ref k, out var v) == 0) { if (v.Vt == 31) e.Nome = Marshal.PtrToStringUni(v.P); PropVariantClear(ref v); }
                Marshal.ReleaseComObject(ps);
            }
        }
        Marshal.ReleaseComObject(d);
        if (e.V != null) { e.V.GetMasterVolumeLevelScalar(out e.Vol); e.V.GetMute(out e.Mudo); }
    }
    public static void Volume(Disp e, float v) { if (e.V == null) return; e.Vol = Math.Clamp(v, 0, 1); e.V.SetMasterVolumeLevelScalar(e.Vol, ref vazio); }
    public static void Mutar(Disp e) { if (e.V == null) return; e.Mudo = !e.Mudo; e.V.SetMute(e.Mudo, ref vazio); }
}

class MidiaSaida : Widget
{
    public override string Id => "audio";
    public override string Nome => "Saída de áudio";
    public override string Categoria => Cat.Midia;
    public override string Descricao => "Dispositivo de som atual e volume; a roda do mouse ajusta e o ícone muta.";
    public override float Largura => 168;
    public override bool RealceProprio => true;
    public override string Dica => MidiaAudio.Saida.Nome;
    public override void Tick() => MidiaAudio.Ler(MidiaAudio.Saida, 0);

    public override void Desenhar(Ctx c, RectangleF r)                         // ícone (muta) + nome do dispositivo + %, barra azul grossa
    {
        var a = MidiaAudio.Saida;
        float d = c.Roda(r); if (d != 0) MidiaAudio.Volume(a, a.Vol + d * 0.02f);
        var ic = new RectangleF(r.X + 7, r.Y + 3, 18, 18);
        c.Circulo(ic, Color.FromArgb(22, c.T.Texto));
        if (c.Botao(RectangleF.Inflate(ic, 2, 2), a.Mudo ? "Ativar som" : "Mutar", 11)) MidiaAudio.Mutar(a);
        c.Icone(a.Mudo ? "" : a.Vol < 0.01f ? "" : a.Vol < 0.34f ? "" : a.Vol < 0.67f ? "" : "", ic, 10, a.Mudo ? Ctx.Vermelho : c.T.Texto2);
        var h = new RectangleF(ic.Right + 6, r.Y + 3, r.Right - ic.Right - 15, 18);
        c.Texto(a.V == null ? "—" : $"{a.Vol * 100:0}%", h, 12, c.T.Texto2, P.Semi, Al.Fim);
        c.Texto(a.Nome.Split(" (")[0], h with { Width = h.Width - 38 }, 12, null, P.Negrito, Al.Ini);   // "Alto-falantes (Realtek…)" → "Alto-falantes"
        var b = new RectangleF(r.X + 9, r.Y + 22, r.Width - 18, 15); var s = RectangleF.Inflate(b, 0, 4);
        float? alvo = c.Clique is PointF p && c.Clicou(s) ? p.X : Control.MouseButtons == MouseButtons.Left && c.Sobre(s) ? c.Mouse.X : null;
        if (alvo is float px) MidiaAudio.Volume(a, (px - b.X) / b.Width);
        ControlesUi.Barra(c, b, a.Vol, a.Mudo || a.V == null ? c.T.Texto2 : Ctx.Azul);
    }
}

class MidiaMicrofone : Widget
{
    public override string Id => "microfone";
    public override string Nome => "Microfone";
    public override string Categoria => Cat.Midia;
    public override string Descricao => "Muta o microfone e o som de todos os apps de uma vez, como numa chamada.";
    public override float Largura => 80;
    public override bool RealceProprio => true;
    public override void Tick() { MidiaAudio.Ler(MidiaAudio.Mic, 1); MidiaAudio.Ler(MidiaAudio.Saida, 0); }

    public override void Desenhar(Ctx c, RectangleF r)                         // dois círculos: microfone e fone (vermelho = mudo)
    {
        Chave(c, new RectangleF(r.X + 6, r.Y + 6.5f, 31, 31), MidiaAudio.Mic, "", "", "microfone");
        Chave(c, new RectangleF(r.X + 43, r.Y + 6.5f, 31, 31), MidiaAudio.Saida, "", "", "som");
    }
    static void Chave(Ctx c, RectangleF q, MidiaAudio.Disp d, string lig, string desl, string nome)
    {
        c.Circulo(q, d.Mudo ? Color.FromArgb(220, Ctx.Vermelho) : Color.FromArgb(22, c.T.Texto));
        if (c.Botao(q, d.V == null ? d.Nome : (d.Mudo ? "Ativar " : "Mutar ") + nome, q.Height / 2)) MidiaAudio.Mutar(d);
        c.Icone(d.Mudo ? desl : lig, q, 14, d.Mudo ? Color.White : d.V == null ? c.T.Texto2 : null);
    }
}
