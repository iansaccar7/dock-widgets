using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Media;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

// ===================== Utilidades comuns dos widgets de produtividade =====================
static class ProdUtil
{
    public static readonly CultureInfo BR = CultureInfo.GetCultureInfo("pt-BR");
    public static readonly bool Previa = Environment.GetCommandLineArgs().Contains("--previa");   // na prévia não grava arquivos
    public static string Dur(double s) => s >= 3600 ? $"{(int)(s / 3600)}h {(int)(s % 3600 / 60)}m" : s >= 60 ? $"{(int)(s / 60)} min" : s > 0 ? $"{(int)s} s" : "0 min";
    public static string Hms(TimeSpan t) { t = TimeSpan.FromSeconds(Math.Ceiling(Math.Max(0, t.TotalSeconds))); return t.ToString(t.TotalHours >= 1 ? @"h\:mm\:ss" : @"m\:ss"); }
    public static string Maiuscula(string s) => string.IsNullOrEmpty(s) ? s : char.ToUpper(s[0]) + s[1..];
    public static void Som() { try { SystemSounds.Exclamation.Play(); } catch { } }

    // Tile no estilo lumabar: rótulo pequeno colorido em cima (+ extra cinza) e número grande embaixo.
    public static void Topo(Ctx c, RectangleF r, float x, string rot, Color? cor, string valor, float dir = 0, string extra = null)
    {
        float w = r.Right - x - dir, tam = 20;
        c.Texto(rot, new RectangleF(x, r.Y + 5, w, 14), 11.5f, cor ?? c.T.Texto2, P.Semi, Al.Ini);
        if (extra != null) { float d = c.Medir(rot, 11.5f, P.Semi).Width + 4; c.Texto(extra, new RectangleF(x + d, r.Y + 5, w - d, 14), 11.5f, c.T.Texto2, h: Al.Ini); }
        while (tam > 13 && c.Medir(valor, tam, P.Negrito).Width > w) tam--;              // encolhe em vez de cortar
        c.Texto(valor, new RectangleF(x, r.Y + 18, w, 23), tam, null, P.Negrito, Al.Ini);
    }
    // Botão redondo dos cards (cheio quando tem cor).
    public static bool Redondo(Ctx c, RectangleF q, string glifo, string dica, Color? cor = null)
    {
        bool s = c.Sobre(q); if (s) c.Dica = dica;
        c.Ret(q, cor is Color k ? Color.FromArgb(s ? 255 : 220, k) : Color.FromArgb(s ? 44 : 24, c.T.Texto), q.Height / 2);
        c.Icone(glifo, q, q.Height * 0.36f, cor != null ? Color.White : c.T.Texto);
        return c.Clicou(q);
    }
    // Botão de texto (pílula); selecionado fica colorido.
    public static bool Chip(Ctx c, RectangleF q, string s, bool sel = false, Color? cor = null)
    {
        c.Ret(q, sel ? cor ?? c.T.Destaque : Color.FromArgb(c.Sobre(q) ? 44 : 24, c.T.Texto), Math.Min(10, q.Height / 2));
        c.Texto(s, q, 12.5f, sel ? Color.White : c.T.Texto, P.Semi);
        return c.Clicou(q);
    }
    // Barras verticais (destaque = índice mais forte).
    public static void Barras(Ctx c, RectangleF r, float[] v, float max, int destaque)
    {
        float w = r.Width / v.Length;
        for (int i = 0; i < v.Length; i++)
        {
            float h = Math.Max(2, r.Height * Math.Min(1, v[i] / max));
            c.Ret(new RectangleF(r.X + i * w + w * 0.15f, r.Bottom - h, w * 0.7f, h),
                v[i] <= 0 ? Color.FromArgb(40, c.T.Texto) : Color.FromArgb(i == destaque ? 255 : 140, c.T.Destaque), Math.Min(2, w * 0.3f));
        }
    }
    // Lista com rolagem pela roda do mouse; desenha só as linhas visíveis.
    public static void Lista(Ctx c, RectangleF area, ref float rol, int n, float alt, Action<int, RectangleF> item)
    {
        rol = Math.Clamp(rol - c.Roda(area) * 40, 0, Math.Max(0, n * alt - area.Height));
        var st = c.G.Save(); c.G.SetClip(area, CombineMode.Intersect);
        for (int i = 0; i < n; i++)
        {
            var q = new RectangleF(area.X, area.Y + i * alt - rol, area.Width, alt);
            if (q.Bottom > area.Y && q.Y < area.Bottom) item(i, q);
        }
        c.G.Restore(st);
    }
    static readonly StringFormat quebra = new(StringFormat.GenericTypographic) { Trimming = StringTrimming.EllipsisWord };
    public static void TextoLongo(Ctx c, string s, RectangleF r, float tam, Color cor) { using var b = new SolidBrush(cor); c.G.DrawString(s, Ctx.Fonte(tam), b, r, quebra); }
}

// ===================== Pomodoro =====================
class Pomodoro : Widget
{
    public override string Id => "pomodoro";
    public override string Nome => "Pomodoro";
    public override string Categoria => Cat.Produtividade;
    public override string Descricao => "Rodadas de foco de 25 min com pausas, no dock.";
    public override float Largura => 142;
    public override SizeF Painel => new(300, 318);
    public override string Dica => $"Pomodoro · {Hoje.Count} rodada(s) de foco hoje";

    static readonly string[] fases = ["Foco", "Pausa", "Pausa longa"];
    static readonly int[] mins = [25, 5, 15];
    static readonly Color[] cores = [Ctx.Vermelho, Ctx.Verde, Ctx.Azul];
    static List<DateTime> rodadas;                                                   // fim de cada rodada de foco
    static List<DateTime> Rodadas => rodadas ??= Cfg.Ler("pomodoro.rodadas", new List<DateTime>());
    public static List<DateTime> Hoje => Rodadas.FindAll(d => d.Date == DateTime.Today);

    int fase, ciclo; bool rodando; DateTime fim, alerta; TimeSpan resta = TimeSpan.FromMinutes(25);
    TimeSpan Resta => rodando ? fim - DateTime.Now : resta;
    float Frac => (float)(Resta.TotalMinutes / mins[fase]);
    bool Alerta => alerta > DateTime.Now;

    void Ir(int f) { fase = f; rodando = false; resta = TimeSpan.FromMinutes(mins[f]); alerta = default; }
    void Alternar() { if (rodando) resta = fim - DateTime.Now; else fim = DateTime.Now + resta; rodando = !rodando; alerta = default; }
    void Pular() => Ir(fase == 0 ? 1 : 0);

    public override void Tick()
    {
        if (!rodando || DateTime.Now < fim) return;
        if (fase == 0)
        {
            Rodadas.RemoveAll(d => d < DateTime.Today.AddDays(-7)); Rodadas.Add(DateTime.Now);
            Cfg.Por("pomodoro.rodadas", Rodadas); ciclo++;
        }
        Ir(fase > 0 ? 0 : ciclo % 4 == 0 ? 2 : 1);                                   // pausa longa a cada 4 focos
        alerta = DateTime.Now.AddSeconds(10); ProdUtil.Som();
    }

    public override void Desenhar(Ctx c, RectangleF r)
    {
        var cor = cores[fase]; RectangleF play = new(r.Right - 36, r.Y + 8, 28, 28), pular = new(play.X - 28, r.Y + 10, 24, 24);
        if (Alerta && DateTime.Now.Second % 2 == 0) c.Ret(r, Color.FromArgb(80, cor), 12);
        if (Frac < 1 || Alerta) c.Borda(RectangleF.Inflate(r, -1, -1), cor, 11, 2);   // borda colorida com a rodada em andamento
        ProdUtil.Topo(c, r, r.X + 11, fases[fase], cor, ProdUtil.Hms(Resta), r.Right - pular.X + 2, fase == 0 ? $"{ciclo % 4 + 1}/4" : null);
        if (ProdUtil.Redondo(c, pular, "\uF8AD", fase == 0 ? "Pular para a pausa" : "Pular para o foco")) Pular();
        if (ProdUtil.Redondo(c, play, rodando ? "\uF8AE" : "\uF5B0", rodando ? "Pausar" : "Iniciar", cor)) Alternar();
    }

    public override void DesenharPainel(Ctx c, RectangleF r)
    {
        var cor = cores[fase]; float w = (r.Width - 12) / 3;
        for (int i = 0; i < 3; i++) if (ProdUtil.Chip(c, new RectangleF(r.X + i * (w + 6), r.Y, w, 30), fases[i], i == fase, cores[i])) Ir(i);
        var a = new RectangleF(r.X + (r.Width - 150) / 2, r.Y + 44, 150, 150);
        if (Alerta && DateTime.Now.Second % 2 == 0) c.Circulo(RectangleF.Inflate(a, -8, -8), Color.FromArgb(50, cor));
        c.Anel(a, Frac, cor, 8);
        c.Texto(ProdUtil.Hms(Resta), new RectangleF(a.X, a.Y + 50, a.Width, 40), 34, null, P.Leve);
        c.Texto(rodando ? fases[fase] : "Pausado", new RectangleF(a.X, a.Y + 92, a.Width, 18), 12, c.T.Texto2);
        float y = a.Bottom + 14, cx = r.X + r.Width / 2;
        if (ProdUtil.Redondo(c, new RectangleF(cx - 82, y + 6, 36, 36), "\uE72C", "Recomeçar")) Ir(fase);
        if (ProdUtil.Redondo(c, new RectangleF(cx - 24, y, 48, 48), rodando ? "\uF8AE" : "\uF5B0", rodando ? "Pausar" : "Iniciar", cor)) Alternar();
        if (ProdUtil.Redondo(c, new RectangleF(cx + 46, y + 6, 36, 36), "\uF8AD", "Pular")) Pular();
        var h = Hoje;
        c.Texto(h.Count == 0 ? "Nenhuma rodada de foco hoje" : $"Hoje: {h.Count} rodada{(h.Count > 1 ? "s" : "")} · {ProdUtil.Dur(h.Count * 1500)} de foco",
            new RectangleF(r.X, r.Bottom - 38, r.Width, 18), 12.5f, null, P.Semi);
        c.Texto(string.Join("  ·  ", h.TakeLast(7).Select(d => d.ToString("HH:mm"))), new RectangleF(r.X, r.Bottom - 17, r.Width, 16), 11, c.T.Texto2);
    }
}

// ===================== Timer =====================
class TimerRegressivo : Widget
{
    public override string Id => "timer";
    public override string Nome => "Timer";
    public override string Categoria => Cat.Produtividade;
    public override string Descricao => "Contagem regressiva com um clique, com alarme.";
    public override float Largura => 136;
    public override SizeF Painel => new(300, 214);
    public override string Dica => rodando ? "Timer · acaba às " + fim.ToString("HH:mm") : Pausado ? "Timer · pausado" : "Timer";

    static readonly int[] atalhos = [1, 3, 5, 10, 15, 25, 30, 60];
    int dur; bool rodando; DateTime fim, alarme; TimeSpan resta;                     // resta > 0 = pausado
    int Dur => dur > 0 ? dur : dur = Ler("dur", 300);
    bool Pausado => !rodando && resta > TimeSpan.Zero;
    TimeSpan Resta => rodando ? fim - DateTime.Now : Pausado ? resta : TimeSpan.FromSeconds(Dur);
    bool Alarme => alarme > DateTime.Now;
    float Frac => rodando || Pausado ? (float)(Resta.TotalSeconds / Dur) : 1;
    string Tempo => Alarme ? "0:00" : ProdUtil.Hms(Resta);

    void Iniciar(int s) { dur = s; Por("dur", s); fim = DateTime.Now.AddSeconds(s); rodando = true; resta = default; alarme = default; }
    void Alternar()
    {
        if (Alarme) alarme = default;
        else if (rodando) { resta = fim - DateTime.Now; rodando = false; }
        else if (Pausado) { fim = DateTime.Now + resta; rodando = true; resta = default; }
        else Iniciar(Dur);
    }
    void Somar(int s)
    {
        if (rodando) fim = fim.AddSeconds(s) > DateTime.Now.AddSeconds(1) ? fim.AddSeconds(s) : DateTime.Now.AddSeconds(1);
        else if (Pausado) resta = TimeSpan.FromSeconds(Math.Max(1, resta.TotalSeconds + s));
        else { dur = Math.Clamp(Dur + s, 60, 86400); Por("dur", dur); }
    }

    public override void Tick()
    {
        if (rodando && DateTime.Now >= fim) { rodando = false; alarme = DateTime.Now.AddSeconds(10); }
        if (Alarme && DateTime.Now.Second % 2 == 0) ProdUtil.Som();                    // toca por 10 s ou até parar
    }

    public override void Desenhar(Ctx c, RectangleF r)
    {
        var play = new RectangleF(r.Right - 36, r.Y + 8, 28, 28);
        if (Alarme && DateTime.Now.Second % 2 == 0) c.Ret(r, Color.FromArgb(80, Ctx.Azul), 12);
        if (rodando || Pausado || Alarme) c.Borda(RectangleF.Inflate(r, -1, -1), Ctx.Azul, 11, 2);
        ProdUtil.Topo(c, r, r.X + 11, Alarme ? "Acabou!" : "Timer", Ctx.Azul, Tempo, r.Right - play.X + 2);
        if (ProdUtil.Redondo(c, play, Alarme ? "\uEA8F" : rodando ? "\uF8AE" : "\uF5B0", Alarme ? "Parar alarme" : rodando ? "Pausar" : "Iniciar", Ctx.Azul)) Alternar();
    }

    public override void DesenharPainel(Ctx c, RectangleF r)
    {
        c.Texto(Tempo, new RectangleF(r.X, r.Y, r.Width, 50), 42, Alarme ? Ctx.Azul : null, P.Leve);
        c.Barra(new RectangleF(r.X + 50, r.Y + 56, r.Width - 100, 4), rodando || Pausado ? Frac : 0, Ctx.Azul);
        float w = (r.Width - 18) / 4;
        for (int i = 0; i < 8; i++)
            if (ProdUtil.Chip(c, new RectangleF(r.X + i % 4 * (w + 6), r.Y + 74 + i / 4 * 40, w, 34), atalhos[i] + " min", Dur == atalhos[i] * 60, Ctx.Azul)) Iniciar(atalhos[i] * 60);
        float y = r.Bottom - 52, cx = r.X + r.Width / 2;
        if (ProdUtil.Chip(c, new RectangleF(cx - 104, y + 9, 58, 34), "−1 min")) Somar(-60);
        if (ProdUtil.Redondo(c, new RectangleF(cx - 26, y, 52, 52), Alarme ? "\uEA8F" : rodando ? "\uF8AE" : "\uF5B0", Alarme ? "Parar alarme" : rodando ? "Pausar" : "Iniciar", Ctx.Azul)) Alternar();
        if (ProdUtil.Chip(c, new RectangleF(cx + 46, y + 9, 58, 34), "+1 min")) Somar(60);
        if ((rodando || Pausado || Alarme) && ProdUtil.Redondo(c, new RectangleF(r.Right - 34, y + 9, 34, 34), "\uE71A", "Parar")) { rodando = false; resta = default; alarme = default; }
    }
}

// ===================== Cronômetro =====================
class Cronometro : Widget
{
    public override string Id => "cronometro";
    public override string Nome => "Cronômetro";
    public override string Categoria => Cat.Produtividade;
    public override string Descricao => "Inicie, pause e marque voltas pelo dock.";
    public override float Largura => 148;
    public override SizeF Painel => new(300, 320);

    readonly Stopwatch sw = new(); readonly List<TimeSpan> voltas = [];             // tempo total ao marcar cada volta
    float rol;
    static string Fmt(TimeSpan t, bool cs = false) => t.ToString(t.TotalHours >= 1 ? @"h\:mm\:ss" : @"m\:ss") + (cs ? "," + (t.Milliseconds / 10).ToString("00") : "");
    void Alternar() { if (sw.IsRunning) sw.Stop(); else sw.Start(); }
    void Volta() { if (sw.IsRunning) voltas.Add(sw.Elapsed); else { sw.Reset(); voltas.Clear(); rol = 0; } }   // parado: zera

    public override void Desenhar(Ctx c, RectangleF r)
    {
        var t = sw.Elapsed; bool z = t > TimeSpan.Zero; RectangleF play = new(r.Right - 36, r.Y + 8, 28, 28), volta = new(play.X - 28, r.Y + 10, 24, 24);
        ProdUtil.Topo(c, r, r.X + 11, voltas.Count > 0 ? $"Volta {voltas.Count + 1}" : "Cronômetro", Ctx.Laranja, Fmt(t), r.Right - (z ? volta.X : play.X) + 2);
        if (z && ProdUtil.Redondo(c, volta, sw.IsRunning ? "\uE7C1" : "\uE72C", sw.IsRunning ? "Marcar volta" : "Zerar")) Volta();   // volta ou zerar
        if (ProdUtil.Redondo(c, play, sw.IsRunning ? "\uF8AE" : "\uF5B0", sw.IsRunning ? "Pausar" : "Iniciar", Ctx.Laranja)) Alternar();
    }

    public override void DesenharPainel(Ctx c, RectangleF r)
    {
        if (sw.IsRunning) c.Pedir();                                                    // centésimos correndo
        var t = sw.Elapsed;
        c.Texto(Fmt(t, true), new RectangleF(r.X, r.Y, r.Width, 52), 42, null, P.Leve);
        float cx = r.X + r.Width / 2, y = r.Y + 62;
        if (ProdUtil.Redondo(c, new RectangleF(cx - 66, y, 52, 52), sw.IsRunning ? "\uE7C1" : "\uE72C", sw.IsRunning ? "Marcar volta" : "Zerar")) Volta();
        if (ProdUtil.Redondo(c, new RectangleF(cx + 14, y, 52, 52), sw.IsRunning ? "\uF8AE" : "\uF5B0", sw.IsRunning ? "Pausar" : "Iniciar", Ctx.Laranja)) Alternar();
        // voltas: parciais (a última é a volta em andamento); a mais rápida em verde e a mais lenta em vermelho
        var parc = voltas.Select((v, i) => v - (i > 0 ? voltas[i - 1] : TimeSpan.Zero)).ToList();
        TimeSpan min = voltas.Count > 1 ? parc.Min() : TimeSpan.Zero, max = voltas.Count > 1 ? parc.Max() : TimeSpan.Zero;
        if (t > TimeSpan.Zero) parc.Add(t - (voltas.Count > 0 ? voltas[^1] : TimeSpan.Zero));
        var area = new RectangleF(r.X, y + 66, r.Width, r.Bottom - y - 66);
        if (parc.Count == 0) c.Texto("As voltas aparecem aqui", area, 12.5f, c.T.Texto2);
        ProdUtil.Lista(c, area, ref rol, parc.Count, 30, (i, q) =>
        {
            int k = parc.Count - 1 - i;                                                 // mais recente em cima
            Color? cor = k < voltas.Count && voltas.Count > 1 ? parc[k] == min ? Ctx.Verde : parc[k] == max ? Ctx.Vermelho : null : null;
            c.Ret(new RectangleF(q.X, q.Bottom - 1, q.Width, 1), c.T.Borda);
            c.Texto($"Volta {k + 1}", new RectangleF(q.X + 4, q.Y, 90, q.Height), 13, cor ?? c.T.Texto, h: Al.Ini);
            c.Texto(Fmt(parc[k], true), new RectangleF(q.X + 90, q.Y, 100, q.Height), 13, cor ?? c.T.Texto, P.Semi, Al.Fim);
            c.Texto(Fmt(k < voltas.Count ? voltas[k] : t, true), new RectangleF(q.X, q.Y, q.Width - 4, q.Height), 12, c.T.Texto2, h: Al.Fim);
        });
    }
}

// ===================== Tarefas =====================
class ProdTarefa { public string T { get; set; } public bool F { get; set; } }
class Tarefas : Widget
{
    public override string Id => "tarefas";
    public override string Nome => "Tarefas";
    public override string Categoria => Cat.Produtividade;
    public override string Descricao => "Sua próxima tarefa; marque como feita no dock.";
    public override float Largura => 200;
    public override SizeF Painel => new(320, 330);
    public override string Dica => L.Count == 0 ? "Tarefas" : $"Tarefas · {L.Count(t => t.F)} de {L.Count} feitas";

    List<ProdTarefa> l; float rol;
    List<ProdTarefa> L => l ??= Ler("lista", new List<ProdTarefa>());
    void Salvar() => Por("lista", L);

    public override void Desenhar(Ctx c, RectangleF r)
    {
        var prox = L.Find(t => !t.F); int feitas = L.Count(t => t.F);
        RectangleF a = new(r.X + 7, r.Y + 7, 30, 30), chk = new(a.Right + 7, r.Y + 12, 20, 20);
        c.Anel(a, L.Count == 0 ? 0 : (float)feitas / L.Count, prox == null && L.Count > 0 ? Ctx.Verde : Ctx.Azul, 3);   // anel: feitas; número: abertas
        c.Texto((L.Count - feitas).ToString(), a, 13, null, P.Negrito);
        bool s = prox != null && c.Sobre(chk);
        if (prox != null && c.Botao(chk, "Marcar como feita", 10)) { prox.F = true; Salvar(); }
        c.Icone(prox != null && !s ? "\uECCA" : L.Count > 0 ? "\uEC61" : "\uE710", chk, L.Count > 0 ? 17 : 13, s || prox == null && L.Count > 0 ? Ctx.Verde : c.T.Texto2);
        c.Texto(prox?.T ?? (L.Count > 0 ? "Tudo feito!" : "Adicionar tarefa"), new RectangleF(chk.Right + 7, r.Y, r.Right - chk.Right - 15, r.Height), 12, prox == null ? c.T.Texto2 : null, P.Semi, Al.Ini);
    }

    public override void DesenharPainel(Ctx c, RectangleF r)
    {
        int feitas = L.Count(t => t.F);
        c.Texto("Tarefas", new RectangleF(r.X, r.Y, 200, 24), 16, null, P.Semi, Al.Ini);
        if (L.Count > 0) c.Texto($"{feitas} de {L.Count} feitas", new RectangleF(r.X, r.Y, r.Width, 24), 12, c.T.Texto2, h: Al.Fim);
        var nova = c.Entrada(new RectangleF(r.X, r.Y + 32, r.Width, 36), "tarefa", "Adicionar tarefa e Enter", out bool ok, "", true);
        if (ok && nova.Trim() != "") { L.Add(new ProdTarefa { T = nova.Trim() }); Salvar(); }
        float fim = r.Bottom;
        if (feitas > 0)
        {
            fim -= 30; var q = new RectangleF(r.Right - 130, r.Bottom - 24, 130, 24);
            if (c.Botao(q)) { L.RemoveAll(t => t.F); Salvar(); }
            c.Texto("Limpar concluídas", q, 12, c.T.Destaque, P.Semi);
        }
        var lista = L.OrderBy(t => t.F).ToList();                                       // abertas primeiro
        if (lista.Count == 0) c.Texto("Nenhuma tarefa ainda", new RectangleF(r.X, r.Y + 76, r.Width, 160), 13, c.T.Texto2);
        ProdUtil.Lista(c, new RectangleF(r.X, r.Y + 78, r.Width, fim - r.Y - 78), ref rol, lista.Count, 34, (i, q) =>
        {
            var t = lista[i]; var chk = new RectangleF(q.X + 2, q.Y + 5, 24, 24); var lixo = new RectangleF(q.Right - 28, q.Y + 5, 24, 24);
            if (c.Sobre(q)) { if (c.Botao(lixo, "Apagar")) { L.Remove(t); Salvar(); } c.Icone("\uE74D", lixo, 12, c.T.Texto2); }
            if (c.Botao(chk, t.F ? "Desmarcar" : "Marcar como feita", 12)) { t.F = !t.F; Salvar(); }
            c.Icone(t.F ? "\uEC61" : "\uECCA", chk, 17, t.F ? Ctx.Verde : c.T.Texto2);
            var tx = new RectangleF(chk.Right + 8, q.Y, q.Width - 66, q.Height);
            c.Texto(t.T, tx, 13, t.F ? c.T.Texto2 : c.T.Texto, h: Al.Ini);
            if (t.F) c.Linha(new PointF(tx.X, q.Y + 17.5f), new PointF(tx.X + Math.Min(c.Medir(t.T, 13).Width, tx.Width), q.Y + 17.5f), c.T.Texto2, 1);
        });
    }
}

// ===================== Notas =====================
class ProdNota { public string T { get; set; } public DateTime D { get; set; } }
class Notas : Widget
{
    public override string Id => "notas";
    public override string Nome => "Notas";
    public override string Categoria => Cat.Produtividade;
    public override string Descricao => "Sua nota mais recente; um clique para editar.";
    public override float Largura => 196;
    public override SizeF Painel => new(320, 330);

    List<ProdNota> l; ProdNota edit; bool abrir; float rol;
    List<ProdNota> L => l ??= Ler("lista", new List<ProdNota>());                    // mais recente primeiro
    void Salvar() => Por("lista", L);
    static string Quando(DateTime d) => d.Date == DateTime.Today ? "hoje, " + d.ToString("HH:mm") : d.Date == DateTime.Today.AddDays(-1) ? "ontem, " + d.ToString("HH:mm") : d.ToString("dd 'de' MMM", ProdUtil.BR);
    void Editar(Ctx c, ProdNota n) { edit = n; if (c.J != null) { c.J.Foco = "nota"; c.J.Buffer = n?.T ?? ""; } }
    public void Receber(string t) { L.Insert(0, new ProdNota { T = t, D = DateTime.Now }); Salvar(); }   // nota aceita de um colega

    // Título até o primeiro ". " ou ": " e o resto como prévia; sem resto, a data.
    static (string, string) Partes(ProdNota n) { var m = Regex.Match(n.T, @"[.:!?]\s+"); return m.Success && m.Index > 0 && m.Index + m.Length < n.T.Length ? (n.T[..m.Index], n.T[(m.Index + m.Length)..]) : (n.T, Quando(n.D)); }

    public override void Desenhar(Ctx c, RectangleF r)
    {
        if (c.Clique is PointF p && c.BotaoClique == MouseButtons.Left && r.Contains(p)) abrir = true;   // o card abre já editando
        RectangleF ic = new(r.X + 6, r.Y + 6, 32, 32), ed = new(r.Right - 34, r.Y + 9, 26, 26);
        c.IconeApp(ic, Ctx.Amarelo, "\uE70B");
        c.Circulo(ed, Color.FromArgb(c.Sobre(ed) ? 44 : 24, c.T.Texto)); c.Icone("\uE70F", ed, 11);
        var (tit, prev) = L.Count > 0 ? Partes(L[0]) : ("Nova nota", "Sem notas ainda");
        float x = ic.Right + 8, w = ed.X - x - 4;
        c.Texto(tit, new RectangleF(x, r.Y + 5, w, 18), 13, null, P.Negrito, Al.Ini);
        c.Texto(prev, new RectangleF(x, r.Y + 23, w, 15), 11, c.T.Texto2, h: Al.Ini);
    }

    public override void DesenharPainel(Ctx c, RectangleF r)
    {
        if (abrir && c.J != null) { abrir = false; Editar(c, L.FirstOrDefault()); }
        c.Texto(edit != null ? "Editar nota" : "Nova nota", new RectangleF(r.X, r.Y, 200, 24), 16, null, P.Semi, Al.Ini);
        var nv = new RectangleF(r.Right - 26, r.Y, 26, 26);
        if (edit != null) { if (c.Botao(nv, "Nova nota")) Editar(c, null); c.Icone("\uE710", nv, 13); }
        if (NotasColegas.Pedidos.Count is var np and > 0)                                  // pedidos de colegas esperando resposta
        {
            var pq = new RectangleF(r.Right - 132, r.Y, 98, 26); c.Ret(pq, c.T.Destaque, 13);
            c.Texto(np == 1 ? "1 pedido" : $"{np} pedidos", pq, 12, Color.White, P.Semi);
            if (c.Clicou(pq)) NotasJanela.Mostrar();
        }
        var t = c.Entrada(new RectangleF(r.X, r.Y + 32, r.Width, 36), "nota", "Escreva e tecle Enter", out bool ok, edit?.T ?? "");
        if (ok)                                                                          // salvar (vazia apaga)
        {
            if (edit != null) L.Remove(edit);
            if (t.Trim() != "") L.Insert(0, new ProdNota { T = t.Trim(), D = DateTime.Now });
            edit = null; Salvar();
        }
        var lista = L.ToList(); ProdNota apagar = null;
        if (lista.Count == 0) c.Texto("Nenhuma nota ainda", new RectangleF(r.X, r.Y + 76, r.Width, 160), 13, c.T.Texto2);
        ProdUtil.Lista(c, new RectangleF(r.X, r.Y + 78, r.Width, r.Height - 78), ref rol, lista.Count, 66, (i, q) =>
        {
            var n = lista[i]; var cx = new RectangleF(q.X, q.Y + 2, q.Width, q.Height - 6); var lixo = new RectangleF(q.Right - 30, q.Y + 8, 24, 24);
            var env = new RectangleF(q.Right - 58, q.Y + 8, 24, 24);
            c.Ret(cx, n == edit ? Color.FromArgb(50, c.T.Destaque) : Color.FromArgb(c.Sobre(cx) ? 30 : 16, c.T.Texto), 10);
            if (c.Sobre(q))
            {
                if (c.Botao(lixo, "Apagar nota")) apagar = n; c.Icone("\uE74D", lixo, 12, c.T.Texto2);
                if (c.Botao(env, "Enviar para um colega")) NotasJanela.Mostrar(n.T); c.Icone("\uE724", env, 12, c.T.Texto2);
            }
            if (c.Clicou(cx)) Editar(c, n);
            ProdUtil.TextoLongo(c, n.T, new RectangleF(cx.X + 10, cx.Y + 6, cx.Width - 72, 34), 12.5f, c.T.Texto);
            c.Texto(Quando(n.D), new RectangleF(cx.X + 10, cx.Bottom - 18, 150, 14), 10.5f, c.T.Texto2, h: Al.Ini);
        });
        if (apagar != null) { L.Remove(apagar); if (edit == apagar) Editar(c, null); Salvar(); }
    }
}

// ===================== Tempo de tela (rastreio compartilhado com a Linha do dia) =====================
class ProdTelaApp { public string Nome { get; set; } public int Tipo { get; set; } }
class ProdTelaDados
{
    public Dictionary<string, Dictionary<string, int[]>> Dias { get; set; } = [];   // "aaaa-mm-dd" → exe → segundos em cada hora
    public Dictionary<string, ProdTelaApp> Apps { get; set; } = [];                // exe → nome amigável e tipo
}
static class ProdTela
{
    public static ProdTelaDados D;
    public static readonly string[] Tipos = ["Navegador", "Código", "Chat", "Mídia", "Jogos", "Outros"];
    public static readonly Color[] Cores = [Ctx.Azul, Ctx.Roxo, Ctx.Verde, Ctx.Laranja, Ctx.Ciano, Color.FromArgb(142, 142, 147)];
    static readonly string[][] exes =
    [
        ["chrome", "msedge", "firefox", "brave", "opera", "vivaldi", "arc", "iexplore", "librewolf", "waterfox", "zen", "thorium", "browser"],
        ["code", "devenv", "cursor", "windsurf", "zed", "rider", "idea", "pycharm", "webstorm", "clion", "goland", "phpstorm", "datagrip", "studio64",
         "sublime_text", "notepad++", "windowsterminal", "cmd", "powershell", "pwsh", "mintty", "nvim", "gvim", "githubdesktop"],
        ["whatsapp", "telegram", "discord", "slack", "teams", "ms-teams", "signal", "zoom", "skype", "messenger", "outlook", "olk", "thunderbird", "claude", "chatgpt"],
        ["spotify", "vlc", "mpc-hc", "mpv", "wmplayer", "applemusic", "itunes", "potplayer", "foobar2000", "aimp", "netflix", "obs64", "microsoft.media.player",
         "video.ui", "deezer", "tidal", "plex", "stremio"],
        ["steam", "epicgameslauncher", "galaxyclient", "battle.net", "riotclient", "leagueclient", "eadesktop", "ubisoftconnect", "upc", "xboxpcapp", "minecraft", "roblox"],
    ];
    static readonly string[] pastasJogos = [@"\steamapps\", @"\Epic Games\", @"\XboxGames\", @"\Riot Games\", @"\GOG Galaxy\Games\", @"\EA Games\"];
    static nint janela; static string exe; static long ultimo; static int minuto = -1;

    static void Carregar()
    {
        if (D != null) return;
        try { D = JsonSerializer.Deserialize<ProdTelaDados>(File.ReadAllText(Cfg.Arquivo("tempo.json"))); } catch { }
        D ??= new();
        AppDomain.CurrentDomain.ProcessExit += (_, _) => Salvar();
    }

    // A cada segundo: soma 1 s ao app em primeiro plano, se o PC não estiver ocioso.
    public static void Contar()
    {
        Carregar();
        long t = Environment.TickCount64; if (t - ultimo < 500) return; ultimo = t;    // os dois widgets chamam: conta uma vez
        if (!Cfg.D.Widgets.Contains("tempo_tela") && !Cfg.D.Widgets.Contains("linha_do_dia") || W.Ocioso() >= 120) return;
        var fg = W.GetForegroundWindow(); if (fg == 0) return;
        if (fg != janela)
        {
            janela = fg; var uwp = W.FindWindowEx(fg, 0, "Windows.UI.Core.CoreWindow", null);   // apps da Loja ficam dentro do ApplicationFrameHost
            W.GetWindowThreadProcessId(uwp != 0 ? uwp : fg, out uint pid);
            var cam = W.Caminho(pid); exe = Path.GetFileNameWithoutExtension(cam).ToLowerInvariant();
            if (exe != "" && !D.Apps.ContainsKey(exe)) D.Apps[exe] = new() { Nome = NomeAmigavel(cam), Tipo = Tipo(exe, cam) };
        }
        if (string.IsNullOrEmpty(exe)) return;
        var agora = DateTime.Now; var k = agora.ToString("yyyy-MM-dd");
        if (!D.Dias.TryGetValue(k, out var dia)) D.Dias[k] = dia = [];
        if (!dia.TryGetValue(exe, out var hs)) dia[exe] = hs = new int[24];
        hs[agora.Hour]++;
        if (agora.Minute != minuto) { if (minuto >= 0) Salvar(); minuto = agora.Minute; }   // grava a cada minuto
    }

    static void Salvar()
    {
        if (D == null || ProdUtil.Previa) return;
        var lim = DateTime.Today.AddDays(-6).ToString("yyyy-MM-dd");                    // guarda 7 dias
        foreach (var k in D.Dias.Keys.Where(k => string.CompareOrdinal(k, lim) < 0).ToList()) D.Dias.Remove(k);
        try { File.WriteAllText(Cfg.Arquivo("tempo.json"), JsonSerializer.Serialize(D)); } catch { }
    }

    static string NomeAmigavel(string cam)
    {
        try { var v = FileVersionInfo.GetVersionInfo(cam); var n = string.IsNullOrWhiteSpace(v.FileDescription) ? v.ProductName : v.FileDescription; if (!string.IsNullOrWhiteSpace(n)) return n.Trim(); } catch { }
        return Path.GetFileNameWithoutExtension(cam);
    }
    static int Tipo(string exe, string cam)
    {
        if (Array.Exists(pastasJogos, p => cam.Contains(p, StringComparison.OrdinalIgnoreCase))) return 4;
        int i = Array.FindIndex(exes, l => Array.Exists(l, n => exe.StartsWith(n)));
        return i < 0 ? 5 : i;
    }

    // Segundos por tipo [tipo, hora] num dia.
    public static int[,] PorTipo(DateTime d)
    {
        var t = new int[6, 24];
        if (D != null && D.Dias.TryGetValue(d.ToString("yyyy-MM-dd"), out var dia))
            foreach (var (e, hs) in dia) { int k = D.Apps.TryGetValue(e, out var a) ? a.Tipo : 5; for (int h = 0; h < 24; h++) t[k, h] += hs[h]; }
        return t;
    }
    public static float[] Horas(DateTime d) { var t = PorTipo(d); var v = new float[24]; for (int h = 0; h < 24; h++) for (int k = 0; k < 6; k++) v[h] += t[k, h]; return v; }
    public static List<(string nome, int seg, int tipo)> Ranking(IEnumerable<DateTime> dias)
    {
        var s = new Dictionary<string, int>();
        foreach (var d in dias)
            if (D != null && D.Dias.TryGetValue(d.ToString("yyyy-MM-dd"), out var dia)) foreach (var (e, hs) in dia) s[e] = s.GetValueOrDefault(e) + hs.Sum();
        return s.Select(kv => D.Apps.TryGetValue(kv.Key, out var a) ? (a.Nome, kv.Value, a.Tipo) : (kv.Key, kv.Value, 5)).OrderByDescending(x => x.Item2).ToList();
    }
}

class TempoTela : Widget
{
    public override string Id => "tempo_tela";
    public override string Nome => "Tempo de tela";
    public override string Categoria => Cat.Produtividade;
    public override string Descricao => "Seu tempo no PC hoje, hora a hora e por app.";
    public override float Largura => 180;
    public override SizeF Painel => new(340, 340);

    int aba, dia = -1; float rol;                                                    // aba 0 = hoje, 1 = semana; dia escolhido na semana
    public override void Tick() => ProdTela.Contar();

    public override void Desenhar(Ctx c, RectangleF r)
    {
        var h = ProdTela.Horas(DateTime.Today);
        c.Icone("\uF182", new RectangleF(r.X + 6, r.Y + 7, 30, 30), 24, Ctx.Azul);
        ProdUtil.Topo(c, r, r.X + 42, "Tempo de tela", null, ProdTela.D == null ? "—" : ProdUtil.Dur(h.Sum()), 62);
        ProdUtil.Barras(c, new RectangleF(r.Right - 58, r.Y + 13, 50, 20), h, 3600, DateTime.Now.Hour);
    }

    public override void DesenharPainel(Ctx c, RectangleF r)
    {
        var hoje = DateTime.Today; var dias = Enumerable.Range(0, 7).Select(i => hoje.AddDays(i - 6)).ToArray();
        if (ProdUtil.Chip(c, new RectangleF(r.Right - 146, r.Y, 70, 28), "Hoje", aba == 0)) { aba = 0; rol = 0; }
        if (ProdUtil.Chip(c, new RectangleF(r.Right - 72, r.Y, 72, 28), "Semana", aba == 1)) { aba = 1; dia = -1; rol = 0; }
        var sel = aba == 0 ? new[] { hoje } : dia >= 0 ? new[] { dias[dia] } : dias;
        c.Texto(ProdUtil.Dur(sel.Sum(d => ProdTela.Horas(d).Sum())), new RectangleF(r.X, r.Y - 3, 180, 26), 20, null, P.Semi, Al.Ini);
        c.Texto(aba == 0 ? "Hoje" : dia >= 0 ? ProdUtil.Maiuscula(dias[dia].ToString("dddd, dd/MM", ProdUtil.BR)) : "Últimos 7 dias", new RectangleF(r.X, r.Y + 23, 200, 16), 11.5f, c.T.Texto2, h: Al.Ini);
        var g = new RectangleF(r.X, r.Y + 52, r.Width, 78);
        if (aba == 0)
        {
            ProdUtil.Barras(c, g, ProdTela.Horas(hoje), 3600, DateTime.Now.Hour);
            for (int i = 0; i < 24; i += 6) c.Texto(i + "h", new RectangleF(g.X + g.Width * i / 24 + 1, g.Bottom + 4, 30, 14), 10.5f, c.T.Texto2, h: Al.Ini);
        }
        else
        {
            var v = dias.Select(d => ProdTela.Horas(d).Sum()).ToArray(); float w = g.Width / 7;
            ProdUtil.Barras(c, g, v, Math.Max(3600, v.Max()), dia >= 0 ? dia : 6);
            for (int i = 0; i < 7; i++)
            {
                var q = new RectangleF(g.X + i * w, g.Y, w, g.Height + 20);
                if (c.Clicou(q)) { dia = dia == i ? -1 : i; rol = 0; }                  // clique num dia: apps daquele dia
                if (c.Sobre(q)) c.Dica = ProdUtil.Dur(v[i]);
                c.Texto(dias[i].ToString("ddd", ProdUtil.BR)[..3], new RectangleF(q.X, g.Bottom + 4, w, 14), 10.5f, i == dia ? c.T.Texto : c.T.Texto2, i == dia ? P.Semi : P.Normal);
            }
        }
        var apps = ProdTela.Ranking(sel);
        var area = new RectangleF(r.X, g.Bottom + 28, r.Width, r.Bottom - g.Bottom - 28);
        if (apps.Count == 0) c.Texto("Sem dados ainda", area, 12.5f, c.T.Texto2);
        ProdUtil.Lista(c, area, ref rol, apps.Count, 32, (i, q) =>
        {
            var (nome, s, tipo) = apps[i];
            c.Texto(nome, new RectangleF(q.X, q.Y + 2, q.Width - 70, 18), 12.5f, null, h: Al.Ini);
            c.Texto(ProdUtil.Dur(s), new RectangleF(q.X, q.Y + 2, q.Width, 18), 12, c.T.Texto2, h: Al.Fim);
            c.Barra(new RectangleF(q.X, q.Y + 22, q.Width, 4), s / (float)apps[0].seg, ProdTela.Cores[tipo]);
        });
    }
}

// ===================== Linha do dia =====================
class LinhaDoDia : Widget
{
    public override string Id => "linha_do_dia";
    public override string Nome => "Linha do dia";
    public override string Categoria => Cat.Produtividade;
    public override string Descricao => "Seu dia numa linha: apps por tipo, focos e o sol.";
    public override float Largura => 236;
    public override SizeF Painel => new(380, 262);
    public override void Tick() => ProdTela.Contar();
    public override void Desenhar(Ctx c, RectangleF r)
    {
        var h = DateTime.Today; int n = Pomodoro.Hoje.Count; string ro = $"{n} rodada{(n == 1 ? "" : "s")}";
        c.Texto(ProdUtil.Maiuscula(h.ToString("ddd", ProdUtil.BR).TrimEnd('.')) + " " + h.Day + " " + h.ToString("MMM", ProdUtil.BR).TrimEnd('.'), new RectangleF(r.X + 10, r.Y + 3, 90, 15), 11.5f, null, P.Negrito, Al.Ini);
        c.Texto(ro, new RectangleF(r.X, r.Y + 3, r.Width - 10, 15), 10.5f, Ctx.Vermelho, h: Al.Fim);   // "6h 5m no PC · 4 rodadas"
        c.Texto($"{ProdUtil.Dur(ProdTela.Horas(h).Sum())} no PC ·", new RectangleF(r.X + 100, r.Y + 3, r.Width - 113 - c.Medir(ro, 10.5f).Width, 15), 10.5f, c.T.Texto2, h: Al.Fim);
        Linha(c, new RectangleF(r.X + 10, r.Y + 22, r.Width - 20, 13), false);
    }

    public override void DesenharPainel(Ctx c, RectangleF r)
    {
        var t = ProdTela.PorTipo(DateTime.Today); int focos = Pomodoro.Hoje.Count; double total = 0;
        foreach (var s in t) total += s;
        c.Texto("Linha do dia", new RectangleF(r.X, r.Y, 200, 24), 16, null, P.Semi, Al.Ini);
        c.Texto($"{ProdUtil.Dur(total)} no PC · {focos} rodada{(focos == 1 ? "" : "s")}", new RectangleF(r.X, r.Y, r.Width, 24), 12, c.T.Texto2, h: Al.Fim);
        Linha(c, new RectangleF(r.X, r.Y + 58, r.Width, 86), true);
        for (int k = 0; k < 7; k++)                                                     // legenda: tipos + foco
        {
            var q = new RectangleF(r.X + k % 4 * (r.Width / 4), r.Y + 186 + k / 4 * 40, r.Width / 4, 36);
            c.Circulo(new RectangleF(q.X, q.Y + 4, 8, 8), k < 6 ? ProdTela.Cores[k] : Ctx.Vermelho);
            c.Texto(k < 6 ? ProdTela.Tipos[k] : "Foco", new RectangleF(q.X + 12, q.Y, q.Width - 14, 16), 11, c.T.Texto2, h: Al.Ini);
            double s = k == 6 ? focos * 1500 : 0; for (int h = 0; k < 6 && h < 24; h++) s += t[k, h];
            c.Texto(ProdUtil.Dur(s), new RectangleF(q.X + 12, q.Y + 16, q.Width - 14, 18), 13, null, P.Semi, Al.Ini);
        }
    }

    // A linha: noite sombreada, barras por hora empilhadas por tipo, rodadas de foco e a hora atual.
    static void Linha(Ctx c, RectangleF g, bool grande)
    {
        float X(double h) => g.X + g.Width * (float)Math.Clamp(h / 24, 0, 1);
        if (TimeSpan.TryParse(Cfg.Ler("clima.nascer", ""), out var na) && TimeSpan.TryParse(Cfg.Ler("clima.por", ""), out var po))
        {
            var noite = Color.FromArgb(18, c.T.Texto);
            if (grande) c.Ret(RectangleF.FromLTRB(g.X, g.Y, X(na.TotalHours), g.Bottom), noite, 3);
            if (grande) c.Ret(RectangleF.FromLTRB(X(po.TotalHours), g.Y, g.Right, g.Bottom), noite, 3);
            foreach (var s in new[] { na, po })
            {
                float x = X(s.TotalHours);
                if (!grande) { c.Circulo(new RectangleF(x - 2, g.Y - 6, 4, 4), Ctx.Amarelo); continue; }
                c.Ret(new RectangleF(x - 0.5f, g.Y - 6, 1, g.Height + 6), Color.FromArgb(120, Ctx.Amarelo));
                c.Icone(s == na ? "\uE706" : "\uE708", new RectangleF(x - 22, g.Y - 24, 18, 16), 12, Ctx.Amarelo);
                c.Texto(s.ToString(@"hh\:mm"), new RectangleF(x - 2, g.Y - 24, 40, 16), 11, c.T.Texto2, h: Al.Ini);
            }
        }
        var t = ProdTela.PorTipo(DateTime.Today); float w = g.Width / 24, bw = w * 0.8f;
        for (int h = 0; h < 24; h++)
        {
            float x = g.X + h * w + w * 0.1f, y = g.Bottom;
            c.Ret(new RectangleF(x, g.Bottom - 1.5f, bw, 1.5f), Color.FromArgb(50, c.T.Texto));
            for (int k = 0; k < 6; k++)
            {
                float a = Math.Min(g.Height * t[k, h] / 3600f, y - g.Y); if (a < 0.5f) continue;
                c.Ret(new RectangleF(x, y - a, bw, a), ProdTela.Cores[k]); y -= a;
            }
        }
        float lane = g.Bottom + (grande ? 5 : 2), lh = grande ? 5 : 2.5f, agora = X(DateTime.Now.TimeOfDay.TotalHours);
        foreach (var f in Pomodoro.Hoje)
        {
            float x1 = X(f.TimeOfDay.TotalHours - 25 / 60.0), x2 = X(f.TimeOfDay.TotalHours);
            c.Ret(new RectangleF(x1, lane, Math.Max(3, x2 - x1), lh), Ctx.Vermelho, lh / 2);
        }
        c.Ret(new RectangleF(agora - 0.75f, g.Y - 3, 1.5f, g.Height + lh + 5), c.T.Destaque);      // hora atual com bolinha embaixo
        c.Circulo(new RectangleF(agora - 2.25f, lane + lh, 4.5f, 4.5f), c.T.Destaque);
        if (grande) for (int h = 3; h < 24; h += 3) c.Texto(h + "h", new RectangleF(X(h) - 15, lane + lh + 3, 30, 12), 10.5f, c.T.Texto2);
    }
}

// ===================== Calendário =====================
class Calendario : Widget
{
    public override string Id => "calendario";
    public override string Nome => "Calendário";
    public override string Categoria => Cat.Produtividade;
    public override string Descricao => "A data de hoje; abra para ver o mês.";
    public override float Largura => 168;
    public override SizeF Painel => new(294, 296);
    public override string Dica => ProdUtil.Maiuscula(DateTime.Today.ToString("D", ProdUtil.BR));
    DateTime mes;
    static DateTime MesAtual => new(DateTime.Today.Year, DateTime.Today.Month, 1);

    public override void Desenhar(Ctx c, RectangleF r)
    {
        if (c.Clique is PointF p && r.Contains(p)) mes = MesAtual;                      // o card abre no mês atual
        var h = DateTime.Today; var q = new RectangleF(r.X + 6, r.Y + 5, 34, 34);    // folhinha: dia da semana e dia
        c.Ret(q, Color.FromArgb(22, c.T.Texto), 9);
        c.Texto(h.ToString("ddd", ProdUtil.BR).TrimEnd('.').ToUpper(), new RectangleF(q.X, q.Y + 3, q.Width, 11), 8.5f, Ctx.Vermelho, P.Semi);
        c.Texto(h.Day.ToString(), new RectangleF(q.X, q.Y + 13, q.Width, 20), 17);
        float x = q.Right + 8, w = r.Right - x - 8; var ic = new RectangleF(x, r.Y + 9, 14, 14);
        c.IconeApp(ic, Ctx.Azul, "\uE787");
        c.Texto(ProdUtil.Maiuscula(h.ToString("MMMM", ProdUtil.BR)), new RectangleF(ic.Right + 5, r.Y + 5, w - 19, 21), 13.5f, null, P.Negrito, Al.Ini);
        c.Texto(ProdUtil.Maiuscula(h.ToString("dddd", ProdUtil.BR)) + ", " + h.Year, new RectangleF(x, r.Y + 25, w, 15), 11, c.T.Texto2, h: Al.Ini);
    }

    public override void DesenharPainel(Ctx c, RectangleF r)
    {
        var hoje = DateTime.Today; if (mes == default) mes = MesAtual;
        mes = mes.AddMonths(-(int)Math.Round(c.Roda(r)));                               // roda do mouse troca o mês
        c.Texto(ProdUtil.Maiuscula(mes.ToString("MMMM yyyy", ProdUtil.BR)), new RectangleF(r.X + 4, r.Y, 170, 28), 17, null, P.Semi, Al.Ini);
        RectangleF ant = new(r.Right - 116, r.Y, 28, 28), hj = new(r.Right - 84, r.Y, 52, 28), prox = new(r.Right - 28, r.Y, 28, 28);
        if (c.Botao(ant, "Mês anterior")) mes = mes.AddMonths(-1);
        c.Icone("\uE76B", ant, 12);
        if (ProdUtil.Chip(c, hj, "Hoje")) mes = MesAtual;
        if (c.Botao(prox, "Próximo mês")) mes = mes.AddMonths(1);
        c.Icone("\uE76C", prox, 12);
        float w = r.Width / 7, y = r.Y + 40;
        string[] sem = ["D", "S", "T", "Q", "Q", "S", "S"];
        for (int i = 0; i < 7; i++) c.Texto(sem[i], new RectangleF(r.X + i * w, y, w, 18), 11.5f, c.T.Texto2, P.Semi);
        var d0 = mes.AddDays(-(int)mes.DayOfWeek);                                      // semana começa no domingo
        for (int i = 0; i < 42; i++)
        {
            var d = d0.AddDays(i); var q = new RectangleF(r.X + i % 7 * w + (w - 34) / 2, y + 24 + i / 7 * 38, 34, 34);
            if (d == hoje) c.Circulo(q, c.T.Destaque);
            c.Texto(d.Day.ToString(), q, 14, d == hoje ? Color.White : d.Month != mes.Month ? Color.FromArgb(90, c.T.Texto2) : c.T.Texto, d == hoje ? P.Semi : P.Normal);
        }
    }
}

// ===================== Moeda =====================
class Moeda : Widget
{
    public override string Id => "moeda";
    public override string Nome => "Moeda";
    public override string Categoria => Cat.Produtividade;
    public override string Descricao => "Converte moedas com a cotação do dia.";
    public override float Largura => 160;
    public override SizeF Painel => new(300, 232);
    public override string Dica => Pronto ? $"1 {de} = {Num(taxa)} {para} · cotação de {Data}" : "Buscando cotação…";

    static readonly string[] lista = ["USD", "BRL", "EUR", "GBP", "JPY", "CHF", "CAD", "AUD", "CNY", "MXN"];
    static readonly string[] nomes = ["Dólar americano", "Real", "Euro", "Libra esterlina", "Iene", "Franco suíço", "Dólar canadense", "Dólar australiano", "Yuan", "Peso mexicano"];
    string de, para, valor, data, par, pedido; double taxa; long prox; bool buscando;   // par = par da taxa atual
    bool Pronto => par == de + para;
    string Data => DateTime.TryParse(data, out var d) ? d.ToString("dd/MM") : data;
    static string Num(double x) => x.ToString(x != 0 && Math.Abs(x) < 1 ? "#,##0.####" : "N2", ProdUtil.BR);
    void Carregar() { de ??= Ler("de", "USD"); para ??= Ler("para", "BRL"); valor ??= Ler("valor", "100"); }

    public override void Tick()
    {
        Carregar();
        if (buscando || pedido == de + para && Environment.TickCount64 < prox) return;
        buscando = true; string a = de, b = para; pedido = a + b;
        Task.Run(async () =>
        {
            try
            {
                double t = 1; string dt = DateTime.Today.ToString("yyyy-MM-dd");
                if (a != b)
                {
                    using var j = JsonDocument.Parse(await Net.Http.GetStringAsync($"https://api.frankfurter.app/latest?from={a}&to={b}"));
                    t = j.RootElement.GetProperty("rates").GetProperty(b).GetDouble(); dt = j.RootElement.GetProperty("date").GetString();
                }
                (taxa, data, par, prox) = (t, dt, a + b, Environment.TickCount64 + 3_600_000);   // atualiza a cada hora
            }
            catch { prox = Environment.TickCount64 + 60_000; }
            buscando = false;
        });
    }

    public override void Desenhar(Ctx c, RectangleF r)
    {
        Carregar();
        RectangleF p1 = new(r.Right - 48, r.Y + 4, 40, 13), troca = new(p1.X, r.Y + 17, 40, 10), p2 = new(p1.X, r.Y + 27, 40, 13);
        foreach (var (q, m) in new[] { (p1, de), (p2, para) }) { c.Ret(q, Color.FromArgb(26, c.T.Texto), 6.5f); c.Texto(m, q, 10, null, P.Semi); }
        if (c.Botao(troca, "Inverter", 5)) { (de, para) = (para, de); Por("de", de); Por("para", para); }
        c.Icone("\uE8CB", troca, 9, c.T.Texto2);
        bool num = double.TryParse(valor, NumberStyles.Number, ProdUtil.BR, out double x);
        float w = p1.X - r.X - 14;
        c.Texto(valor, new RectangleF(r.X + 10, r.Y + 4, w, 16), 13.5f, c.T.Texto2, P.Semi, Al.Ini);
        c.Texto(Pronto && num ? Num(x * taxa) : "—", new RectangleF(r.X + 10, r.Y + 19, w, 22), 19, null, P.Negrito, Al.Ini);
    }

    // Botão de moeda: clique avança na lista, clique direito volta.
    string Trocar(Ctx c, RectangleF q, string m, string chave)
    {
        int i = Array.IndexOf(lista, m), d = ProdUtil.Chip(c, q, m) ? 1 : c.Clicou(q, MouseButtons.Right) ? -1 : 0;
        c.Icone("\uE70D", new RectangleF(q.Right - 24, q.Y, 18, q.Height), 9, c.T.Texto2);
        c.Texto(i >= 0 ? nomes[i] : "", new RectangleF(q.X, q.Bottom + 3, q.Width, 15), 11, c.T.Texto2);
        if (c.Sobre(q)) c.Dica = "Clique para trocar (botão direito volta)";
        if (d == 0) return m;
        m = lista[(i + d + lista.Length) % lista.Length]; Por(chave, m);
        return m;
    }

    public override void DesenharPainel(Ctx c, RectangleF r)
    {
        Carregar();
        c.Texto("Conversor de moedas", new RectangleF(r.X, r.Y, r.Width, 24), 16, null, P.Semi, Al.Ini);
        valor = c.Entrada(new RectangleF(r.X, r.Y + 32, r.Width, 36), "valor", "Valor", out bool ok, valor);
        if (ok) Por("valor", valor);
        float w = (r.Width - 52) / 2, y = r.Y + 78;
        de = Trocar(c, new RectangleF(r.X, y, w, 36), de, "de");
        para = Trocar(c, new RectangleF(r.Right - w, y, w, 36), para, "para");
        if (ProdUtil.Redondo(c, new RectangleF(r.X + w + 8, y, 36, 36), "\uE8AB", "Inverter")) { (de, para) = (para, de); Por("de", de); Por("para", para); }
        bool num = double.TryParse(valor, NumberStyles.Number, ProdUtil.BR, out double x);
        y += 62;
        c.Texto(!Pronto ? "—" : num ? $"{Num(x * taxa)} {para}" : "Valor inválido", new RectangleF(r.X, y, r.Width, 36), 26, null, P.Semi, Al.Ini);
        c.Texto(Pronto ? $"1 {de} = {Num(taxa)} {para} · cotação de {Data}" : "Buscando cotação…", new RectangleF(r.X, y + 38, r.Width, 16), 11.5f, c.T.Texto2, h: Al.Ini);
        c.Texto("Fonte: Banco Central Europeu, via Frankfurter", new RectangleF(r.X, r.Bottom - 15, r.Width, 15), 10.5f, c.T.Texto2, h: Al.Ini);
    }
}

// ===================== WhatsApp (pelas notificações do Windows) =====================
class WhatsApp : Widget
{
    public override string Id => "whatsapp";
    public override string Nome => "WhatsApp";
    public override string Categoria => Cat.Produtividade;
    public override string Descricao => "Mensagens não lidas e quem escreveu por último.";
    public override float Largura => 128;
    public override string Dica => "Abrir o WhatsApp";

    string app, quem; int qtd = -1; long prox; bool lendo;                           // qtd: -1 lendo, -2 não encontrado

    [DllImport("winsqlite3")] static extern int sqlite3_open_v2(byte[] arquivo, out nint db, int flags, nint vfs);
    [DllImport("winsqlite3", CharSet = CharSet.Unicode)] static extern int sqlite3_prepare16_v2(nint db, string sql, int n, out nint st, nint resto);
    [DllImport("winsqlite3")] static extern int sqlite3_step(nint st);
    [DllImport("winsqlite3")] static extern nint sqlite3_column_text16(nint st, int col);
    [DllImport("winsqlite3")] static extern int sqlite3_finalize(nint st);
    [DllImport("winsqlite3")] static extern int sqlite3_close(nint db);

    public override void Tick()
    {
        if (lendo || Environment.TickCount64 < prox || ProdUtil.Previa) return;    // a prévia não lê as suas conversas
        lendo = true; prox = Environment.TickCount64 + 10_000;
        Task.Run(() => { try { Ler(); } catch { } lendo = false; });
    }

    // Lê (só leitura) as notificações do WhatsApp que ainda estão na central do Windows.
    void Ler()
    {
        var arq = Environment.ExpandEnvironmentVariables(@"%LocalAppData%\Microsoft\Windows\Notifications\wpndatabase.db");
        if (sqlite3_open_v2(Encoding.UTF8.GetBytes(arq + "\0"), out var db, 1, 0) == 0 &&             // 1 = SQLITE_OPEN_READONLY
            sqlite3_prepare16_v2(db, "SELECT h.PrimaryId, n.Payload FROM NotificationHandler h LEFT JOIN Notification n ON n.HandlerId = h.RecordId " +
                "AND n.Type = 'toast' WHERE h.PrimaryId LIKE '%WhatsApp%' ORDER BY n.ArrivalTime", -1, out var st, 0) == 0)
        {
            string id = null, ultimo = null; int n = 0;
            while (sqlite3_step(st) == 100)                                                          // SQLITE_ROW
            {
                id ??= Marshal.PtrToStringUni(sqlite3_column_text16(st, 0));
                var xml = Marshal.PtrToStringUni(sqlite3_column_text16(st, 1));
                var t = xml == null ? null : Regex.Matches(xml, "<text[^>]*>([^<]*)</text>");
                if (t?.Count >= 2) { n++; ultimo = WebUtility.HtmlDecode(t[0].Groups[1].Value); }      // 1º texto = quem escreveu
            }
            sqlite3_finalize(st);
            (app, qtd, quem) = (id, id == null ? -2 : n, ultimo);
        }
        sqlite3_close(db);
    }

    public override void Desenhar(Ctx c, RectangleF r)
    {
        var ic = new RectangleF(r.X + 5, r.Y + 5, 34, 34); float x = ic.Right + 9;
        c.IconeApp(ic, Color.FromArgb(37, 211, 102), "\uE8BD");
        c.Texto(qtd >= 0 ? qtd.ToString() : "—", new RectangleF(x, r.Y + 2, r.Right - x - 6, 25), 20, null, P.Negrito, Al.Ini);
        c.Texto(qtd switch { -2 => "Não encontrado", -1 => "Lendo…", 0 => "Sem novas", _ => quem }, new RectangleF(x, r.Y + 25, r.Right - x - 6, 15), 11.5f, c.T.Texto2, h: Al.Ini);
    }

    public override void Acao() => W.Abrir(app != null ? "explorer.exe" : "whatsapp:", app != null ? @"shell:AppsFolder\" + app : null);
}
