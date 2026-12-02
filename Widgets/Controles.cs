using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using Microsoft.Win32;

// ===================== WinRT/COM "cru" (vtable): rádios, hotspot e modo avião =====================
// Slots conferidos no Windows.Devices.winmd / Windows.Networking.winmd e no proxy do IRadioManager (OneCoreCommonProxyStub.dll).
// Tudo roda em threads do pool (MTA); nunca na thread da interface.
static unsafe class ControlesRT
{
    [DllImport("combase", CharSet = CharSet.Unicode)] static extern int WindowsCreateString(string s, int n, out nint h);
    [DllImport("combase")] static extern int WindowsDeleteString(nint h);
    [DllImport("combase")] static extern int RoGetActivationFactory(nint cls, in Guid iid, out nint f);
    [DllImport("ole32")] static extern int CoIncrementMTAUsage(out nint cookie);
    [DllImport("ole32")] static extern int CoCreateInstance(in Guid clsid, nint outer, int ctx, in Guid iid, out nint p);
    static ControlesRT() => CoIncrementMTAUsage(out _);              // mantém o MTA vivo para as threads do pool

    static nint Fabrica(string cls, string iid)
    {
        WindowsCreateString(cls, cls.Length, out var h);
        try { return RoGetActivationFactory(h, new Guid(iid), out var f) < 0 ? -1 : f; } finally { WindowsDeleteString(h); }
    }
    static nint F(nint o, int i) => (*(nint**)o)[i];
    static void Soltar(nint o) { if (o > 0) ((delegate* unmanaged<nint, uint>)F(o, 2))(o); }
    // método que devolve um valor (int ou ponteiro); -1 = falhou
    static nint Get(nint o, int i) { nint r = 0; return o > 0 && ((delegate* unmanaged<nint, nint*, int>)F(o, i))(o, &r) >= 0 ? r : -1; }
    static nint Get(nint o, int i, nint a) { nint r = 0; return o > 0 && ((delegate* unmanaged<nint, nint, nint*, int>)F(o, i))(o, a, &r) >= 0 ? r : -1; }
    // espera um IAsyncOperation<T> (consultando IAsyncInfo.Status) e devolve GetResults; solta a operação
    static nint Esperar(nint op)
    {
        if (op <= 0) return -1;
        var iid = new Guid("00000036-0000-0000-C000-000000000046"); nint info = 0, st = 0;
        ((delegate* unmanaged<nint, Guid*, nint*, int>)F(op, 0))(op, &iid, &info);
        for (int i = 0; i < 500 && (st = Get(info, 7)) == 0; i++) Thread.Sleep(20);   // Started → espera até 10 s
        var r = st == 1 ? Get(op, 8) : -1;                                             // Completed → GetResults
        Soltar(info); Soltar(op); return r;
    }

    // ---- Wi-Fi [0] e Bluetooth [1]: Windows.Devices.Radios.Radio ----
    static nint radioF; static readonly nint[] radios = new nint[2]; static bool acesso; static int leituras;
    static void Radios()
    {
        if (radioF == 0) radioF = Fabrica("Windows.Devices.Radios.Radio", "5fb6a12e-67cb-46ae-aae9-65919f86eff4");   // IRadioStatics
        var lista = Esperar(Get(radioF, 6));                                            // GetRadiosAsync → IVectorView<Radio>
        var novos = new nint[2];
        for (nint i = 0, n = Get(lista, 7); i < n; i++)                                 // get_Size
        {
            var r = Get(lista, 6, i); var k = Get(r, 11);                               // GetAt, get_Kind (1 Wi-Fi, 3 Bluetooth)
            int j = k == 1 ? 0 : k == 3 ? 1 : -1;
            if (j >= 0 && novos[j] == 0) novos[j] = r; else Soltar(r);
        }
        Soltar(lista);
        for (int j = 0; j < 2; j++) { Soltar(radios[j]); radios[j] = novos[j]; }
    }
    public static int Radio(int j)                                                      // 1 ligado, 0 desligado, -1 não tem
    {
        if (j == 0 && leituras++ % 10 == 0) Radios();                                   // relista a cada ~30 s
        var s = Get(radios[j], 9);                                                      // get_State: 1 On, 2 Off, 3 Disabled
        return s < 0 ? -1 : s == 1 ? 1 : 0;
    }
    public static bool Radio(int j, bool ligar)
    {
        if (!acesso) { Esperar(Get(radioF, 9)); acesso = true; }                       // RequestAccessAsync (uma vez)
        return Esperar(Get(radios[j], 6, ligar ? 1 : 2)) == 1;                          // SetStateAsync → Allowed
    }

    // ---- Hotspot móvel: NetworkOperatorTetheringManager da conexão com a internet ----
    static nint netF, tetF, tet;
    public static int Hotspot()
    {
        if (netF == 0) netF = Fabrica("Windows.Networking.Connectivity.NetworkInformation", "5074f851-950d-4165-9c15-365619481eea");
        if (tetF == 0) tetF = Fabrica("Windows.Networking.NetworkOperators.NetworkOperatorTetheringManager", "5b235412-35f0-49e7-9b08-16d278fbaa42");
        Soltar(tet); tet = -1;
        var perfil = Get(netF, 7);                                                      // GetInternetConnectionProfile
        if (perfil > 0 && Get(tetF, 6, perfil) == 0) tet = Get(tetF, 7, perfil);        // capacidade Enabled → CreateFromConnectionProfile
        Soltar(perfil);
        var s = Get(tet, 8);                                                            // estado: 1 On, 2 Off, 3 em transição
        return s == 1 || s == 3 ? 1 : s == 2 ? 0 : -1;
    }
    public static bool Hotspot(bool ligar)
    {
        var res = Esperar(Get(tet, ligar ? 11 : 12));                                   // Start/StopTetheringAsync
        bool ok = Get(res, 6) == 0; Soltar(res); return ok;                             // Status == Success
    }

    // ---- Modo avião: RadioManagementAPI / IRadioManager (não documentado) ----
    static nint rm;
    public static int Aviao()                                                           // 1 ligado, 0 desligado, -1 sem suporte
    {
        if (rm == 0 && CoCreateInstance(new Guid("581333F6-28DB-41BE-BC7A-FF201F12F3F6"), 0, 4, new Guid("DB3AFBFB-08E6-46C6-AA70-BF9A34C30AB7"), out rm) < 0) rm = -1;
        int radiosLigados = 0, b = 0, motivo = 0;
        if (rm <= 0) return -1;
        if (((delegate* unmanaged<nint, int*, int*, int*, int>)F(rm, 5))(rm, &radiosLigados, &b, &motivo) < 0) { Soltar(rm); rm = 0; return -1; }  // GetSystemRadioState
        return radiosLigados == 0 ? 1 : 0;
    }
    public static bool Aviao(bool ligar) => rm > 0 && ((delegate* unmanaged<nint, int, int>)F(rm, 6))(rm, ligar ? 0 : 1) >= 0;   // SetSystemRadioState(rádios ligados?)
}

static class ControlesUi
{
    public static Color Contraste(Color c) => c.GetBrightness() > 0.8f ? Color.FromArgb(28, 28, 30) : Color.White;
    // círculo com o ícone no meio do tile (estilo lumabar)
    public static void Bola(Ctx c, RectangleF r, string glifo, Color? fundo = null, Color? cor = null, float d = 30)
    {
        var q = new RectangleF(r.X + (r.Width - d) / 2, r.Y + (r.Height - d) / 2, d, d);
        c.Circulo(q, fundo ?? Color.FromArgb(22, c.T.Texto)); c.Icone(glifo, q, d / 2, cor);
    }
    // barra grossa (brilho, volume): trilho arredondado e preenchimento com a ponta reta
    public static void Barra(Ctx c, RectangleF b, float frac, Color cor)
    {
        float w = b.Width * Math.Clamp(frac, 0, 1), h = b.Height;
        c.Ret(b, Color.FromArgb(40, c.T.Texto), h / 2);
        if (w < 0.5f) return;
        c.Ret(b with { Width = Math.Max(w, h) }, cor, h / 2);
        if (w > h / 2 && w < b.Width - h / 2) c.Ret(new RectangleF(b.X + w - h / 2, b.Y, h / 2, h), cor);
    }
}

// Wi-Fi e Bluetooth em pílulas (a seta abre o card), hotspot e modo avião redondos (azul = ligado). Clique direito abre as Configurações.
class AtalhosRapidos : Widget
{
    public override string Id => "atalhos";
    public override string Nome => "Atalhos rápidos";
    public override string Categoria => Cat.Sistema;
    public override string Descricao => "Wi-Fi, Bluetooth, hotspot e modo avião num clique.";
    public override bool RealceProprio => true;
    public override float Largura => 200;
    public override SizeF Painel => new(240, 160);
    static readonly (string g, string nome, string cfg)[] B = [("", "Wi-Fi", "ms-settings:network-wifi"), ("", "Bluetooth", "ms-settings:bluetooth"),
        ("", "Hotspot móvel", "ms-settings:network-mobilehotspot"), ("", "Modo avião", "ms-settings:network-airplanemode")];
    readonly int[] est = [-2, -2, -2, -2];                    // -2 carregando, -1 indisponível, 0 desligado, 1 ligado
    readonly object trava = new(); int n;

    public override void Tick()
    {
        if (n++ % 3 == 0) Task.Run(() => { if (Monitor.TryEnter(trava)) try { Ler(); } finally { Monitor.Exit(trava); } });
    }
    void Ler() { est[0] = ControlesRT.Radio(0); est[1] = ControlesRT.Radio(1); est[2] = ControlesRT.Hotspot(); est[3] = ControlesRT.Aviao(); }

    void Alternar(int i)
    {
        int e = est[i]; if (e < 0) { W.Abrir(B[i].cfg); return; }
        est[i] = 1 - e;                                         // resposta imediata; a leitura logo depois confirma
        Task.Run(() =>
        {
            lock (trava)
            {
                bool ok = i switch { 0 or 1 => ControlesRT.Radio(i, e == 0), 2 => ControlesRT.Hotspot(e == 0), _ => ControlesRT.Aviao(e == 0) };
                if (!ok) W.Abrir(B[i].cfg);
                Ler();
            }
        });
    }

    static string Estado(int e) => e switch { 1 => "Ligado", 0 => "Desligado", -1 => "Indisponível", _ => "…" };

    public override void Desenhar(Ctx c, RectangleF r)
    {
        float x = r.X + 6;
        for (int i = 0; i < 4; i++)
        {
            int e = est[i]; bool pilula = i < 2;
            var q = new RectangleF(x, r.Y + 7, pilula ? 58 : 30, 30); x += q.Width + 4;
            var bt = pilula ? q with { Width = 29 } : q;                       // metade esquerda liga/desliga; a seta (não consumida) abre o card
            var cor = e == 1 ? c.T.Destaque : e == -1 ? Color.FromArgb(110, c.T.Texto2) : c.T.Texto;
            c.Ret(q, e == 1 ? Color.FromArgb(50, c.T.Destaque) : Color.FromArgb(c.Sobre(q) ? 40 : 22, c.T.Texto), 15);
            if (e == 1) c.Borda(q, c.T.Destaque, 15, 1.3f);
            c.Icone(B[i].g, bt, 14, cor);
            if (pilula) { c.Ret(new RectangleF(q.X + 29, q.Y + 9, 1, 12), Color.FromArgb(70, cor)); c.Icone("", q with { X = q.X + 29, Width = 29 }, 11, cor); }
            if (c.Sobre(q)) c.Dica = c.Sobre(bt) ? B[i].nome + ": " + Estado(e).ToLower() + (e == -1 ? " (clique abre as Configurações)" : "") : "Mais de " + B[i].nome;
            if (c.Clicou(q, MouseButtons.Right)) W.Abrir(B[i].cfg);
            else if (c.Clicou(bt)) Alternar(i);
        }
    }

    // card: uma linha por atalho (clique liga/desliga; a engrenagem abre as Configurações)
    public override void DesenharPainel(Ctx c, RectangleF r)
    {
        for (int i = 0; i < 4; i++)
        {
            int e = est[i]; var l = new RectangleF(r.X, r.Y + i * 40, r.Width, 40); var g = new RectangleF(l.Right - 34, l.Y + 6, 28, 28);
            if (c.Botao(g, "Abrir nas Configurações", 14)) W.Abrir(B[i].cfg);
            if (c.Botao(l with { Width = l.Width - 38 }, null, 10)) Alternar(i);
            ControlesUi.Bola(c, l with { Width = 38 }, B[i].g, e == 1 ? c.T.Destaque : null, e == 1 ? ControlesUi.Contraste(c.T.Destaque) : e == -1 ? c.T.Texto2 : null);
            c.Texto(B[i].nome, new RectangleF(l.X + 44, l.Y + 4, l.Width - 82, 17), 13, null, P.Semi, Al.Ini);
            c.Texto(Estado(e), new RectangleF(l.X + 44, l.Y + 21, l.Width - 82, 15), 11.5f, c.T.Texto2, h: Al.Ini);
            c.Icone("", g, 13, c.T.Texto2);
        }
    }
}

// Brilho por DDC/CI (monitores externos), um controle por tela; notebook via PowerShell/WMI fora do processo.
class BrilhoTela : Widget
{
    public override string Id => "brilho";
    public override string Nome => "Brilho";
    public override string Categoria => Cat.Sistema;
    public override string Descricao => "Controle deslizante do brilho da tela; a roda do mouse também ajusta.";
    public override float Largura => 170;
    public override SizeF Painel => new(280, telas.Count == 0 ? 40 : 46 + 30 * telas.Count);
    public override string Dica => estado > 0 ? $"Brilho: {Media}% (role para ajustar)" : Nome;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct Fisico { public nint H; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Nome; }
    delegate bool MonProc(nint hm, nint dc, nint r, nint d);
    [DllImport("user32")] static extern bool EnumDisplayMonitors(nint dc, nint clip, MonProc f, nint d);
    [DllImport("dxva2")] static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(nint hm, out uint n);
    [DllImport("dxva2")] static extern bool GetPhysicalMonitorsFromHMONITOR(nint hm, uint n, [Out] Fisico[] a);
    [DllImport("dxva2")] static extern bool DestroyPhysicalMonitor(nint h);
    [DllImport("dxva2")] static extern bool GetMonitorBrightness(nint h, out uint min, out uint cur, out uint max);
    [DllImport("dxva2")] static extern bool SetMonitorBrightness(nint h, uint v);

    class Tela { public nint H; public uint Min, Max; public int Pct, Feito; }   // H = 0: tela do notebook (WMI)
    List<Tela> telas = [];
    int estado = -1, aplicando, n; bool notebook, lendo;       // estado: -1 carregando, -2 sem suporte, 1 ok
    readonly object trava = new();
    int Media => telas.Count == 0 ? 0 : (int)telas.Average(t => t.Pct);

    public override void Tick()
    {
        if (n++ % (estado == 1 && !notebook ? 60 : 300) != 0 || lendo) return;   // DDC a cada 1 min; PowerShell a cada 5 min
        lendo = true; Task.Run(() => { try { lock (trava) Ler(); } finally { lendo = false; } });
    }

    static bool Tentar(Func<bool> f) { for (int i = 0; i < 3; i++, Thread.Sleep(60)) if (f()) return true; return false; }   // DDC/CI às vezes recusa de primeira

    void Ler()
    {
        foreach (var t in telas) if (t.H != 0) DestroyPhysicalMonitor(t.H);
        var l = new List<Tela>();
        EnumDisplayMonitors(0, 0, (hm, _, _, _) =>
        {
            if (!GetNumberOfPhysicalMonitorsFromHMONITOR(hm, out var k) || k == 0) return true;
            var a = new Fisico[k];
            if (GetPhysicalMonitorsFromHMONITOR(hm, k, a))
                foreach (var f in a)
                {
                    uint mi = 0, cu = 0, ma = 0;
                    if (Tentar(() => GetMonitorBrightness(f.H, out mi, out cu, out ma)) && ma > mi) { int p = (int)((cu - mi) * 100 / (ma - mi)); l.Add(new() { H = f.H, Min = mi, Max = ma, Pct = p, Feito = p }); }
                    else DestroyPhysicalMonitor(f.H);
                }
            return true;
        }, 0);
        int v = 0;
        notebook = l.Count == 0 && int.TryParse(Ps("(Get-WmiObject -Namespace root/wmi -Class WmiMonitorBrightness -EA 0 | Select -First 1).CurrentBrightness"), out v);
        if (notebook) l.Add(new() { Max = 100, Pct = v, Feito = v });
        telas = l; estado = l.Count > 0 ? 1 : -2;
    }

    static string Ps(string cmd)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo("powershell", $"-NoProfile -NonInteractive -Command \"{cmd}\"") { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true });
            var s = p.StandardOutput.ReadToEnd(); p.WaitForExit(5000); return s.Trim();
        }
        catch { return ""; }
    }

    void Mudar(Tela t, int v)
    {
        v = Math.Clamp(v, 0, 100); if (v == t.Pct) return;
        t.Pct = v;
        if (Interlocked.Exchange(ref aplicando, 1) == 0) Task.Run(Aplicar);
    }
    void Aplicar()                                              // aplica só o último valor de cada tela (chamadas DDC são lentas)
    {
        bool pendente;
        do
        {
            lock (trava)
                foreach (var t in telas)
                    while (t.Feito != t.Pct)
                    {
                        int v = t.Feito = t.Pct;
                        if (t.H == 0) Ps($"(Get-WmiObject -Namespace root/wmi -Class WmiMonitorBrightnessMethods -EA 0).WmiSetBrightness(1,{v})");
                        else Tentar(() => SetMonitorBrightness(t.H, (uint)(t.Min + (t.Max - t.Min) * v / 100)));
                    }
            Volatile.Write(ref aplicando, 0);
            pendente = telas.Exists(t => t.Feito != t.Pct);
        } while (pendente && Interlocked.Exchange(ref aplicando, 1) == 0);
    }

    public override void Desenhar(Ctx c, RectangleF r)
    {
        float d = c.Roda(r); if (d != 0) foreach (var t in telas) Mudar(t, t.Pct + (int)(d * 5));
        var h = new RectangleF(r.X + 9, r.Y + 3, r.Width - 18, 18);                // "☀ Brilho" à esquerda, % à direita
        c.Icone("", h with { Width = 14 }, 12.5f, c.T.Texto2);
        c.Texto("Brilho", h with { X = h.X + 19 }, 12, null, P.Negrito, Al.Ini);
        c.Texto(estado == -2 ? "sem suporte" : estado > 0 ? Media + "%" : "—", h, 12, c.T.Texto2, P.Semi, Al.Fim);
        ControlesUi.Barra(c, new RectangleF(r.X + 9, r.Y + 22, r.Width - 18, 15), estado > 0 ? Media / 100f : 0, Color.White);
    }

    public override void DesenharPainel(Ctx c, RectangleF r)
    {
        c.Texto("Brilho", new RectangleF(r.X, r.Y, r.Width, 18), 13, null, P.Semi, Al.Ini);
        c.Texto(estado == -2 ? "Nenhuma tela respondeu (DDC/CI desligado?)" : estado == -1 ? "Procurando telas…" : notebook ? "Tela do notebook" : "Monitores por DDC/CI",
            new RectangleF(r.X, r.Y + 19, r.Width, 16), 11.5f, c.T.Texto2, h: Al.Ini);
        var l = telas;
        for (int i = 0; i < l.Count; i++)
        {
            var t = l[i]; var row = new RectangleF(r.X, r.Y + 44 + i * 30, r.Width, 30);
            c.Texto(notebook ? "Tela" : $"Tela {i + 1}", row with { Width = 52 }, 12, c.T.Texto2, h: Al.Ini);
            var b = new RectangleF(row.X + 54, row.Y + 12, row.Width - 104, 6);
            c.Texto(t.Pct + "%", new RectangleF(b.Right + 8, row.Y, row.Right - b.Right - 8, row.Height), 13.5f, null, P.Semi, Al.Fim);
            var zona = RectangleF.Inflate(b, 8, 12);
            if (c.Sobre(zona) && (Control.MouseButtons == MouseButtons.Left || c.Clicou(zona))) Mudar(t, (int)Math.Round((c.Mouse.X - b.X) / b.Width * 100));
            float d = c.Roda(row); if (d != 0) Mudar(t, t.Pct + (int)(d * 5));
            c.Barra(b, t.Pct / 100f);
            var k = new RectangleF(b.X + b.Width * t.Pct / 100f - 8, b.Y - 5, 16, 16);
            c.Circulo(k, Color.White); c.Borda(k, Color.FromArgb(50, 0, 0, 0), 8);
        }
    }
}

// Alterna o Windows entre claro e escuro.
class TemaClaroEscuro : Widget
{
    public override string Id => "tema_windows";
    public override string Nome => "Tema claro/escuro";
    public override string Categoria => Cat.Sistema;
    public override string Descricao => "Alterna o Windows entre o tema claro e o escuro.";
    public override float Largura => 50;
    public override string Dica => escuro ? "Windows no tema escuro — clique para o claro" : "Windows no tema claro — clique para o escuro";
    const string K = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    bool escuro;

    public override void Tick() => escuro = Registry.GetValue(@"HKEY_CURRENT_USER\" + K, "AppsUseLightTheme", 1) is 0;
    public override void Desenhar(Ctx c, RectangleF r)                         // pílula sol/lua com a bolinha no tema atual
    {
        var p = new RectangleF(r.X + (r.Width - 40) / 2, r.Y + 11, 40, 22); var sol = p with { Width = 20 }; var lua = sol with { X = p.Right - 20 };
        c.Ret(p, Color.FromArgb(22, c.T.Texto), 11);
        c.Circulo(RectangleF.Inflate(escuro ? lua : sol, -1.5f, -1.5f), Color.FromArgb(60, c.T.Texto));
        c.Icone("", sol, 11, escuro ? c.T.Texto2 : c.T.Texto);
        c.Icone("", lua, 10.5f, escuro ? c.T.Texto : c.T.Texto2);
    }
    public override void Acao()
    {
        escuro = !escuro; int v = escuro ? 0 : 1;
        using (var k = Registry.CurrentUser.CreateSubKey(K)) { k.SetValue("AppsUseLightTheme", v); k.SetValue("SystemUsesLightTheme", v); }
        Task.Run(() =>                                           // avisa todas as janelas (WM_SETTINGCHANGE "ImmersiveColorSet")
        {
            var s = Marshal.StringToHGlobalUni("ImmersiveColorSet");
            W.SendMessageTimeout(0xFFFF, 0x1A, 0, s, 2, 1000, out _); Marshal.FreeHGlobal(s);
        });
    }
}

// Não perturbe pelo estado WNF de "quiet hours" (não documentado).
unsafe class NaoPerturbe : Widget
{
    public override string Id => "nao_perturbe";
    public override string Nome => "Não perturbe";
    public override string Categoria => Cat.Sistema;
    public override string Descricao => "Silencia as notificações do Windows num clique.";
    public override float Largura => 44;
    public override string Dica => estado < 0 ? "Não perturbe (clique abre as Configurações)" : estado > 0 ? "Não perturbe ligado — clique para desligar" : "Não perturbe desligado — clique para ligar";

    [DllImport("ntdll")] static extern int NtQueryWnfStateData(ulong* nome, nint tipo, nint escopo, uint* carimbo, void* buf, uint* tam);
    [DllImport("ntdll")] static extern int NtUpdateWnfStateData(ulong* nome, void* buf, uint tam, nint tipo, nint escopo, uint carimbo, int checar);
    const ulong WNF_SHEL_QUIETHOURS_ACTIVE_PROFILE_CHANGED = 0x0D83063EA3BF1C75;   // 0 desligado, 1 só prioridade, 2 só alarmes
    int estado = -1;

    static int Ler() { ulong n = WNF_SHEL_QUIETHOURS_ACTIVE_PROFILE_CHANGED; uint c, t = 16; var b = stackalloc uint[4]; return NtQueryWnfStateData(&n, 0, 0, &c, b, &t) < 0 || t < 4 ? -1 : (int)b[0]; }
    static bool Gravar(uint v) { ulong n = WNF_SHEL_QUIETHOURS_ACTIVE_PROFILE_CHANGED; return NtUpdateWnfStateData(&n, &v, 4, 0, 0, 0, 0) >= 0; }

    public override void Tick() => estado = Ler();
    public override void Desenhar(Ctx c, RectangleF r) =>                      // lua no círculo; azul = ligado
        ControlesUi.Bola(c, r, "", estado > 0 ? c.T.Destaque : null, estado > 0 ? ControlesUi.Contraste(c.T.Destaque) : c.T.Texto2);
    public override void Acao()
    {
        if (estado < 0 || !Gravar(estado > 0 ? 0u : 1u)) W.Abrir("ms-settings:notifications");
        estado = Ler();
    }
}

// Tiles quadrados de um clique: o ícone num círculo.
abstract class ControlesBotao : Widget
{
    protected abstract string Glifo { get; }
    public override string Categoria => Cat.Sistema;
    public override float Largura => 44;
    public override void Desenhar(Ctx c, RectangleF r) => ControlesUi.Bola(c, r, Glifo);
}
class CentralNotificacoes : ControlesBotao
{
    public override string Id => "notificacoes";
    public override string Nome => "Notificações";
    public override string Descricao => "Abre a Central de Notificações.";
    protected override string Glifo => "";
    public override void Acao() => W.Tecla(0x5B, 0x4E);       // Win+N
}
class MostrarAreaTrabalho : ControlesBotao
{
    public override string Id => "area_de_trabalho";
    public override string Nome => "Mostrar área de trabalho";
    public override string Descricao => "Esconde todas as janelas e traz de volta.";
    protected override string Glifo => "";
    public override void Acao() => W.Tecla(0x5B, 0x44);       // Win+D
}
class TecladoVirtual : ControlesBotao
{
    public override string Id => "teclado";
    public override string Nome => "Teclado";
    public override string Descricao => "Abre o teclado virtual.";
    protected override string Glifo => "";
    public override void Acao() => W.Abrir("osk.exe");
}
// Mantém o PC e a tela acordados enquanto ligado.
class ManterAcordado : ControlesBotao
{
    public override string Id => "manter_acordado";
    public override string Nome => "Manter acordado";
    public override string Descricao => "Impede o PC e a tela de dormirem enquanto ligado.";
    protected override string Glifo => "";
    [System.Runtime.InteropServices.DllImport("kernel32")] static extern uint SetThreadExecutionState(uint f);
    static bool ligado;
    public override string Dica => "Manter acordado: " + (ligado ? "ligado" : "desligado");
    public override void Desenhar(Ctx c, RectangleF r) => ControlesUi.Bola(c, r, Glifo, ligado ? c.T.Destaque : null, ligado ? ControlesUi.Contraste(c.T.Destaque) : null);
    public override void Acao() { ligado = !ligado; SetThreadExecutionState(ligado ? 0x80000003u : 0x80000000u); }   // contínuo + sistema + tela
}
// O mesmo que "Exibir > Mostrar ícones da área de trabalho" do Windows.
class IconesAreaTrabalho : ControlesBotao
{
    public override string Id => "icones_area";
    public override string Nome => "Ícones da área de trabalho";
    public override string Descricao => "Mostra ou esconde os ícones da área de trabalho.";
    protected override string Glifo => "";
    public override void Acao()
    {
        nint v = 0;
        W.EnumWindows((h, _) => (v = W.FindWindowEx(h, 0, "SHELLDLL_DefView", null)) == 0, 0);
        if (v != 0) W.PostMessage(v, 0x111, 0x7402, 0);             // WM_COMMAND do Explorador que alterna os ícones
    }
}
// Três círculos coloridos: tela inteira (Win+PrtScn), região (Ferramenta de Captura) e janela ativa (Alt+PrtScn).
class CapturaTela : Widget
{
    public override string Id => "captura";
    public override string Nome => "Captura de tela";
    public override string Categoria => Cat.Sistema;
    public override string Descricao => "Captura a tela, uma janela ou uma região.";
    public override float Largura => 106;
    public override bool RealceProprio => true;
    static readonly (string g, Color cor, string dica)[] B = [("", Ctx.Azul, "Tela inteira (como Win+PrtScn)"), ("", Ctx.Verde, "Região (Ferramenta de Captura)"),
        ("", Ctx.Roxo, "Janela ativa (como Alt+PrtScn)")];
    public override void Desenhar(Ctx c, RectangleF r)
    {
        for (int i = 0; i < 3; i++)
        {
            var q = new RectangleF(r.X + 8 + i * 32, r.Y + 9, 26, 26);
            c.Circulo(q, Color.FromArgb(c.Sobre(q) ? 90 : 55, B[i].cor)); c.Icone(B[i].g, q, 13, B[i].cor);
            if (c.Sobre(q)) c.Dica = B[i].dica;
            if (c.Clicou(q)) { if (i == 1) W.Abrir("ms-screenclip:"); else W.Tecla(i == 0 ? (byte)0x5B : (byte)0x12, 0x2C); }
        }
    }
}

// Layout de teclado da janela em primeiro plano; o clique troca para o próximo.
class IdiomaTeclado : Widget
{
    public override string Id => "idioma";
    public override string Nome => "Idioma";
    public override string Categoria => Cat.Sistema;
    public override string Descricao => "O layout do teclado atual; o clique troca para o próximo.";
    public override float Largura => 44;
    public override string Dica => nome == "" ? Nome : nome + " — clique para trocar";
    int lang; string sigla = "—", nome = "";

    public override void Tick()
    {
        int l = (int)(W.GetKeyboardLayout(W.GetWindowThreadProcessId(W.GetForegroundWindow(), out _)) & 0xFFFF);
        if (l == lang || l == 0) return;
        lang = l;
        try { var ci = CultureInfo.GetCultureInfo(l); sigla = ci.ThreeLetterISOLanguageName.ToUpperInvariant(); nome = ci.DisplayName; }   // "POR", "ENG"
        catch { sigla = l.ToString("X4"); nome = ""; }
    }
    public override void Desenhar(Ctx c, RectangleF r) => c.Texto(sigla, r, 13.5f, null, P.Negrito);
    public override void Acao() { W.PostMessage(W.GetForegroundWindow(), 0x50, 0, 1); lang = 0; }   // WM_INPUTLANGCHANGEREQUEST, HKL_NEXT
}
