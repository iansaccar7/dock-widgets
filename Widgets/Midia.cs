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

// ===================== Core Audio (COM embutido): volume e mudo da saída e do microfone padrão, apps tocando e saídas =====================
static class MidiaAudio
{
    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IEnumerador { [PreserveSig] int EnumAudioEndpoints(int fluxo, int estado, out IColecao c); [PreserveSig] int GetDefaultAudioEndpoint(int fluxo, int papel, out IDispositivo d); }
    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IColecao { [PreserveSig] int GetCount(out int n); [PreserveSig] int Item(int i, out IDispositivo d); }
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
    // sessões dos apps: IAudioSessionManager2 → IAudioSessionEnumerator → IAudioSessionControl2 / ISimpleAudioVolume
    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface ISessoes { void _a(); void _b(); [PreserveSig] int GetSessionEnumerator(out ILista l); }
    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface ILista { [PreserveSig] int GetCount(out int n); [PreserveSig] int GetSession(int i, [MarshalAs(UnmanagedType.IUnknown)] out object s); }
    [ComImport, Guid("bfb7ff88-7239-4fc9-8fa2-07c950be9c6d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface ISessao
    {
        [PreserveSig] int GetState(out int s);                  // 1 = tocando
        void _1(); void _2(); void _3(); void _4(); void _5(); void _6(); void _7(); void _8(); void _9(); void _10();
        [PreserveSig] int GetProcessId(out uint pid);
        [PreserveSig] int IsSystemSoundsSession();              // 0 = sons do sistema
    }
    [ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IVolApp
    {
        [PreserveSig] int SetMasterVolume(float v, ref Guid ctx);
        [PreserveSig] int GetMasterVolume(out float v);
        [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool m, ref Guid ctx);
        [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool m);
    }
    // IPolicyConfig: NÃO documentada (a mesma que o painel de Som do Windows usa). Só chamamos SetDefaultEndpoint, o 11º método.
    [ComImport, Guid("f8679f50-850a-41cf-9c72-430f290290c8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPolitica { void _1(); void _2(); void _3(); void _4(); void _5(); void _6(); void _7(); void _8(); void _9(); void _10(); [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string id, int papel); }
    public struct Chave { public Guid G; public int Pid; }
    public struct Variante { public ushort Vt; ushort a, b, c; public nint P; nint q; }
    [DllImport("ole32")] static extern int PropVariantClear(ref Variante v);

    public class Disp { public string Nome = "—", Id; public float Vol; public bool Mudo; public IVolume V; }
    public class App { public string Nome; public Bitmap Icone; public float Vol; public bool Mudo; public readonly List<IVolApp> V = []; }
    public static readonly Disp Saida = new(), Mic = new();
    public static List<App> Apps = [];                         // apps tocando som agora (um por nome, juntando as sessões)
    public static (string Id, string Nome)[] Saidas = [];
    static readonly Dictionary<uint, (string, Bitmap)> procs = [];
    static IEnumerador en;
    static IEnumerador En => en ??= (IEnumerador)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")));
    static Guid vazio; static long lido;

    static string Nome(IDispositivo d)
    {
        string n = "—";
        if (d.OpenPropertyStore(0, out var ps) != 0) return n;
        var k = new Chave { G = new("a45c254e-df1c-4efd-8020-67d146a850e0"), Pid = 14 };   // PKEY_Device_FriendlyName
        if (ps.GetValue(ref k, out var v) == 0) { if (v.Vt == 31) n = Marshal.PtrToStringUni(v.P); PropVariantClear(ref v); }
        Marshal.ReleaseComObject(ps); return n;
    }

    // fluxo 0 = saída, 1 = captura; papel 0 = dispositivo padrão
    public static void Ler(Disp e, int fluxo)
    {
        if (En.GetDefaultAudioEndpoint(fluxo, 0, out var d) != 0 || d == null)
        {
            if (e.V != null) Marshal.ReleaseComObject(e.V);
            e.V = null; e.Id = null; e.Nome = fluxo == 0 ? "Sem saída de áudio" : "Sem microfone"; return;
        }
        d.GetId(out var id);
        if (id != e.Id)                                       // trocou de dispositivo (fones, caixa, HDMI...)
        {
            if (e.V != null) Marshal.ReleaseComObject(e.V);
            var iid = typeof(IVolume).GUID; d.Activate(ref iid, 23, 0, out var o);
            e.V = o as IVolume; e.Id = id; e.Nome = Nome(d);
        }
        Marshal.ReleaseComObject(d);
        if (e.V != null) { e.V.GetMasterVolumeLevelScalar(out e.Vol); e.V.GetMute(out e.Mudo); }
    }
    public static void Volume(Disp e, float v) { if (e.V == null) return; e.Vol = Math.Clamp(v, 0, 1); e.V.SetMasterVolumeLevelScalar(e.Vol, ref vazio); }
    public static void Mutar(Disp e) { if (e.V == null) return; e.Mudo = !e.Mudo; e.V.SetMute(e.Mudo, ref vazio); }
    public static void Volume(App a, float v) { a.Vol = Math.Clamp(v, 0, 1); foreach (var x in a.V) x.SetMasterVolume(a.Vol, ref vazio); }
    public static void Mutar(App a) { a.Mudo = !a.Mudo; foreach (var x in a.V) x.SetMute(a.Mudo, ref vazio); }

    // Apps tocando som na saída padrão e a lista de saídas. Só com o card aberto e no máximo 1× por segundo.
    public static void LerMixer()
    {
        if (Environment.TickCount64 - lido < 1000) return;
        lido = Environment.TickCount64;
        foreach (var a in Apps) foreach (var x in a.V) Marshal.ReleaseComObject(x);
        var l = new List<App>(); var vistos = new HashSet<uint>(); var ss = new List<(string, string)>();
        try
        {
            Ler(Saida, 0);
            if (En.GetDefaultAudioEndpoint(0, 0, out var d) == 0 && d != null)
            {
                var iid = typeof(ISessoes).GUID;
                if (d.Activate(ref iid, 23, 0, out var o) == 0 && o is ISessoes sm && sm.GetSessionEnumerator(out var se) == 0)
                {
                    se.GetCount(out int n);
                    for (int i = 0; i < n; i++)
                    {
                        if (se.GetSession(i, out var so) != 0 || so == null) continue;
                        var s = (ISessao)so;
                        if (s.GetState(out int st) == 0 && st == 1 && s.IsSystemSoundsSession() != 0 && s.GetProcessId(out uint pid) == 0 && so is IVolApp v)
                        {
                            vistos.Add(pid); var (nome, ic) = Proc(pid);
                            var a = l.Find(x => x.Nome == nome);
                            if (a == null) { l.Add(a = new App { Nome = nome, Icone = ic }); v.GetMasterVolume(out a.Vol); v.GetMute(out a.Mudo); }
                            a.V.Add(v);
                        }
                        else Marshal.ReleaseComObject(so);
                    }
                    Marshal.ReleaseComObject(se);
                }
                if (o != null) Marshal.ReleaseComObject(o);
                Marshal.ReleaseComObject(d);
            }
            if (En.EnumAudioEndpoints(0, 1, out var col) == 0)  // saídas ativas
            {
                col.GetCount(out int n);
                for (int i = 0; i < n; i++) if (col.Item(i, out var x) == 0) { x.GetId(out var id); ss.Add((id, Nome(x))); Marshal.ReleaseComObject(x); }
                Marshal.ReleaseComObject(col);
            }
        }
        catch { }
        foreach (var k in procs.Keys.Where(k => !vistos.Contains(k)).ToList()) { procs[k].Item2?.Dispose(); procs.Remove(k); }
        Apps = [.. l.OrderBy(a => a.Nome)]; Saidas = [.. ss];
    }

    // Nome (descrição do exe) e ícone do processo, com cache enquanto ele tocar.
    static (string, Bitmap) Proc(uint pid)
    {
        if (procs.TryGetValue(pid, out var r)) return r;
        string c = W.Caminho(pid), n = null;
        try { if (c != "") n = System.Diagnostics.FileVersionInfo.GetVersionInfo(c).FileDescription?.Trim(); } catch { }
        if (string.IsNullOrEmpty(n) && c != "") n = Path.GetFileNameWithoutExtension(c);
        if (string.IsNullOrEmpty(n)) try { using var p = System.Diagnostics.Process.GetProcessById((int)pid); n = p.ProcessName; } catch { n = "Outro app"; }   // serviço de outro usuário: só o nome
        return procs[pid] = (n, c == "" ? null : W.IconeDe(c));
    }

    // Trocar a saída padrão não tem API pública: usa a IPolicyConfig (não documentada) nos 3 papéis (sons, multimídia e chamadas),
    // como o painel de Som faz. Se ela não existir ou recusar, abre as Configurações de som.
    public static void Padrao(string id)
    {
        bool ok;
        try
        {
            var p = (IPolitica)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("870af99c-171d-4f9e-af0d-e63df40c2bc9")));
            ok = true; for (int r = 0; r < 3; r++) ok &= p.SetDefaultEndpoint(id, r) >= 0;
            Marshal.ReleaseComObject(p);
        }
        catch { ok = false; }
        if (!ok) W.Abrir("ms-settings:sound");
        lido = 0;
    }
}

class MidiaSaida : Widget
{
    public override string Id => "audio";
    public override string Nome => "Saída de áudio";
    public override string Categoria => Cat.Midia;
    public override string Descricao => "Volume da saída de som (a roda ajusta, o ícone muta); o card tem o volume de cada app e troca a saída.";
    public override float Largura => 168;
    public override bool RealceProprio => true;
    public override string Dica => MidiaAudio.Saida.Nome;
    public override SizeF Painel { get { MidiaAudio.LerMixer(); return new(300, 170 + Math.Max(1, MidiaAudio.Apps.Count) * 34 + Math.Min(MaxS, MidiaAudio.Saidas.Length) * 30); } }
    const int MaxS = 5; int ini;                                              // até 5 saídas visíveis; a roda rola o resto
    public override void Tick() => MidiaAudio.Ler(MidiaAudio.Saida, 0);

    static string Glifo(float v, bool mudo) => mudo ? "" : v < 0.01f ? "" : v < 0.34f ? "" : v < 0.67f ? "" : "";
    // x do mouse quando clica ou arrasta (botão esquerdo apertado) sobre a barra
    static float? Alvo(Ctx c, RectangleF s) => c.Clique is PointF p && c.Clicou(s) ? p.X : Control.MouseButtons == MouseButtons.Left && c.Sobre(s) ? c.Mouse.X : null;

    public override void Desenhar(Ctx c, RectangleF r)                         // ícone (muta) + nome do dispositivo + %, barra azul grossa
    {
        var a = MidiaAudio.Saida;
        float d = c.Roda(r); if (d != 0) MidiaAudio.Volume(a, a.Vol + d * 0.02f);
        var ic = new RectangleF(r.X + 7, r.Y + 3, 18, 18);
        c.Circulo(ic, Color.FromArgb(22, c.T.Texto));
        if (c.Botao(RectangleF.Inflate(ic, 2, 2), a.Mudo ? "Ativar som" : "Mutar", 11)) MidiaAudio.Mutar(a);
        c.Icone(Glifo(a.Vol, a.Mudo), ic, 10, a.Mudo ? Ctx.Vermelho : c.T.Texto2);
        var h = new RectangleF(ic.Right + 6, r.Y + 3, r.Right - ic.Right - 15, 18);
        c.Texto(a.V == null ? "—" : $"{a.Vol * 100:0}%", h, 12, c.T.Texto2, P.Semi, Al.Fim);
        c.Texto(a.Nome.Split(" (")[0], h with { Width = h.Width - 38 }, 12, null, P.Negrito, Al.Ini);   // "Alto-falantes (Realtek…)" → "Alto-falantes"
        var b = new RectangleF(r.X + 9, r.Y + 22, r.Width - 18, 15);
        if (Alvo(c, RectangleF.Inflate(b, 0, 4)) is float px) MidiaAudio.Volume(a, (px - b.X) / b.Width);
        ControlesUi.Barra(c, b, a.Vol, a.Mudo || a.V == null ? c.T.Texto2 : Ctx.Azul);
    }

    // Card estilo Central de Controle: volume geral grande, volume de cada app tocando e as saídas como lista de seleção.
    public override void DesenharPainel(Ctx c, RectangleF r)
    {
        var a = MidiaAudio.Saida; float y = r.Y;
        c.Texto("Som", new RectangleF(r.X, y, r.Width - 34, 22), 15, null, P.Semi, Al.Ini);
        var mu = new RectangleF(r.Right - 28, y - 2, 28, 26);
        if (c.Botao(mu, a.Mudo ? "Ativar som" : "Mutar", 7)) MidiaAudio.Mutar(a);
        c.Icone(a.Mudo ? "" : "", mu, 14, a.Mudo ? Ctx.Vermelho : c.T.Texto2);
        var g = new RectangleF(r.X, y + 30, r.Width, 46);
        float d = c.Roda(g); if (d != 0) MidiaAudio.Volume(a, a.Vol + d * 0.02f);
        if (Alvo(c, g) is float px) MidiaAudio.Volume(a, (px - g.X) / g.Width);
        ControlesUi.Barra(c, g, a.Vol, a.Mudo || a.V == null ? c.T.Texto2 : c.T.Texto);
        c.Icone(Glifo(a.Vol, a.Mudo), new RectangleF(g.X + 10, g.Y, 26, g.Height), 18, a.Vol * g.Width > 38 ? c.T.Painel : c.T.Texto2);
        c.Texto(a.V == null ? "—" : $"{a.Vol * 100:0}%", new RectangleF(g.Right - 62, g.Y, 48, g.Height), 13, a.Vol > 0.93f ? c.T.Painel : c.T.Texto2, P.Semi, Al.Fim);

        y += 90; c.Texto("Apps", new RectangleF(r.X, y, r.Width, 16), 11.5f, c.T.Texto2, P.Semi, Al.Ini); y += 20;
        if (MidiaAudio.Apps.Count == 0) { c.Texto("Nenhum app tocando som agora", new RectangleF(r.X, y, r.Width, 34), 12, c.T.Texto2, h: Al.Ini); y += 34; }
        foreach (var ap in MidiaAudio.Apps)
        {
            var q = new RectangleF(r.X + 1, y + 6, 22, 22);
            if (c.Botao(RectangleF.Inflate(q, 3, 3), (ap.Mudo ? "Ativar o som de " : "Mutar ") + ap.Nome, 7)) MidiaAudio.Mutar(ap);
            if (ap.Icone != null) c.Imagem(ap.Icone, q, 0); else c.IconeApp(q, Ctx.Azul, "");
            if (ap.Mudo) { c.Ret(q, Color.FromArgb(170, c.T.Painel), 5); c.Icone("", q, 11, Ctx.Vermelho); }
            c.Texto(ap.Nome, new RectangleF(r.X + 31, y, 100, 34), 12.5f, null, h: Al.Ini);
            var b = new RectangleF(r.X + 138, y + 13, r.Width - 138 - 42, 8);
            float rd = c.Roda(new RectangleF(r.X, y, r.Width, 34)); if (rd != 0) MidiaAudio.Volume(ap, ap.Vol + rd * 0.02f);
            if (Alvo(c, RectangleF.Inflate(b, 4, 9)) is float x) MidiaAudio.Volume(ap, (x - b.X) / b.Width);
            ControlesUi.Barra(c, b, ap.Vol, ap.Mudo ? c.T.Texto2 : c.T.Texto);
            c.Texto(ap.Mudo ? "mudo" : $"{ap.Vol * 100:0}%", new RectangleF(b.Right + 4, y, r.Right - b.Right - 4, 34), 11.5f, c.T.Texto2, h: Al.Fim);
            y += 34;
        }

        y += 10; c.Texto("Saída", new RectangleF(r.X, y, r.Width, 16), 11.5f, c.T.Texto2, P.Semi, Al.Ini); y += 20;
        var ls = MidiaAudio.Saidas;
        ini = Math.Clamp(ini - Math.Sign(c.Roda(new RectangleF(r.X, y, r.Width, MaxS * 30))), 0, Math.Max(0, ls.Length - MaxS));
        if (ls.Length > MaxS) c.Texto($"{ini + 1}–{ini + MaxS} de {ls.Length} · role para ver mais", new RectangleF(r.X, y - 20, r.Width, 16), 11, c.T.Texto2, h: Al.Fim);
        foreach (var (id, nome) in ls.Skip(ini).Take(MaxS))
        {
            var q = new RectangleF(r.X - 6, y, r.Width + 12, 30); bool atual = id == a.Id;
            if (c.Botao(q, atual ? null : "Usar esta saída", 8) && !atual) MidiaAudio.Padrao(id);
            c.Icone("", new RectangleF(r.X, y, 22, 30), 13, c.T.Texto2);
            c.Texto(nome, new RectangleF(r.X + 30, y, r.Width - 56, 30), 12.5f, null, atual ? P.Semi : P.Normal, Al.Ini);
            if (atual) c.Icone("", new RectangleF(r.Right - 22, y, 22, 30), 13, c.T.Destaque);
            y += 30;
        }
        var cf = new RectangleF(r.X - 6, y + 4, 190, 26);
        if (c.Botao(cf, "Abre as Configurações de som do Windows", 8)) W.Abrir("ms-settings:sound");
        c.Icone("", new RectangleF(r.X, cf.Y, 22, cf.Height), 13, c.T.Texto2);
        c.Texto("Configurações de som", new RectangleF(r.X + 30, cf.Y, 150, cf.Height), 12.5f, c.T.Texto2, h: Al.Ini);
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
