using System.Collections.Concurrent;
using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

// ===================== Auxiliares dos widgets de sistema =====================

// Formatação e pedaços de desenho repetidos.
static class SistemaUtil
{
    static readonly string[] unid = ["B", "KB", "MB", "GB", "TB"];
    public static readonly Color Cinza = Color.FromArgb(142, 142, 147);
    public static string Bytes(double b)
    {
        int i = 0; while (b >= 1000 && i < 4) { b /= 1024; i++; }
        return (i > 0 && b < 10 ? b.ToString("0.0") : b.ToString("0")) + " " + unid[i];
    }
    public static string Pct(float f) => f < 0 || float.IsNaN(f) ? "—" : $"{f * 100:0}%";
    public static RectangleF Quadrado(RectangleF r, float lado) => new(r.X + (r.Width - lado) / 2, r.Y + (r.Height - lado) / 2, lado, lado);

    // tile quadrado: anel com ícone em cima e o número no centro (cpu, ram)
    public static void Anel(Ctx c, RectangleF r, float f, Color cor, string glifo)
    {
        var a = Quadrado(r, 35);
        c.Anel(a, Math.Max(0, f), f >= 0.85f ? Ctx.Vermelho : cor, 2.6f);
        if (glifo != null) c.Icone(glifo, new RectangleF(a.X, a.Y + 6, a.Width, 10), 8.5f, c.T.Texto);
        else                                                                       // pente de memória: placa com os dentes embaixo
        {
            float x = a.X + a.Width / 2 - 5.5f, y = a.Y + 8.5f;
            c.Ret(new RectangleF(x, y, 11, 4.2f), c.T.Texto, 0.8f);
            for (int i = 0; i < 5; i++) c.Ret(new RectangleF(x + 0.9f + i * 2.1f, y + 4.6f, 1.1f, 1.6f), c.T.Texto);
        }
        c.Texto(f < 0 ? "—" : $"{f * 100:0}", new RectangleF(a.X, a.Y + 15, a.Width, 16), 11, null, P.Negrito);
    }
    // número em negrito centralizado, com um raio antes quando carrega (baterias)
    public static void Num(Ctx c, RectangleF r, string s, float tam, Color? cor = null, bool raio = false)
    {
        float w = c.Medir(s, tam, P.Negrito).Width, wr = raio ? tam * 0.75f : 0, x = r.X + (r.Width - w - wr) / 2;
        if (raio)                                                                  // raio cheio desenhado à mão
        {
            float h = tam * 0.85f, y = r.Y + (r.Height - h) / 2, u = h * 0.62f;
            using var b = new SolidBrush(cor ?? c.T.Texto);
            c.G.FillPolygon(b, new PointF[] { new(x + u * 0.62f, y), new(x, y + h * 0.58f), new(x + u * 0.42f, y + h * 0.58f), new(x + u * 0.3f, y + h),
                new(x + u, y + h * 0.4f), new(x + u * 0.56f, y + h * 0.4f) });
        }
        c.Texto(s, new RectangleF(x + wr, r.Y, w + 4, r.Height), tam, cor, P.Negrito, Al.Ini);
    }
    public static void Arco(Ctx c, RectangleF r, float ini, float varre, Color cor, float esp, bool redondo = true)
    {
        if (varre < 0.5f) return;
        using var p = new Pen(cor, esp) { StartCap = redondo ? LineCap.Round : LineCap.Flat, EndCap = redondo ? LineCap.Round : LineCap.Flat };
        c.G.DrawArc(p, r, ini, varre);
    }
    public static void Titulo(Ctx c, RectangleF r, string t, string v = null, Color? cor = null)
    {
        c.Texto(t, new RectangleF(r.X, r.Y, r.Width, 22), 15, null, P.Semi, Al.Ini);
        c.Texto(v, new RectangleF(r.X, r.Y, r.Width, 22), 15, cor, P.Semi, Al.Fim);
    }
    // três linhas: quadradinho com a cor do app, nome e valor (topcpu, topram)
    public static void Top(Ctx c, RectangleF r, (string nome, double v)[] l, Func<double, string> fmt)
    {
        if (l.Length == 0) { c.Texto("Medindo…", r, 10, c.T.Texto2); return; }
        for (int i = 0; i < Math.Min(3, l.Length); i++)
        {
            var q = new RectangleF(r.X + 9, r.Y + 3 + i * 12.3f, r.Width - 18, 14);   // caixa ≥ linha, senão o "…" some
            c.Ret(new RectangleF(q.X, q.Y + 3, 8, 8), SistemaProcessos.Cor(l[i].nome), 2);
            string v = fmt(l[i].v); float wv = c.Medir(v, 9.5f, P.Negrito).Width;
            c.Texto(l[i].nome, new RectangleF(q.X + 13, q.Y, q.Width - 17 - wv, q.Height), 9.5f, null, P.Semi, Al.Ini);
            c.Texto(v, q, 9.5f, null, P.Negrito, Al.Fim);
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
            c.Ret(new RectangleF(q.X, q.Y + 6, 10, 10), SistemaProcessos.Cor(l[i].nome), 2.5f);
            c.Texto(l[i].nome, new RectangleF(q.X + 18, q.Y, q.Width - 94, q.Height), 13, null, h: Al.Ini);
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
    static readonly ConcurrentDictionary<string, Color> cores = new();
    static readonly Dictionary<string, (double cpu, long ram)> soma = new();
    static long antes, quando; static int ocupado;
    [DllImport("ntdll")] static extern int NtQuerySystemInformation(int classe, nint buf, int tam, out int precisa);

    public static Color Cor(string nome) => cores.TryGetValue(nome, out var c) ? c : SistemaUtil.Cinza;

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
        string c = "";
        try { c = W.Caminho((uint)pid); if (c == "") c = Path.Combine(Environment.SystemDirectory, exe); if (File.Exists(c)) n = FileVersionInfo.GetVersionInfo(c).FileDescription?.Trim(); } catch { }
        n = string.IsNullOrEmpty(n) ? Path.GetFileNameWithoutExtension(exe) : n;
        if (!cores.ContainsKey(n)) cores[n] = CorDoIcone(c);
        return nomes[exe] = n;
    }

    // Cor que mais aparece no ícone do exe (agrupada por matiz), para o quadradinho do app.
    static Color CorDoIcone(string arq)
    {
        try
        {
            using var ic = Icon.ExtractAssociatedIcon(arq); using var b = ic.ToBitmap();
            var s = new double[12, 4];
            for (int y = 0; y < b.Height; y++) for (int x = 0; x < b.Width; x++)
            {
                var p = b.GetPixel(x, y); float lum = p.GetBrightness();
                if (p.A < 200 || p.GetSaturation() < 0.35f || lum < 0.2f || lum > 0.85f) continue;
                int k = (int)(p.GetHue() / 30) % 12; s[k, 0] += p.R; s[k, 1] += p.G; s[k, 2] += p.B; s[k, 3]++;
            }
            int m = 0; for (int k = 1; k < 12; k++) if (s[k, 3] > s[m, 3]) m = k;
            if (s[m, 3] >= 12) return Color.FromArgb((int)(s[m, 0] / s[m, 3]), (int)(s[m, 1] / s[m, 3]), (int)(s[m, 2] / s[m, 3]));
        }
        catch { }
        return SistemaUtil.Cinza;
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
        Nivel = Math.Clamp(s.BatteryLifePercent, 0, 1); Restante = s.BatteryLifeRemaining;    }
    public static string Pct => Tem ? $"{Nivel * 100:0}%" : "—";
    public static string Num => Tem ? $"{Nivel * 100:0}" : "—";
    public static string Estado => !Tem ? "Sem bateria" : Carregando ? "Carregando" : Tomada ? "Na tomada"
        : Restante >= 3600 ? $"{Restante / 3600} h {Restante / 60 % 60:00} min" : Restante > 0 ? $"{Restante / 60} min" : "Na bateria";
    public static Color Cor => !Tem ? Color.Gray : Carregando || Nivel > 0.4f ? Ctx.Verde : Nivel > 0.2f ? Ctx.Laranja : Ctx.Vermelho;
}

// ===================== CPU e memória =====================

class CargaCpu : Widget
{
    public override string Id => "cpu";
    public override string Nome => "CPU";
    public override string Categoria => Cat.Sistema;
    public override string Descricao => "Carga do processador num anel, com o número no meio.";
    public override float Largura => 44;
    public override string Dica => $"Processador: {SistemaUtil.Pct(SistemaCarga.Cpu)}";
    public override SizeF Painel => new(300, 286);
    readonly List<float> hist = new();

    public override void Tick()
    {
        SistemaCarga.Atualizar(); SistemaProcessos.Atualizar();
        if (SistemaCarga.Cpu < 0) return;
        hist.Add(SistemaCarga.Cpu * 100); if (hist.Count > 60) hist.RemoveAt(0);
    }
    public override void Desenhar(Ctx c, RectangleF r) => SistemaUtil.Anel(c, r, SistemaCarga.Cpu, Ctx.Ciano, "");
    public override void DesenharPainel(Ctx c, RectangleF r)
    {
        float v = SistemaCarga.Cpu;
        SistemaUtil.Titulo(c, r, "Processador", SistemaUtil.Pct(v));
        var g = new RectangleF(r.X, r.Y + 30, r.Width, 72); c.Card(g);
        c.Texto("Último minuto", new RectangleF(g.X + 10, g.Y + 6, 120, 14), 11, c.T.Texto2, h: Al.Ini);
        c.Grafico(new RectangleF(g.X + 8, g.Y + 24, g.Width - 16, g.Height - 30), hist, Ctx.Ciano, true, 0, 100);
        SistemaUtil.Lista(c, new RectangleF(r.X, r.Y + 114, r.Width, 130), "Apps que mais usam CPU", SistemaProcessos.Cpu, x => $"{x:0.0}%");
        if (SistemaUtil.Botao(c, new RectangleF(r.X, r.Bottom - 34, r.Width, 34), "", "Gerenciador de Tarefas")) W.Abrir("taskmgr");
    }
}

class MemoriaRam : Widget
{
    public override string Id => "ram";
    public override string Nome => "RAM";
    public override string Categoria => Cat.Sistema;
    public override string Descricao => "Memória em uso num anel; o card mostra os apps que mais usam.";
    public override float Largura => 44;
    public override string Dica => $"Memória: {SistemaUtil.Pct(SistemaCarga.Ram)}";
    public override SizeF Painel => new(300, 210);
    public override void Tick() { SistemaCarga.Atualizar(); SistemaProcessos.Atualizar(); }
    public override void Desenhar(Ctx c, RectangleF r) => SistemaUtil.Anel(c, r, SistemaCarga.Ram, Ctx.Azul, null);
    public override void DesenharPainel(Ctx c, RectangleF r)
    {
        float v = SistemaCarga.Ram;
        SistemaUtil.Titulo(c, r, "Memória", SistemaUtil.Pct(v));
        c.Texto(v < 0 ? "—" : $"{SistemaUtil.Bytes(SistemaCarga.Usado)} de {SistemaUtil.Bytes(SistemaCarga.Total)} em uso",
            new RectangleF(r.X, r.Y + 30, r.Width, 18), 12.5f, c.T.Texto2, h: Al.Ini);
        c.Barra(new RectangleF(r.X, r.Y + 54, r.Width, 8), v, v >= 0.85f ? Ctx.Vermelho : Ctx.Azul);
        SistemaUtil.Lista(c, new RectangleF(r.X, r.Y + 78, r.Width, 130), "Apps que mais usam memória", SistemaProcessos.Ram, x => SistemaUtil.Bytes(x));
    }
}

class TopCpu : Widget
{
    public override string Id => "topcpu";
    public override string Nome => "Top CPU";
    public override string Categoria => Cat.Sistema;
    public override string Descricao => "Os três apps que mais usam o processador agora.";
    public override float Largura => 140;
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
    public override float Largura => 140;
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
    public override float Largura => 134;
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
    static string Vel(float v) => v < 0 ? "—" : SistemaUtil.Bytes(v) + "/s";

    public override void Desenhar(Ctx c, RectangleF r)
    {
        var q = new RectangleF(r.X + 9, r.Y + 6, r.Width - 18, 14); float m = q.Width / 2;
        c.Icone("", q with { Width = 10 }, 9.5f, Ctx.Ciano);                  // ↓ à esquerda, ↑ à direita
        c.Texto(Vel(vIn), new RectangleF(q.X + 13, q.Y, m - 13, q.Height), 10, null, P.Negrito, Al.Ini);
        c.Icone("", new RectangleF(q.Right - 10, q.Y, 10, q.Height), 9.5f, Ctx.Roxo);
        c.Texto(Vel(vOut), new RectangleF(q.X + m, q.Y, m - 13, q.Height), 10, null, P.Negrito, Al.Fim);
        Graficos(c, new RectangleF(r.X + 9, r.Y + 25, r.Width - 18, 9), false);
    }
    void Graficos(Ctx c, RectangleF g, bool area)
    {
        float max = Math.Max(8192, Math.Max(down.Count > 0 ? down.Max() : 0, up.Count > 0 ? up.Max() : 0));
        c.Grafico(g, down, Ctx.Ciano, area, 0, max); c.Grafico(g, up, Ctx.Roxo, false, 0, max);
    }
    public override void DesenharPainel(Ctx c, RectangleF r)
    {
        SistemaUtil.Titulo(c, r, "Rede");
        float m = r.Width / 2;
        c.Texto("Download", new RectangleF(r.X, r.Y + 30, m, 16), 11.5f, c.T.Texto2, h: Al.Ini);
        c.Texto("Upload", new RectangleF(r.X + m, r.Y + 30, m, 16), 11.5f, c.T.Texto2, h: Al.Ini);
        c.Icone("", new RectangleF(r.X, r.Y + 46, 14, 22), 13, Ctx.Ciano);
        c.Texto(Vel(vIn), new RectangleF(r.X + 18, r.Y + 46, m - 18, 22), 16, null, P.Negrito, Al.Ini);
        c.Icone("", new RectangleF(r.X + m, r.Y + 46, 14, 22), 13, Ctx.Roxo);
        c.Texto(Vel(vOut), new RectangleF(r.X + m + 18, r.Y + 46, m - 18, 22), 16, null, P.Negrito, Al.Ini);
        var g = new RectangleF(r.X, r.Y + 78, r.Width, 86); c.Card(g);
        Graficos(c, RectangleF.Inflate(g, -8, -10), true);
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
    public override float Largura => 134;
    nint h; bool semSensor; float graus = float.NaN; int ocupado; bool fahr = Cfg.Ler("temperatura.f", false);
    public override void Acao() { fahr = !fahr; Por("f", fahr); }                  // clique troca °C / °F
    [DllImport("advapi32", CharSet = CharSet.Unicode)] static extern int PerfOpenQueryHandle(string maquina, out nint h);
    [DllImport("advapi32")] static extern unsafe int PerfAddCounters(nint h, byte* c, int tam);
    [DllImport("advapi32")] static extern unsafe int PerfQueryCounterData(nint h, byte* b, int tam, out int precisa);

    public override string Dica => !float.IsNaN(graus) ? $"Zona térmica do Windows: {graus:0} °C / {graus * 9 / 5 + 32:0} °F (pode não ser a do núcleo). Clique troca °C/°F."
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
        var a = new RectangleF(r.X + 8, r.Y + 6, 32, 32);
        bool ok = !float.IsNaN(graus);
        SistemaUtil.Arco(c, a, 135, 270, Color.FromArgb(40, c.T.Texto), 2.6f);
        if (ok) SistemaUtil.Arco(c, a, 135, Math.Max(1, 270 * Math.Clamp((graus - 20) / 80, 0, 1)), graus >= 80 ? Ctx.Vermelho : graus >= 60 ? Ctx.Laranja : Ctx.Verde, 2.6f);
        c.Texto(ok ? $"{(fahr ? graus * 9 / 5 + 32 : graus):0}°" : "—", a with { Y = a.Y - 2 }, 11.5f, null, P.Negrito);
        c.Texto("CPU", new RectangleF(a.X, a.Bottom - 10, a.Width, 11), 7.5f, c.T.Texto2, P.Semi);
        float x = r.X + 50, w = r.Right - x - 10;
        Par(c, new RectangleF(x, r.Y + 7, w, 15), "CPU", SistemaCarga.Cpu);
        Par(c, new RectangleF(x, r.Y + 22, w, 15), "RAM", SistemaCarga.Ram);
    }
    static void Par(Ctx c, RectangleF q, string rotulo, float v)
    {
        c.Texto(rotulo, q, 9, c.T.Texto2, P.Semi, Al.Ini);
        c.Barra(new RectangleF(q.X + 24, q.Y + q.Height / 2 - 1.5f, 22, 3), v, Ctx.Azul);
        c.Texto(SistemaUtil.Pct(v), q, 10.5f, null, P.Negrito, Al.Fim);
    }
}

// ===================== Bateria (cinco estilos, tiles quadrados) =====================

abstract class BateriaBase : Widget
{
    public override string Categoria => Cat.Sistema;
    public override float Largura => 44;
    public override string Dica => SistemaBateria.Tem ? $"Bateria em {SistemaBateria.Pct} · {SistemaBateria.Estado}" : "Este PC não tem bateria";
    public override void Tick() => SistemaBateria.Ler();
}

// Tile que enche de azul (com onda) conforme a carga.
class BateriaNivel : BateriaBase
{
    public override string Id => "bateria";
    public override string Nome => "Bateria";
    public override string Descricao => "O tile enche de azul conforme a carga, com o número no meio.";
    public override void Desenhar(Ctx c, RectangleF r)
    {
        float n = SistemaBateria.Tem ? SistemaBateria.Nivel : 0;
        if (n > 0)
        {
            var est = c.G.Save(); using (var clip = Ctx.Caminho(r, 12)) c.G.SetClip(clip, CombineMode.Intersect);
            float y = r.Bottom - (r.Height + 3) * n;                                // cheia: a onda passa do topo
            var pts = new PointF[25];
            for (int i = 0; i < 25; i++) pts[i] = new(r.X + r.Width * i / 24f, y + 1.8f * (float)Math.Sin(i / 24f * 8.5 + 0.8));
            using var p = new GraphicsPath(); p.AddLines(pts); p.AddLine(r.Right, r.Bottom, r.X, r.Bottom); p.CloseFigure();
            bool baixa = n <= 0.2f && !SistemaBateria.Carregando;
            using var b = new LinearGradientBrush(r, baixa ? Color.FromArgb(255, 130, 120) : Color.FromArgb(100, 205, 255), baixa ? Ctx.Vermelho : Color.FromArgb(10, 122, 255), 90f);
            c.G.FillPath(b, p); c.G.Restore(est);
        }
        SistemaUtil.Num(c, r, SistemaBateria.Num, 12, n >= 0.6f ? Color.White : null, SistemaBateria.Carregando);
    }
}

class BateriaAnel : BateriaBase
{
    public override string Id => "bateria_anel";
    public override string Nome => "Bateria em anel";
    public override string Descricao => "Carga num anel em volta do número; um cometa corre enquanto carrega.";
    System.Windows.Forms.Timer anim; Camada alvo; long visto;

    public override void Desenhar(Ctx c, RectangleF r)
    {
        var a = SistemaUtil.Quadrado(r, 35); float n = SistemaBateria.Tem ? SistemaBateria.Nivel : 0;
        c.Anel(a, n, SistemaBateria.Cor, 3);
        SistemaUtil.Num(c, a, SistemaBateria.Num, 11.5f, null, SistemaBateria.Carregando);
        if (SistemaBateria.Carregando)                                             // cometa branco percorre a parte cheia do anel
        {
            double ini = -90 + 360 * n * (Environment.TickCount64 % 1500 / 1500.0);
            for (int k = 4; k >= 0; k--)
            {
                double ang = (ini - k * 9) * Math.PI / 180; float d = 3.4f - k * 0.45f;
                float x = a.X + 17.5f + 16 * (float)Math.Cos(ang), y = a.Y + 17.5f + 16 * (float)Math.Sin(ang);
                c.Circulo(new RectangleF(x - d / 2, y - d / 2, d, d), Color.FromArgb(255 - k * 50, Color.White));
            }
            Animar(c);
        }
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

// Anel tracejado em volta de um núcleo escuro que brilha.
class BateriaNucleo : BateriaBase
{
    public override string Id => "bateria_nucleo";
    public override string Nome => "Núcleo de energia";
    public override string Descricao => "Dezesseis células em volta de um núcleo que brilha, acesas conforme a carga.";
    public override void Desenhar(Ctx c, RectangleF r)
    {
        var a = SistemaUtil.Quadrado(r, 34); var cor = SistemaBateria.Cor;
        int acesas = SistemaBateria.Tem ? (int)Math.Round(SistemaBateria.Nivel * 16) : 0;
        for (int i = 0; i < 16; i++) SistemaUtil.Arco(c, a, -90 + i * 22.5f + 4, 14.5f, i < acesas ? cor : Color.FromArgb(40, c.T.Texto), 2.6f, false);
        var brilho = SistemaUtil.Quadrado(r, 30);
        using (var gp = new GraphicsPath())
        {
            gp.AddEllipse(brilho);
            using var pg = new PathGradientBrush(gp) { CenterColor = Color.FromArgb(SistemaBateria.Tem ? 170 : 0, cor), SurroundColors = [Color.FromArgb(0, cor)] };
            c.G.FillPath(pg, gp);
        }
        var nucleo = SistemaUtil.Quadrado(r, 21);
        c.Circulo(nucleo, Color.FromArgb(14, 14, 16));
        using (var pen = new Pen(SistemaBateria.Tem ? cor : Color.FromArgb(60, 255, 255, 255), 1.2f)) c.G.DrawEllipse(pen, nucleo);
        SistemaUtil.Num(c, nucleo, SistemaBateria.Num, SistemaBateria.Num.Length > 2 ? 8.5f : 10.5f, Color.White);
    }
}

// Número em matriz de pontos em cima e uma grade 7×4 que enche de baixo para cima.
class BateriaPontos : BateriaBase
{
    public override string Id => "bateria_pontos";
    public override string Nome => "Bateria em pontos";
    public override string Descricao => "Número e carga desenhados numa matriz de pontos.";
    // dígitos 3×5 (bit 14 = canto superior esquerdo): 0–9 e -
    static readonly int[] fonte = [0b111_101_101_101_111, 0b010_110_010_010_111, 0b111_001_111_100_111, 0b111_001_111_001_111, 0b101_101_111_001_001,
        0b111_100_111_001_111, 0b111_100_111_101_111, 0b111_001_001_001_001, 0b111_101_111_101_111, 0b111_101_111_001_111, 0b000_000_111_000_000];
    public override void Desenhar(Ctx c, RectangleF r)
    {
        bool tem = SistemaBateria.Tem; var cor = tem ? SistemaBateria.Cor : c.T.Texto2;
        string s = tem ? $"{SistemaBateria.Nivel * 100:0}" : "--";
        const float PD = 2, DD = 1.8f;                                           // número pequeno, centralizado
        float x0 = r.X + (r.Width - ((s.Length * 4 - 1) * PD - (PD - DD))) / 2, y0 = r.Y + 6;
        for (int k = 0; k < s.Length; k++)
        {
            int g = fonte[s[k] == '-' ? 10 : s[k] - '0'];
            for (int b = 0; b < 15; b++)
                if (((g >> (14 - b)) & 1) == 1) c.Circulo(new RectangleF(x0 + (k * 4 + b % 3) * PD, y0 + b / 3 * PD, DD, DD), cor);
        }
        const float PX = 5.1f, PY = 4.8f, D = 3.8f;                                 // grade 7×4, acende de baixo para cima
        int acesos = tem ? (int)Math.Round(SistemaBateria.Nivel * 28) : 0;
        float gx = r.X + (r.Width - 6 * PX - D) / 2, gy = r.Y + 19.5f;
        for (int i = 0; i < 28; i++)
        {
            int lin = i / 7, col = i % 7;
            c.Circulo(new RectangleF(gx + col * PX, gy + lin * PY, D, D), (3 - lin) * 7 + col < acesos ? cor : Color.FromArgb(40, c.T.Texto));
        }
    }
}

class BateriaMedidor : BateriaBase
{
    public override string Id => "bateria_medidor";
    public override string Nome => "Medidor de combustível";
    public override string Descricao => "Ponteiro de E a F, como o marcador de combustível do carro.";
    public override void Desenhar(Ctx c, RectangleF r)
    {
        float cx = r.X + 22, cy = r.Y + 22; bool tem = SistemaBateria.Tem;
        for (int i = 0; i < 6; i++)                                                // marcas de E (vermelha) a F
        {
            double a = (200 + i * 28) * Math.PI / 180; float co = (float)Math.Cos(a), si = (float)Math.Sin(a);
            c.Linha(new PointF(cx + 13.5f * co, cy + 13.5f * si), new PointF(cx + 17 * co, cy + 17 * si), i == 0 ? Ctx.Vermelho : c.T.Texto2, i == 0 ? 2.2f : 1.2f);
        }
        c.Texto("E", new RectangleF(cx - 13, cy - 4, 6, 10), 6.5f, c.T.Texto2, P.Semi);
        c.Texto("F", new RectangleF(cx + 7, cy - 4, 6, 10), 6.5f, c.T.Texto2, P.Semi);
        double p = (200 + 140 * (tem ? SistemaBateria.Nivel : 0)) * Math.PI / 180;
        c.Linha(new PointF(cx, cy), new PointF(cx + 15 * (float)Math.Cos(p), cy + 15 * (float)Math.Sin(p)), tem ? Ctx.Laranja : c.T.Texto2, 1.8f);
        c.Circulo(new RectangleF(cx - 2.5f, cy - 2.5f, 5, 5), Color.FromArgb(20, 20, 22));
        using (var pen = new Pen(c.T.Texto2, 0.8f)) c.G.DrawEllipse(pen, cx - 2.5f, cy - 2.5f, 5, 5);
        c.Texto(SistemaBateria.Num, new RectangleF(r.X, r.Y + 25.5f, r.Width, 15), 10.5f, null, P.Negrito);
        if (SistemaBateria.Carregando || tem && SistemaBateria.Tomada) c.Circulo(new RectangleF(r.X + 33, r.Y + 31.5f, 3.2f, 3.2f), Ctx.Verde);
    }
}

// ===================== Discos e lixeira =====================

class ArmazenamentoDisco : Widget
{
    public override string Id => "armazenamento";
    public override string Nome => "Armazenamento";
    public override string Categoria => Cat.Sistema;
    public override string Descricao => "Espaço livre do disco do sistema; o card mostra todos os discos.";
    public override float Largura => 106;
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
        float x = r.X + 10, w = r.Width - 20;
        var d = Sistema; string v = d != null ? SistemaUtil.Bytes(d.Livre) : "—";
        c.Texto(v, new RectangleF(x, r.Y + 5, w, 20), 14, null, P.Negrito, Al.Ini, Al.Fim);
        c.Texto("livres", new RectangleF(x + c.Medir(v, 14, P.Negrito).Width + 4, r.Y + 5, w, 19), 10, c.T.Texto2, h: Al.Ini, v: Al.Fim);
        c.Barra(new RectangleF(x, r.Y + 29, w, 4.5f), d != null ? Uso(d) : 0, d != null ? Cor(c, Uso(d)) : null);
    }
    public override void DesenharPainel(Ctx c, RectangleF r)
    {
        SistemaUtil.Titulo(c, r, "Armazenamento");
        if (discos.Length == 0) c.Texto("Lendo os discos…", new RectangleF(r.X, r.Y + 30, r.Width, 20), 13, c.T.Texto2, h: Al.Ini);
        for (int i = 0; i < Math.Min(6, discos.Length); i++)
        {
            var d = discos[i]; var q = new RectangleF(r.X, r.Y + 30 + i * 50, r.Width, 46);
            if (c.Botao(q, "Abrir " + d.Raiz, 10)) W.Abrir(d.Raiz);
            c.Icone("", new RectangleF(q.X + 6, q.Y + 6, 22, 18), 15, c.T.Texto2);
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
    public override bool Soltar(string[] arquivos, PointF p) { W.Reciclar(arquivos); return true; }   // como no Mac: solte arquivos aqui
    public override string Descricao => "A lixeira num tile; o card mostra quantos itens e quanto espaço ocupam.";
    public override float Largura => 44;
    public override SizeF Painel => new(260, 96);
    public override string Dica => itens > 0 ? $"Lixeira: {Itens} ({SistemaUtil.Bytes(tamanho)})" : "Lixeira vazia";
    long itens = -1, tamanho; int n;
    [StructLayout(LayoutKind.Sequential)] struct Info { public int cb; public long tam, itens; }
    [DllImport("shell32", CharSet = CharSet.Unicode)] static extern int SHQueryRecycleBinW(string raiz, ref Info i);
    [DllImport("shell32", CharSet = CharSet.Unicode)] static extern int SHEmptyRecycleBinW(nint h, string raiz, int flags);

    public override void Tick() { if (n++ % 5 == 0) Consultar(); }
    void Consultar() => Task.Run(() => { var i = new Info { cb = Marshal.SizeOf<Info>() }; if (SHQueryRecycleBinW(null, ref i) == 0) (itens, tamanho) = (i.itens, i.tam); });
    string Itens => itens < 0 ? "—" : itens == 0 ? "Vazia" : itens == 1 ? "1 item" : $"{itens} itens";

    public override void Desenhar(Ctx c, RectangleF r)
    {
        var a = SistemaUtil.Quadrado(r, 29);
        c.Circulo(a, Color.FromArgb(22, c.T.Texto));
        c.Icone("", a, 13, itens > 0 ? c.T.Texto : c.T.Texto2);
    }
    public override void DesenharPainel(Ctx c, RectangleF r)
    {
        SistemaUtil.Titulo(c, r, "Lixeira", itens > 0 ? SistemaUtil.Bytes(tamanho) : null);
        c.Texto(itens == 0 ? "A lixeira está vazia" : itens < 0 ? "Lendo…" : Itens, new RectangleF(r.X, r.Y + 26, r.Width, 18), 12.5f, c.T.Texto2, h: Al.Ini);
        float m = (r.Width - 8) / 2;
        if (SistemaUtil.Botao(c, new RectangleF(r.X, r.Bottom - 36, m, 36), "", "Abrir")) W.Abrir("explorer.exe", "shell:RecycleBinFolder");
        if (SistemaUtil.Botao(c, new RectangleF(r.Right - m, r.Bottom - 36, m, 36), "", "Esvaziar", itens != 0))
        {
            var t = new Thread(() => { SHEmptyRecycleBinW(0, null, 0); Consultar(); }) { IsBackground = true };   // flags 0: o Windows pede confirmação
            t.SetApartmentState(ApartmentState.STA); t.Start();
        }
    }
}

// ===================== Progresso do dia, mês e ano (grades de pontos) =====================

abstract class ProgressoBase : Widget
{
    public override string Categoria => Cat.Sistema;
    protected abstract (double frac, string rotulo, string dica) Agora();
    protected abstract (int cols, int lins, float d, float px, float py) Grade { get; }
    public override string Dica => Agora().dica;
    protected static string Mes(DateTime n) => n.ToString("MMM").TrimEnd('.');
    public override void Desenhar(Ctx c, RectangleF r)
    {
        var (f, rot, _) = Agora(); var (cols, lins, d, px, py) = Grade;
        int total = cols * lins, cheios = (int)Math.Round(f * total);
        float x0 = r.X + (r.Width - (cols - 1) * px - d) / 2, y0 = r.Y + 16 - ((lins - 1) * py + d) / 2;
        for (int i = 0; i < total; i++)
            c.Circulo(new RectangleF(x0 + i % cols * px, y0 + i / cols * py, d, d), i < cheios ? c.T.Texto : Color.FromArgb(30, c.T.Texto));
        var q = new RectangleF(r.X + 10, r.Y + 27.5f, r.Width - 20, 15);
        c.Texto(rot, q, 9, c.T.Texto2, h: Al.Ini);
        c.Texto($"{f * 100:0}%", q, 10.5f, null, P.Negrito, Al.Fim);
    }
}

class ProgressoDia : ProgressoBase
{
    public override string Id => "progresso_dia";
    public override string Nome => "Progresso do dia";
    public override string Descricao => "Quanto do dia de hoje já passou, numa grade de pontos.";
    public override float Largura => 110;
    protected override (int, int, float, float, float) Grade => (10, 3, 6.6f, 9.2f, 9.2f);
    protected override (double, string, string) Agora()
    {
        var n = DateTime.Now; var falta = TimeSpan.FromDays(1) - n.TimeOfDay;
        return (n.TimeOfDay.TotalDays, $"{n.Day} {Mes(n)}", $"Faltam {falta.Hours} h {falta.Minutes:00} min para acabar o dia");
    }
}

class ProgressoMes : ProgressoBase
{
    public override string Id => "progresso_mes";
    public override string Nome => "Progresso do mês";
    public override string Descricao => "Quanto do mês já passou, numa grade de pontos.";
    public override float Largura => 92;
    protected override (int, int, float, float, float) Grade => (10, 3, 5.6f, 7.6f, 7.5f);
    protected override (double, string, string) Agora()
    {
        var n = DateTime.Now; int dias = DateTime.DaysInMonth(n.Year, n.Month); var m = Mes(n);
        return ((n.Day - 1 + n.TimeOfDay.TotalDays) / dias, $"{char.ToUpper(m[0])}{m[1..]} {n.Year}", $"Dia {n.Day} de {dias}");
    }
}

class ProgressoAno : ProgressoBase
{
    public override string Id => "progresso_ano";
    public override string Nome => "Progresso do ano";
    public override string Descricao => "O ano numa grade de pontos (um por semana) que vai enchendo.";
    public override float Largura => 108;
    protected override (int, int, float, float, float) Grade => (13, 4, 4.6f, 7.2f, 6.9f);   // 4 trimestres de 13 semanas
    protected override (double, string, string) Agora()
    {
        var n = DateTime.Now; int dias = DateTime.IsLeapYear(n.Year) ? 366 : 365;
        return ((n.DayOfYear - 1 + n.TimeOfDay.TotalDays) / dias, n.Year.ToString(), $"Dia {n.DayOfYear} de {dias}");
    }
}
