using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

// ===================== Auxiliares dos widgets de sistema =====================

// Formatação e pedaços de desenho repetidos.
static class SistemaUtil
{
    static readonly string[] unid = ["B", "KB", "MB", "GB", "TB"];
    public static string Bytes(double b)
    {
        int i = 0; while (b >= 1000 && i < 4) { b /= 1024; i++; }
        return (i > 0 && b < 10 ? b.ToString("0.0") : b.ToString("0")) + " " + unid[i];
    }
    public static string Pct(float f) => f < 0 || float.IsNaN(f) ? "—" : $"{f * 100:0}%";
    public static Color Carga(float f) => f < 0.6f ? Ctx.Verde : f < 0.85f ? Ctx.Laranja : Ctx.Vermelho;

    // valor grande com rótulo embaixo (padrão dos tiles)
    public static void Valor(Ctx c, RectangleF r, string valor, string rotulo, float tam = 16)
    {
        c.Texto(valor, new RectangleF(r.X, r.Y + 3, r.Width, 22), tam, null, P.Semi, Al.Ini);
        c.Texto(rotulo, new RectangleF(r.X, r.Y + 24, r.Width, 17), 11.5f, c.T.Texto2, h: Al.Ini);   // altura ≥ linha, senão o "…" some
    }
    // anel de carga com ícone no meio, valor e rótulo ao lado (cpu, ram)
    public static void Anel(Ctx c, RectangleF r, float f, string glifo, string rotulo)
    {
        var a = new RectangleF(r.X + 4, r.Y + 5, 34, 34);
        c.Anel(a, f, Carga(f), 3.5f);
        c.Icone(glifo, a, 14, c.T.Texto2);
        Valor(c, new RectangleF(a.Right + 8, r.Y, r.Right - a.Right - 8, r.Height), Pct(f), rotulo);
    }
    public static void Arco(Ctx c, RectangleF r, float ini, float varre, Color cor, float esp)
    {
        if (varre < 0.5f) return;
        using var p = new Pen(cor, esp) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        c.G.DrawArc(p, r, ini, varre);
    }
    public static void Titulo(Ctx c, RectangleF r, string t, string v = null, Color? cor = null)
    {
        c.Texto(t, new RectangleF(r.X, r.Y, r.Width, 22), 15, null, P.Semi, Al.Ini);
        c.Texto(v, new RectangleF(r.X, r.Y, r.Width, 22), 15, cor, P.Semi, Al.Fim);
    }
    // três primeiros, compactos (topcpu, topram)
    public static void Top(Ctx c, RectangleF r, (string nome, double v)[] l, Func<double, string> fmt)
    {
        if (l.Length == 0) { c.Texto("Medindo…", r, 11.5f, c.T.Texto2); return; }
        for (int i = 0; i < Math.Min(3, l.Length); i++)
        {
            var q = new RectangleF(r.X + 8, r.Y + 1.5f + i * 13, r.Width - 16, 15);
            c.Texto(l[i].nome, q with { Width = q.Width - 48 }, 11, null, h: Al.Ini);
            c.Texto(fmt(l[i].v), q, 11, c.T.Texto2, P.Semi, Al.Fim);
        }
    }
    // cinco primeiros no card
    public static void Lista(Ctx c, RectangleF r, string titulo, (string nome, double v)[] l, Func<double, string> fmt)
    {
        c.Texto(titulo, new RectangleF(r.X, r.Y, r.Width, 16), 11.5f, c.T.Texto2, P.Semi, Al.Ini);
        if (l.Length == 0) c.Texto("Medindo…", new RectangleF(r.X, r.Y + 20, r.Width, 22), 13, c.T.Texto2, h: Al.Ini);
        for (int i = 0; i < l.Length; i++)
        {
            var q = new RectangleF(r.X, r.Y + 20 + i * 22, r.Width, 22);
            c.Texto(l[i].nome, q with { Width = q.Width - 76 }, 13, null, h: Al.Ini);
            c.Texto(fmt(l[i].v), q, 13, null, P.Semi, Al.Fim);
        }
    }
    public static bool Botao(Ctx c, RectangleF r, string glifo, string texto, bool ativo = true)
    {
        c.Ret(r, Color.FromArgb(ativo ? 24 : 10, c.T.Texto), 10);
        bool k = c.Botao(r, null, 10);
        var cor = ativo ? c.T.Texto : c.T.Texto2;
        float w = 22 + c.Medir(texto, 13).Width, x = r.X + (r.Width - w) / 2;
        c.Icone(glifo, new RectangleF(x, r.Y, 16, r.Height), 14, cor);
        c.Texto(texto, new RectangleF(x + 22, r.Y, r.Right - x - 22, r.Height), 13, cor, h: Al.Ini);
        return k && ativo;
    }
}

// Carga total de CPU (GetSystemTimes) e memória (GlobalMemoryStatusEx), lida no máximo 1×/s.
static class SistemaCarga
{
    public static float Cpu = -1, Ram = -1; public static ulong Usado, Total;
    static long ocioso0, total0, quando;
    public static void Atualizar()
    {
        if (Environment.TickCount64 - quando < 900) return;
        quando = Environment.TickCount64;
        if (W.GetSystemTimes(out long o, out long k, out long u))
        {
            long t = k + u;                                                        // o tempo de kernel já inclui o ocioso
            if (total0 > 0 && t > total0) Cpu = Math.Clamp(1 - (float)(o - ocioso0) / (t - total0), 0, 1);
            ocioso0 = o; total0 = t;
        }
        var m = new W.MEMSTATUS { len = 64 };
        if (W.GlobalMemoryStatusEx(ref m)) { Total = m.total; Usado = m.total - m.livre; Ram = (float)Usado / Total; }
    }
}

// Instantâneo dos processos (NtQuerySystemInformation, 1×/s, fora da interface) compartilhado por cpu, ram, topcpu e topram.
// Soma por app (nome amigável do exe), CPU em % do total e memória privada (working set privado, como o Gerenciador de Tarefas).
static unsafe class SistemaProcessos
{
    public static (string nome, double v)[] Cpu = [], Ram = [];
    record struct Proc(long Criado, long Tempo, string Nome);
    static Dictionary<long, Proc> procs = new(), novos = new();
    static readonly Dictionary<string, string> nomes = new(StringComparer.OrdinalIgnoreCase);
    static readonly Dictionary<string, (double cpu, long ram)> soma = new();
    static long antes, quando; static int ocupado;
    [DllImport("ntdll")] static extern int NtQuerySystemInformation(int classe, nint buf, int tam, out int precisa);

    public static void Atualizar()
    {
        if (Environment.TickCount64 - quando < 900 || Interlocked.Exchange(ref ocupado, 1) == 1) return;
        quando = Environment.TickCount64;
        Task.Run(() => { try { Ler(); } catch { } ocupado = 0; });
    }

    static void Ler()
    {
        int n = 1 << 19; nint b = 0;
        for (int i = 0; i < 4 && b == 0; i++)
        {
            b = Marshal.AllocHGlobal(n);
            if (NtQuerySystemInformation(5, b, n, out int r) != 0) { Marshal.FreeHGlobal(b); b = 0; n = Math.Max(n, r) + (1 << 16); }   // SystemProcessInformation
        }
        if (b == 0) return;
        long agora = Stopwatch.GetTimestamp(); bool primeira = antes == 0;
        double dt = (agora - antes) * 1e7 / Stopwatch.Frequency * Environment.ProcessorCount;   // 100 ns × núcleos
        soma.Clear();
        try
        {
            for (byte* p = (byte*)b; ; p += *(uint*)p)                              // SYSTEM_PROCESS_INFORMATION (x64)
            {
                long pid = *(long*)(p + 0x50), criado = *(long*)(p + 0x20), tempo = *(long*)(p + 0x28) + *(long*)(p + 0x30);
                if (pid != 0)
                {
                    if (!procs.TryGetValue(pid, out var pr) || pr.Criado != criado)
                        pr = new(criado, -1, Nome(new string((char*)*(nint*)(p + 0x40), 0, *(ushort*)(p + 0x38) / 2), pid));
                    if (pr.Nome != null)
                    {
                        var s = soma.GetValueOrDefault(pr.Nome);
                        soma[pr.Nome] = (s.cpu + (pr.Tempo >= 0 ? Math.Max(0, tempo - pr.Tempo) * 100 / dt : 0), s.ram + *(long*)(p + 0x08));
                    }
                    novos[pid] = pr with { Tempo = tempo };
                }
                if (*(uint*)p == 0) break;
            }
        }
        finally { Marshal.FreeHGlobal(b); }
        (procs, novos) = (novos, procs); novos.Clear(); antes = agora;
        if (!primeira) Cpu = soma.OrderByDescending(s => s.Value.cpu).Take(5).Select(s => (s.Key, Math.Min(100, s.Value.cpu))).ToArray();
        Ram = soma.OrderByDescending(s => s.Value.ram).Take(5).Select(s => (s.Key, (double)s.Value.ram)).ToArray();
    }

    // Descrição do exe (com cache); sem descrição, o nome do exe. Pseudoprocessos do kernel (sem ".exe") ficam de fora.
    static string Nome(string exe, long pid)
    {
        if (nomes.TryGetValue(exe, out var n)) return n;
        if (!exe.Contains('.')) return nomes[exe] = null;
        try { var c = W.Caminho((uint)pid); if (c == "") c = Path.Combine(Environment.SystemDirectory, exe); if (File.Exists(c)) n = FileVersionInfo.GetVersionInfo(c).FileDescription?.Trim(); } catch { }
        return nomes[exe] = string.IsNullOrEmpty(n) ? Path.GetFileNameWithoutExtension(exe) : n;
    }
}

// Estado da bateria (SystemInformation.PowerStatus).
static class SistemaBateria
{
    public static bool Tem, Carregando, Tomada; public static float Nivel; public static int Restante;
    static SistemaBateria() => Ler();
    public static void Ler()
    {
        var s = SystemInformation.PowerStatus;
        Tem = (s.BatteryChargeStatus & BatteryChargeStatus.NoSystemBattery) == 0;
        Carregando = Tem && (s.BatteryChargeStatus & BatteryChargeStatus.Charging) != 0;
        Tomada = s.PowerLineStatus == PowerLineStatus.Online;
        Nivel = Math.Clamp(s.BatteryLifePercent, 0, 1); Restante = s.BatteryLifeRemaining;
    }
    public static string Pct => Tem ? $"{Nivel * 100:0}%" : "—";
    public static string Estado => !Tem ? "Sem bateria" : Carregando ? "Carregando" : Tomada ? "Na tomada"
        : Restante >= 3600 ? $"{Restante / 3600} h {Restante / 60 % 60:00} min" : Restante > 0 ? $"{Restante / 60} min" : "Na bateria";
    public static string Rodape => Tem ? "Bateria" : Tomada ? "Na tomada" : "";
    public static Color Cor => !Tem ? Color.Gray : Carregando || Nivel > 0.4f ? Ctx.Verde : Nivel > 0.2f ? Ctx.Laranja : Ctx.Vermelho;
}

// ===================== CPU e memória =====================

class CargaCpu : Widget
{
    public override string Id => "cpu";
    public override string Nome => "CPU";
    public override string Categoria => Cat.Sistema;
    public override string Descricao => "Carga do processador num anel que muda de cor.";
    public override float Largura => 90;
    public override SizeF Painel => new(300, 286);
    readonly List<float> hist = new();

    public override void Tick()
    {
        SistemaCarga.Atualizar(); SistemaProcessos.Atualizar();
        if (SistemaCarga.Cpu < 0) return;
        hist.Add(SistemaCarga.Cpu * 100); if (hist.Count > 60) hist.RemoveAt(0);
    }
    public override void Desenhar(Ctx c, RectangleF r) => SistemaUtil.Anel(c, r, SistemaCarga.Cpu, "\uE950", "CPU");
    public override void DesenharPainel(Ctx c, RectangleF r)
    {
        float v = SistemaCarga.Cpu;
        SistemaUtil.Titulo(c, r, "Processador", SistemaUtil.Pct(v), SistemaUtil.Carga(v));
        var g = new RectangleF(r.X, r.Y + 30, r.Width, 72); c.Card(g);
        c.Texto("Último minuto", new RectangleF(g.X + 10, g.Y + 6, 120, 14), 11, c.T.Texto2, h: Al.Ini);
        c.Grafico(new RectangleF(g.X + 8, g.Y + 24, g.Width - 16, g.Height - 30), hist, SistemaUtil.Carga(v), true, 0, 100);
        SistemaUtil.Lista(c, new RectangleF(r.X, r.Y + 114, r.Width, 130), "Apps que mais usam CPU", SistemaProcessos.Cpu, x => $"{x:0.0}%");
        if (SistemaUtil.Botao(c, new RectangleF(r.X, r.Bottom - 34, r.Width, 34), "\uE9D9", "Gerenciador de Tarefas")) W.Abrir("taskmgr");
    }
}

class MemoriaRam : Widget
{
    public override string Id => "ram";
    public override string Nome => "RAM";
    public override string Categoria => Cat.Sistema;
    public override string Descricao => "Memória em uso num anel; o card mostra os apps que mais usam.";
    public override float Largura => 90;
    public override SizeF Painel => new(300, 210);
    public override void Tick() { SistemaCarga.Atualizar(); SistemaProcessos.Atualizar(); }
    public override void Desenhar(Ctx c, RectangleF r) => SistemaUtil.Anel(c, r, SistemaCarga.Ram, "\uE964", "RAM");
    public override void DesenharPainel(Ctx c, RectangleF r)
    {
        float v = SistemaCarga.Ram;
        SistemaUtil.Titulo(c, r, "Memória", SistemaUtil.Pct(v), SistemaUtil.Carga(v));
        c.Texto(v < 0 ? "—" : $"{SistemaUtil.Bytes(SistemaCarga.Usado)} de {SistemaUtil.Bytes(SistemaCarga.Total)} em uso",
            new RectangleF(r.X, r.Y + 30, r.Width, 18), 12.5f, c.T.Texto2, h: Al.Ini);
        c.Barra(new RectangleF(r.X, r.Y + 54, r.Width, 8), v, SistemaUtil.Carga(v));
        SistemaUtil.Lista(c, new RectangleF(r.X, r.Y + 78, r.Width, 130), "Apps que mais usam memória", SistemaProcessos.Ram, x => SistemaUtil.Bytes(x));
    }
}

class TopCpu : Widget
{
    public override string Id => "topcpu";
    public override string Nome => "Top CPU";
    public override string Categoria => Cat.Sistema;
    public override string Descricao => "Os três apps que mais usam o processador agora.";
    public override float Largura => 150;
    public override string Dica => "Abrir o Gerenciador de Tarefas";
    public override void Tick() => SistemaProcessos.Atualizar();
    public override void Desenhar(Ctx c, RectangleF r) => SistemaUtil.Top(c, r, SistemaProcessos.Cpu, x => $"{x:0.0}%");
    public override void Acao() => W.Abrir("taskmgr");
}

class TopRam : Widget
{
    public override string Id => "topram";
    public override string Nome => "Top RAM";
    public override string Categoria => Cat.Sistema;
    public override string Descricao => "Os três apps que mais usam memória, somados como no Gerenciador de Tarefas.";
    public override float Largura => 150;
    public override string Dica => "Abrir o Gerenciador de Tarefas";
    public override void Tick() => SistemaProcessos.Atualizar();
    public override void Desenhar(Ctx c, RectangleF r) => SistemaUtil.Top(c, r, SistemaProcessos.Ram, x => SistemaUtil.Bytes(x));
    public override void Acao() => W.Abrir("taskmgr");
}

// ===================== Rede =====================

// Soma o tráfego das placas físicas conectadas (GetIfTable2), sem contar as camadas de filtro.
class RedeTrafego : Widget
{
    public override string Id => "rede";
    public override string Nome => "Rede";
    public override string Categoria => Cat.Sistema;
    public override string Descricao => "Velocidade de download e upload com gráfico ao vivo.";
    public override float Largura => 132;
    public override SizeF Painel => new(300, 196);
    readonly List<float> down = new(), up = new();
    readonly Dictionary<uint, (ulong i, ulong o)> ant = new();
    double totalIn, totalOut; float vIn = -1, vOut = -1; long t0;
    [DllImport("iphlpapi")] static extern int GetIfTable2(out nint t);
    [DllImport("iphlpapi")] static extern void FreeMibTable(nint t);

    public override unsafe void Tick()
    {
        if (GetIfTable2(out nint t) != 0) return;
        double di = 0, dO = 0;
        for (int k = 0, n = *(int*)t; k < n; k++)
        {
            byte* l = (byte*)t + 8 + k * 1352;                                      // MIB_IF_ROW2 (x64)
            if ((l[1152] & 3) != 1 || *(int*)(l + 1156) != 1) continue;            // placa física, não filtro, conectada
            ulong a = *(ulong*)(l + 1208), b = *(ulong*)(l + 1280);                // InOctets, OutOctets
            if (ant.TryGetValue(*(uint*)(l + 8), out var p)) { di += a >= p.i ? a - p.i : 0; dO += b >= p.o ? b - p.o : 0; }
            ant[*(uint*)(l + 8)] = (a, b);
        }
        FreeMibTable(t);
        long agora = Stopwatch.GetTimestamp();
        if (t0 != 0)
        {
            double s = (double)(agora - t0) / Stopwatch.Frequency;
            totalIn += di; totalOut += dO; vIn = (float)(di / s); vOut = (float)(dO / s);
            Guardar(down, vIn); Guardar(up, vOut);
        }
        t0 = agora;
    }
    static void Guardar(List<float> l, float v) { l.Add(v); if (l.Count > 60) l.RemoveAt(0); }

    public override void Desenhar(Ctx c, RectangleF r)
    {
        Linha(c, new RectangleF(r.X + 6, r.Y + 4, r.Width - 58, 18), "↓", vIn, Ctx.Azul);
        Linha(c, new RectangleF(r.X + 6, r.Y + 22, r.Width - 58, 18), "↑", vOut, Ctx.Roxo);
        Graficos(c, new RectangleF(r.Right - 48, r.Y + 9, 42, 26));
    }
    static void Linha(Ctx c, RectangleF q, string seta, float v, Color cor, float tam = 12.5f)
    {
        c.Texto(seta, q with { Width = 12 }, tam, cor, P.Semi);
        c.Texto(v < 0 ? "—" : SistemaUtil.Bytes(v) + "/s", new RectangleF(q.X + 14, q.Y, q.Width - 14, q.Height), tam, null, P.Semi, Al.Ini);
    }
    void Graficos(Ctx c, RectangleF g)
    {
        float max = Math.Max(8192, Math.Max(down.Count > 0 ? down.Max() : 0, up.Count > 0 ? up.Max() : 0));
        c.Grafico(g, down, Ctx.Azul, true, 0, max); c.Grafico(g, up, Ctx.Roxo, false, 0, max);
    }
    public override void DesenharPainel(Ctx c, RectangleF r)
    {
        SistemaUtil.Titulo(c, r, "Rede");
        float m = r.Width / 2;
        c.Texto("Download", new RectangleF(r.X, r.Y + 30, m, 16), 11.5f, c.T.Texto2, h: Al.Ini);
        c.Texto("Upload", new RectangleF(r.X + m, r.Y + 30, m, 16), 11.5f, c.T.Texto2, h: Al.Ini);
        Linha(c, new RectangleF(r.X, r.Y + 46, m, 22), "↓", vIn, Ctx.Azul, 16);
        Linha(c, new RectangleF(r.X + m, r.Y + 46, m, 22), "↑", vOut, Ctx.Roxo, 16);
        var g = new RectangleF(r.X, r.Y + 78, r.Width, 86); c.Card(g);
        Graficos(c, RectangleF.Inflate(g, -8, -10));
        var t = new RectangleF(r.X, r.Bottom - 18, r.Width, 18);
        c.Texto("Desde que abriu", t, 11.5f, c.T.Texto2, h: Al.Ini);
        c.Texto($"↓ {SistemaUtil.Bytes(totalIn)}    ↑ {SistemaUtil.Bytes(totalOut)}", t, 12.5f, null, P.Semi, Al.Fim);
    }
}

// ===================== Temperatura =====================

// Contador "\Thermal Zone Information(*)\Temperature" (zonas ACPI, sem admin). Pode não ser a temperatura do núcleo.
// Lido pela API Perflib V2 (advapi32), a mesma fonte do PDH: o pdh.dll sozinho custava ~6 MB de RAM privada.
class TemperaturaCpu : Widget
{
    public override string Id => "temperatura";
    public override string Nome => "Temperatura";
    public override string Categoria => Cat.Sistema;
    public override string Descricao => "Temperatura num medidor, com a carga de CPU e RAM ao lado.";
    public override float Largura => 116;
    nint h; bool semSensor; float graus = float.NaN; int ocupado;
    [DllImport("advapi32", CharSet = CharSet.Unicode)] static extern int PerfOpenQueryHandle(string maquina, out nint h);
    [DllImport("advapi32")] static extern unsafe int PerfAddCounters(nint h, byte* c, int tam);
    [DllImport("advapi32")] static extern unsafe int PerfQueryCounterData(nint h, byte* b, int tam, out int precisa);

    public override string Dica => !float.IsNaN(graus) ? $"Zona térmica do Windows: {graus:0} °C (pode não ser a temperatura real do núcleo)"
        : semSensor ? "Sem leitura: este PC não informa zonas térmicas ao Windows." : "Lendo a temperatura…";

    public override void Tick()
    {
        SistemaCarga.Atualizar();
        if (!semSensor && Interlocked.Exchange(ref ocupado, 1) == 0) Task.Run(() => { try { graus = Ler(); } catch { semSensor = true; } ocupado = 0; });
    }
    unsafe float Ler()
    {
        byte* b = stackalloc byte[2048];
        if (h == 0)
        {
            new Span<byte>(b, 48).Clear();                                         // PERF_COUNTER_IDENTIFIER + nome "*"
            *(Guid*)b = new("52bc5412-dac2-449c-8bc2-96443888fe6b");               // conjunto "Thermal Zone Information"
            *(int*)(b + 20) = 48; *(uint*)(b + 28) = 0xFFFFFFFF; *(char*)(b + 40) = '*';   // contador 0 = Temperature (K), todas as zonas
            if (PerfOpenQueryHandle(null, out h) != 0 || PerfAddCounters(h, b, 48) != 0 || *(int*)(b + 16) != 0) { semSensor = true; return float.NaN; }
        }
        if (PerfQueryCounterData(h, b, 2048, out _) != 0 || *(int*)(b + 48) != 0 || *(int*)(b + 52) != 4) return float.NaN;   // PERF_MULTIPLE_INSTANCES
        double k = 0; byte* p = b + 72;                                            // depois do PERF_DATA_HEADER, PERF_COUNTER_HEADER e PERF_MULTI_INSTANCES
        for (int i = 0, n = *(int*)(b + 68); i < n; i++) { p += *(int*)p; k = Math.Max(k, *(uint*)(p + 8)); p += *(int*)(p + 4); }   // instância: cabeçalho+nome, dado
        return k > 200 ? (float)(k - 273.15) : float.NaN;                          // Kelvin → °C
    }

    public override void Desenhar(Ctx c, RectangleF r)
    {
        var a = new RectangleF(r.X + 3, r.Y + 3, 38, 38); var arco = RectangleF.Inflate(a, -2, -2);
        bool ok = !float.IsNaN(graus);
        SistemaUtil.Arco(c, arco, 135, 270, Color.FromArgb(40, c.T.Texto), 3.5f);
        if (ok) SistemaUtil.Arco(c, arco, 135, Math.Max(1, 270 * Math.Clamp((graus - 20) / 80, 0, 1)), graus >= 80 ? Ctx.Vermelho : graus >= 60 ? Ctx.Laranja : Ctx.Verde, 3.5f);
        c.Texto(ok ? $"{graus:0}°" : "—", a with { Y = a.Y - 1 }, 13, null, P.Semi);
        c.Icone("\uE9CA", new RectangleF(a.X, a.Bottom - 11, a.Width, 10), 9, c.T.Texto2);
        float x = a.Right + 8, w = r.Right - x - 6;
        Par(c, new RectangleF(x, r.Y + 4.5f, w, 17), "CPU", SistemaCarga.Cpu);
        Par(c, new RectangleF(x, r.Y + 22.5f, w, 17), "RAM", SistemaCarga.Ram);
    }
    static void Par(Ctx c, RectangleF q, string rotulo, float v)
    {
        c.Texto(rotulo, q, 11, c.T.Texto2, h: Al.Ini);
        c.Texto(SistemaUtil.Pct(v), q, 12.5f, null, P.Semi, Al.Fim);
    }
}

// ===================== Bateria (cinco estilos) =====================

abstract class BateriaBase : Widget
{
    public override string Categoria => Cat.Sistema;
    public override string Dica => SistemaBateria.Tem ? $"Bateria em {SistemaBateria.Pct} · {SistemaBateria.Estado}" : "Este PC não tem bateria";
    public override void Tick() => SistemaBateria.Ler();
}

class BateriaNivel : BateriaBase
{
    public override string Id => "bateria";
    public override string Nome => "Bateria";
    public override string Descricao => "Nível da bateria num medidor que enche, com o estado de carga.";
    public override float Largura => 112;
    public override void Desenhar(Ctx c, RectangleF r)
    {
        var b = new RectangleF(r.X + 5, r.Y + 13, 32, 18); var cor = Color.FromArgb(SistemaBateria.Tem ? 170 : 70, c.T.Texto);
        c.Borda(b, cor, 5, 1.5f);
        c.Ret(new RectangleF(b.Right + 1.5f, b.Y + 5.5f, 2.5f, 7), cor, 1);
        var f = RectangleF.Inflate(b, -3, -3); f.Width *= SistemaBateria.Tem ? SistemaBateria.Nivel : 0;
        if (f.Width > 1) c.Ret(f, SistemaBateria.Cor, 2.5f);
        if (SistemaBateria.Carregando) c.Icone("\uE945", b, 12, c.T.Texto);
        SistemaUtil.Valor(c, new RectangleF(b.Right + 11, r.Y, r.Right - b.Right - 11, r.Height), SistemaBateria.Pct, SistemaBateria.Estado);
    }
}

class BateriaAnel : BateriaBase
{
    public override string Id => "bateria_anel";
    public override string Nome => "Bateria em anel";
    public override string Descricao => "Carga num anel em volta do número; uma faísca corre enquanto carrega.";
    public override float Largura => 126;
    System.Windows.Forms.Timer anim; Camada alvo; long visto;

    public override void Desenhar(Ctx c, RectangleF r)
    {
        var a = new RectangleF(r.X + 3, r.Y + 3, 38, 38); float n = SistemaBateria.Tem ? SistemaBateria.Nivel : 0;
        c.Anel(a, n, SistemaBateria.Cor, 3.5f);
        c.Texto(SistemaBateria.Tem ? $"{n * 100:0}" : "—", a, 13, null, P.Semi);
        if (SistemaBateria.Carregando)                                             // faísca percorre a parte cheia do anel
        {
            double ang = (-90 + 360 * n * (Environment.TickCount64 % 1500 / 1500.0)) * Math.PI / 180;
            float x = a.X + 19 + 17.25f * (float)Math.Cos(ang), y = a.Y + 19 + 17.25f * (float)Math.Sin(ang);
            c.Circulo(new RectangleF(x - 4, y - 4, 8, 8), Color.FromArgb(130, Ctx.Amarelo));
            c.Circulo(new RectangleF(x - 2, y - 2, 4, 4), Color.White);
            Animar(c);
        }
        SistemaUtil.Valor(c, new RectangleF(a.Right + 8, r.Y, r.Right - a.Right - 8, r.Height), SistemaBateria.Estado, SistemaBateria.Rodape, 13);
    }
    void Animar(Ctx c)                                                             // 10 fps, só enquanto carrega e está à vista
    {
        visto = Environment.TickCount64; if (c.J == null) return; alvo = c.J;
        if (anim == null)
        {
            anim = new() { Interval = 100 };
            anim.Tick += (_, _) => { if (SistemaBateria.Carregando && Environment.TickCount64 - visto < 1500 && !alvo.IsDisposed) alvo.Pedir(); else anim.Stop(); };
        }
        anim.Start();
    }
}

class BateriaNucleo : BateriaBase
{
    public override string Id => "bateria_nucleo";
    public override string Nome => "Núcleo de energia";
    public override string Descricao => "Doze células em volta do núcleo que acendem conforme a carga.";
    public override float Largura => 122;
    public override void Desenhar(Ctx c, RectangleF r)
    {
        float cx = r.X + 22, cy = r.Y + 22; int acesas = SistemaBateria.Tem ? (int)Math.Round(SistemaBateria.Nivel * 12) : 0;
        var apagada = Color.FromArgb(40, c.T.Texto);
        for (int i = 0; i < 12; i++)
        {
            double a = (i * 30 - 75) * Math.PI / 180; float co = (float)Math.Cos(a), si = (float)Math.Sin(a);
            c.Linha(new PointF(cx + 10 * co, cy + 10 * si), new PointF(cx + 17.5f * co, cy + 17.5f * si), i < acesas ? SistemaBateria.Cor : apagada, 3.2f);
        }
        if (SistemaBateria.Carregando) c.Icone("\uE945", new RectangleF(cx - 8, cy - 8, 16, 16), 10, SistemaBateria.Cor);
        else c.Circulo(new RectangleF(cx - 4, cy - 4, 8, 8), SistemaBateria.Tem ? SistemaBateria.Cor : apagada);
        SistemaUtil.Valor(c, new RectangleF(r.X + 50, r.Y, r.Width - 52, r.Height), SistemaBateria.Pct, SistemaBateria.Estado);
    }
}

class BateriaPontos : BateriaBase
{
    public override string Id => "bateria_pontos";
    public override string Nome => "Bateria em pontos";
    public override string Descricao => "Número e carga desenhados numa matriz de pontos.";
    public override float Largura => 146;
    // dígitos 3×5 (bit 14 = canto superior esquerdo): 0–9, % e -
    static readonly int[] fonte = [0b111_101_101_101_111, 0b010_110_010_010_111, 0b111_001_111_100_111, 0b111_001_111_001_111, 0b101_101_111_001_001,
        0b111_100_111_001_111, 0b111_100_111_101_111, 0b111_001_001_001_001, 0b111_101_111_101_111, 0b111_101_111_001_111, 0b101_001_010_100_101, 0b000_000_111_000_000];
    public override void Desenhar(Ctx c, RectangleF r)
    {
        const float PASSO = 3.6f, PONTO = 2.6f; float x0 = r.X + 6, y0 = r.Y + 9;
        bool tem = SistemaBateria.Tem; var apagado = Color.FromArgb(28, c.T.Texto); var aceso = tem ? c.T.Texto : c.T.Texto2;
        string s = tem ? $"{SistemaBateria.Nivel * 100:0}%" : "--%";
        for (int k = 0; k < 4; k++)                                                // 4 casas, alinhado à direita
        {
            int j = k - (4 - s.Length), g = j < 0 ? 0 : fonte[s[j] == '%' ? 10 : s[j] == '-' ? 11 : s[j] - '0'];
            for (int b = 0; b < 15; b++)
                c.Circulo(new RectangleF(x0 + (k * 4 + b % 3) * PASSO, y0 + b / 3 * PASSO, PONTO, PONTO), ((g >> (14 - b)) & 1) == 1 ? aceso : apagado);
        }
        int acesos = tem ? (int)Math.Round(SistemaBateria.Nivel * 15) : 0;
        for (int i = 0; i < 15; i++) c.Circulo(new RectangleF(x0 + i * PASSO, y0 + 6 * PASSO, PONTO, PONTO), i < acesos ? SistemaBateria.Cor : apagado);
        float x = x0 + 15 * PASSO + 8;
        SistemaUtil.Valor(c, new RectangleF(x, r.Y, r.Right - x - 4, r.Height), SistemaBateria.Estado, SistemaBateria.Rodape, 13);
    }
}

class BateriaMedidor : BateriaBase
{
    public override string Id => "bateria_medidor";
    public override string Nome => "Medidor de combustível";
    public override string Descricao => "Ponteiro de E a F, como o marcador de combustível do carro.";
    public override float Largura => 126;
    public override void Desenhar(Ctx c, RectangleF r)
    {
        float cx = r.X + 26, cy = r.Y + 29, R = 20; var arco = new RectangleF(cx - R, cy - R, 2 * R, 2 * R);
        SistemaUtil.Arco(c, arco, 180, 180, Color.FromArgb(45, c.T.Texto), 3);
        SistemaUtil.Arco(c, arco, 180, 32, Ctx.Vermelho, 3);                      // reserva
        for (int i = 0; i <= 4; i++)
        {
            double a = Math.PI * (1 + i / 4.0); float co = (float)Math.Cos(a), si = (float)Math.Sin(a);
            c.Linha(new PointF(cx + (R - 7) * co, cy + (R - 7) * si), new PointF(cx + (R - 4) * co, cy + (R - 4) * si), c.T.Texto2, 1.3f);
        }
        c.Texto("E", new RectangleF(cx - R - 5, cy + 2, 10, 12), 10, c.T.Texto2, P.Semi);
        c.Texto("F", new RectangleF(cx + R - 5, cy + 2, 10, 12), 10, c.T.Texto2, P.Semi);
        double p = Math.PI * (1 + (SistemaBateria.Tem ? SistemaBateria.Nivel : 0));
        c.Linha(new PointF(cx, cy), new PointF(cx + (R - 3) * (float)Math.Cos(p), cy + (R - 3) * (float)Math.Sin(p)), SistemaBateria.Tem ? Ctx.Laranja : c.T.Texto2, 2.2f);
        c.Circulo(new RectangleF(cx - 3.5f, cy - 3.5f, 7, 7), c.T.Texto);
        SistemaUtil.Valor(c, new RectangleF(cx + R + 10, r.Y, r.Right - cx - R - 10, r.Height), SistemaBateria.Pct, SistemaBateria.Estado);
    }
}

// ===================== Discos e lixeira =====================

class ArmazenamentoDisco : Widget
{
    public override string Id => "armazenamento";
    public override string Nome => "Armazenamento";
    public override string Categoria => Cat.Sistema;
    public override string Descricao => "Espaço livre do disco do sistema; o card mostra todos os discos.";
    public override float Largura => 124;
    public override SizeF Painel => new(300, 30 + 50 * Math.Clamp(discos.Length, 1, 6));
    record Disco(string Nome, string Raiz, long Livre, long Total);
    Disco[] discos = []; int n;
    static readonly string sis = Path.GetPathRoot(Environment.SystemDirectory);
    Disco Sistema => Array.Find(discos, d => d.Raiz.Equals(sis, StringComparison.OrdinalIgnoreCase));
    public override string Dica => Sistema is Disco d ? $"{d.Nome}: {SistemaUtil.Bytes(d.Livre)} livres de {SistemaUtil.Bytes(d.Total)}" : Nome;

    public override void Tick()
    {
        if (n++ % 10 == 0) Task.Run(() =>
        {
            try
            {
                discos = DriveInfo.GetDrives().Where(d => d.DriveType is DriveType.Fixed or DriveType.Removable && d.IsReady).Select(d => new Disco(
                    $"{(d.VolumeLabel != "" ? d.VolumeLabel : d.DriveType == DriveType.Fixed ? "Disco local" : "Unidade removível")} ({d.Name.TrimEnd('\\')})",
                    d.Name, d.AvailableFreeSpace, d.TotalSize)).ToArray();
            }
            catch { }
        });
    }
    static float Uso(Disco d) => 1 - (float)d.Livre / Math.Max(1, d.Total);
    static Color Cor(Ctx c, float u) => u > 0.9f ? Ctx.Vermelho : u > 0.8f ? Ctx.Laranja : c.T.Destaque;

    public override void Desenhar(Ctx c, RectangleF r)
    {
        c.Icone("\uEDA2", new RectangleF(r.X + 4, r.Y, 24, r.Height), 18, c.T.Texto2);
        float x = r.X + 34, w = r.Right - x - 6;
        if (Sistema is not Disco d) { SistemaUtil.Valor(c, new RectangleF(x, r.Y, w, r.Height), "—", "Disco"); return; }
        string v = SistemaUtil.Bytes(d.Livre);
        c.Texto(v, new RectangleF(x, r.Y + 4, w, 21), 15, null, P.Semi, Al.Ini, Al.Fim);
        c.Texto("livres", new RectangleF(x + c.Medir(v, 15, P.Semi).Width + 4, r.Y + 4, w, 20), 11.5f, c.T.Texto2, h: Al.Ini, v: Al.Fim);
        c.Barra(new RectangleF(x, r.Y + 30, w, 5), Uso(d), Cor(c, Uso(d)));
    }
    public override void DesenharPainel(Ctx c, RectangleF r)
    {
        SistemaUtil.Titulo(c, r, "Armazenamento");
        if (discos.Length == 0) c.Texto("Lendo os discos…", new RectangleF(r.X, r.Y + 30, r.Width, 20), 13, c.T.Texto2, h: Al.Ini);
        for (int i = 0; i < Math.Min(6, discos.Length); i++)
        {
            var d = discos[i]; var q = new RectangleF(r.X, r.Y + 30 + i * 50, r.Width, 46);
            if (c.Botao(q, "Abrir " + d.Raiz, 10)) W.Abrir(d.Raiz);
            c.Icone("\uEDA2", new RectangleF(q.X + 6, q.Y + 6, 22, 18), 15, c.T.Texto2);
            c.Texto(d.Nome, new RectangleF(q.X + 34, q.Y + 5, q.Width * 0.5f, 20), 13, null, P.Semi, Al.Ini);
            c.Texto($"{SistemaUtil.Bytes(d.Livre)} livres de {SistemaUtil.Bytes(d.Total)}", new RectangleF(q.X + 34, q.Y + 5, q.Width - 42, 20), 11.5f, c.T.Texto2, h: Al.Fim);
            c.Barra(new RectangleF(q.X + 34, q.Y + 30, q.Width - 42, 6), Uso(d), Cor(c, Uso(d)));
        }
    }
}

class LixeiraReciclagem : Widget
{
    public override string Id => "lixeira";
    public override string Nome => "Lixeira";
    public override string Categoria => Cat.Sistema;
    public override string Descricao => "Quantos itens e quanto espaço há na lixeira.";
    public override float Largura => 112;
    public override SizeF Painel => new(260, 96);
    long itens = -1, tamanho; int n;
    [StructLayout(LayoutKind.Sequential)] struct Info { public int cb; public long tam, itens; }
    [DllImport("shell32", CharSet = CharSet.Unicode)] static extern int SHQueryRecycleBinW(string raiz, ref Info i);
    [DllImport("shell32", CharSet = CharSet.Unicode)] static extern int SHEmptyRecycleBinW(nint h, string raiz, int flags);

    public override void Tick() { if (n++ % 5 == 0) Consultar(); }
    void Consultar() => Task.Run(() => { var i = new Info { cb = Marshal.SizeOf<Info>() }; if (SHQueryRecycleBinW(null, ref i) == 0) (itens, tamanho) = (i.itens, i.tam); });
    string Itens => itens < 0 ? "—" : itens == 0 ? "Vazia" : itens == 1 ? "1 item" : $"{itens} itens";

    public override void Desenhar(Ctx c, RectangleF r)
    {
        c.Icone("\uE74D", new RectangleF(r.X + 4, r.Y, 26, r.Height), 18, itens > 0 ? c.T.Texto : c.T.Texto2);
        SistemaUtil.Valor(c, new RectangleF(r.X + 36, r.Y, r.Width - 38, r.Height), Itens, itens > 0 ? SistemaUtil.Bytes(tamanho) : "Lixeira");
    }
    public override void DesenharPainel(Ctx c, RectangleF r)
    {
        SistemaUtil.Titulo(c, r, "Lixeira", itens > 0 ? SistemaUtil.Bytes(tamanho) : null);
        c.Texto(itens == 0 ? "A lixeira está vazia" : itens < 0 ? "Lendo…" : Itens, new RectangleF(r.X, r.Y + 26, r.Width, 18), 12.5f, c.T.Texto2, h: Al.Ini);
        float m = (r.Width - 8) / 2;
        if (SistemaUtil.Botao(c, new RectangleF(r.X, r.Bottom - 36, m, 36), "\uE838", "Abrir")) W.Abrir("explorer.exe", "shell:RecycleBinFolder");
        if (SistemaUtil.Botao(c, new RectangleF(r.Right - m, r.Bottom - 36, m, 36), "\uE74D", "Esvaziar", itens != 0))
        {
            var t = new Thread(() => { SHEmptyRecycleBinW(0, null, 0); Consultar(); }) { IsBackground = true };   // flags 0: o Windows pede confirmação
            t.SetApartmentState(ApartmentState.STA); t.Start();
        }
    }
}

// ===================== Progresso do dia, mês e ano =====================

abstract class ProgressoBase : Widget
{
    public override string Categoria => Cat.Sistema;
    public override float Largura => 112;
    protected abstract (double frac, string rotulo, string dica) Agora();
    public override string Dica => Agora().dica;
    public override void Desenhar(Ctx c, RectangleF r)
    {
        var (f, rot, _) = Agora(); var q = new RectangleF(r.X + 8, r.Y + 4, r.Width - 16, 22);
        c.Texto($"{f * 100:0}%", q, 16, null, P.Semi, Al.Ini);
        c.Texto(rot, q, 11.5f, c.T.Texto2, h: Al.Fim);
        c.Barra(new RectangleF(q.X, r.Y + 30, q.Width, 6), (float)f);
    }
}

class ProgressoDia : ProgressoBase
{
    public override string Id => "progresso_dia";
    public override string Nome => "Progresso do dia";
    public override string Descricao => "Quanto do dia de hoje já passou.";
    protected override (double, string, string) Agora()
    {
        var t = DateTime.Now.TimeOfDay; var falta = TimeSpan.FromDays(1) - t;
        return (t.TotalDays, "Hoje", $"Faltam {falta.Hours} h {falta.Minutes:00} min para acabar o dia");
    }
}

class ProgressoMes : ProgressoBase
{
    public override string Id => "progresso_mes";
    public override string Nome => "Progresso do mês";
    public override string Descricao => "Quanto do mês já passou.";
    protected override (double, string, string) Agora()
    {
        var n = DateTime.Now; int dias = DateTime.DaysInMonth(n.Year, n.Month); var mes = n.ToString("MMMM");
        return ((n.Day - 1 + n.TimeOfDay.TotalDays) / dias, char.ToUpper(mes[0]) + mes[1..], $"Dia {n.Day} de {dias}");
    }
}

class ProgressoAno : ProgressoBase
{
    public override string Id => "progresso_ano";
    public override string Nome => "Progresso do ano";
    public override string Descricao => "O ano numa grade de pontos (um por semana) que vai enchendo.";
    public override float Largura => 136;
    protected override (double, string, string) Agora()
    {
        var n = DateTime.Now; int dias = DateTime.IsLeapYear(n.Year) ? 366 : 365;
        return ((n.DayOfYear - 1 + n.TimeOfDay.TotalDays) / dias, n.Year.ToString(), $"Dia {n.DayOfYear} de {dias}");
    }
    public override void Desenhar(Ctx c, RectangleF r)
    {
        var (f, rot, _) = Agora(); int cheias = (int)(f * 52);
        for (int i = 0; i < 52; i++)                                               // 4 linhas = 4 trimestres de 13 semanas
            c.Circulo(new RectangleF(r.X + 8 + i % 13 * 6, r.Y + 10 + i / 13 * 6, 4.4f, 4.4f),
                i < cheias ? c.T.Destaque : i == cheias ? Color.FromArgb(120, c.T.Destaque) : Color.FromArgb(35, c.T.Texto));
        SistemaUtil.Valor(c, new RectangleF(r.X + 92, r.Y, r.Width - 94, r.Height), $"{f * 100:0}%", rot);
    }
}
