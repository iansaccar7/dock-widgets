using System.Drawing.Drawing2D;
using System.Globalization;

// Relógio grande com a data (12/24 h conforme as configurações).
class Relogio : Widget
{
    public override string Id => "relogio";
    public override string Nome => "Relógio";
    public override string Categoria => Cat.Relogios;
    public override string Descricao => "Hora grande e legível, com a data.";
    public override float Largura => 92;
    public override string Dica => DateTime.Now.ToString("D");
    public override void Desenhar(Ctx c, RectangleF r)
    {
        var n = DateTime.Now;
        c.Texto(n.ToString(Cfg.D.H12 ? "h:mm tt" : "HH:mm"), new RectangleF(r.X, r.Y + 3, r.Width, 22), 18, null, P.Semi);
        c.Texto(n.ToString("ddd, dd MMM"), new RectangleF(r.X, r.Y + 25, r.Width, 15), 11.5f, c.T.Texto2);
    }
    public override void Acao() => W.Tecla(0x5B, 0x4E);
}

// Utilidades dos relógios: pt-BR, 12/24 h, mostrador analógico e fusos por nome de cidade.
static class RelogioUtil
{
    public static readonly CultureInfo Pt = new("pt-BR"), Inv = CultureInfo.InvariantCulture;
    public static string Hora(DateTime t) => t.ToString(Cfg.D.H12 ? "h:mm" : "HH:mm", Inv);
    public static string HoraC(DateTime t) => t.ToString(Cfg.D.H12 ? "h:mm tt" : "HH:mm", Inv);
    public static string Semana(DateTime t) => t.ToString("dddd", Pt).Split('-')[0];      // "quinta"

    public static void Mostrador(Ctx c, RectangleF r, DateTime t, Color fundo, Color tinta, int marcas, bool seg)
    {
        float cx = r.X + r.Width / 2, cy = r.Y + r.Height / 2, R = r.Width / 2, e = R > 15 ? 1 : 0.75f;
        PointF Q(float g, float l) { var a = g * MathF.PI / 180; return new(cx + l * MathF.Sin(a), cy - l * MathF.Cos(a)); }
        c.Circulo(r, fundo); c.Borda(r, Color.FromArgb(45, c.T.Texto), R);
        for (int i = 0; i < marcas; i++)
        {
            bool q = marcas < 12 || i % 3 == 0;                         // marcas das 12, 3, 6 e 9 mais fortes
            c.Linha(Q(i * 360f / marcas, R * (q ? 0.68f : 0.76f)), Q(i * 360f / marcas, R * 0.86f), Color.FromArgb(q ? 230 : 120, tinta), 1.5f * e);
        }
        c.Linha(new(cx, cy), Q((t.Hour % 12 + t.Minute / 60f) * 30, R * 0.5f), tinta, 2.6f * e);
        c.Linha(new(cx, cy), Q((t.Minute + t.Second / 60f) * 6, R * 0.76f), tinta, 1.8f * e);
        if (seg) c.Linha(Q(t.Second * 6 + 180, R * 0.18f), Q(t.Second * 6, R * 0.82f), Ctx.Laranja, 1);
        c.Circulo(new RectangleF(cx - 2 * e, cy - 2 * e, 4 * e, 4 * e), seg ? Ctx.Laranja : tinta);
    }
    // Relógio de uma cidade: claro de dia, escuro à noite.
    public static void Cidade(Ctx c, RectangleF r, TimeZoneInfo tz)
    {
        if (tz == null) { c.Circulo(r, Color.FromArgb(30, c.T.Texto)); c.Texto("?", r, r.Height * 0.5f, c.T.Texto2, P.Semi); return; }
        var t = TimeZoneInfo.ConvertTime(DateTime.UtcNow, tz); bool dia = t.Hour is >= 6 and < 18;
        Mostrador(c, r, t, dia ? Color.FromArgb(242, 242, 246) : Color.FromArgb(40, 40, 46), dia ? Color.FromArgb(28, 28, 30) : Color.White, r.Width > 34 ? 12 : 4, false);
    }

    static readonly (string n, string id)[] Cidades =
    [
        ("São Paulo", "E. South America Standard Time"), ("Rio de Janeiro", "E. South America Standard Time"), ("Brasília", "E. South America Standard Time"),
        ("Manaus", "SA Western Standard Time"), ("Recife", "SA Eastern Standard Time"), ("Fortaleza", "SA Eastern Standard Time"), ("Salvador", "Bahia Standard Time"),
        ("Lisboa", "GMT Standard Time"), ("Londres", "GMT Standard Time"), ("Paris", "Romance Standard Time"), ("Madri", "Romance Standard Time"),
        ("Berlim", "W. Europe Standard Time"), ("Roma", "W. Europe Standard Time"), ("Amsterdã", "W. Europe Standard Time"), ("Moscou", "Russian Standard Time"),
        ("Istambul", "Turkey Standard Time"), ("Cairo", "Egypt Standard Time"), ("Joanesburgo", "South Africa Standard Time"), ("Luanda", "W. Central Africa Standard Time"),
        ("Dubai", "Arabian Standard Time"), ("Nova York", "Eastern Standard Time"), ("Nova Iorque", "Eastern Standard Time"), ("Nova Délhi", "India Standard Time"),
        ("Mumbai", "India Standard Time"), ("Pequim", "China Standard Time"), ("Xangai", "China Standard Time"), ("Hong Kong", "China Standard Time"),
        ("Singapura", "Singapore Standard Time"), ("Tóquio", "Tokyo Standard Time"), ("Seul", "Korea Standard Time"), ("Sydney", "AUS Eastern Standard Time"),
        ("Auckland", "New Zealand Standard Time"), ("Toronto", "Eastern Standard Time"), ("Miami", "Eastern Standard Time"), ("Chicago", "Central Standard Time"),
        ("Cidade do México", "Central Standard Time (Mexico)"), ("Denver", "Mountain Standard Time"), ("Los Angeles", "Pacific Standard Time"),
        ("São Francisco", "Pacific Standard Time"), ("Vancouver", "Pacific Standard Time"), ("Honolulu", "Hawaiian Standard Time"),
        ("Buenos Aires", "Argentina Standard Time"), ("Santiago", "Pacific SA Standard Time"), ("Bogotá", "SA Pacific Standard Time"),
        ("Lima", "SA Pacific Standard Time"), ("Montevidéu", "Montevideo Standard Time"), ("UTC", "UTC"),
    ];
    // Nome em português (ou começo dele, sem acento) → fuso do Windows; aceita também o ID do Windows.
    public static (string nome, TimeZoneInfo tz) Fuso(string s)
    {
        s = (s ?? "").Trim(); if (s.Length < 2) return (s, null);
        foreach (var (n, id) in Cidades)
            if (Inv.CompareInfo.IsPrefix(n, s, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace)) return (n, TimeZoneInfo.FindSystemTimeZoneById(id));
        try { return (s, TimeZoneInfo.FindSystemTimeZoneById(s)); } catch { return (s, null); }
    }
    public static string Diferenca(TimeZoneInfo tz)
    {
        var u = DateTime.UtcNow; var d = tz.GetUtcOffset(u) - TimeZoneInfo.Local.GetUtcOffset(u);
        return d == TimeSpan.Zero ? "mesma hora" : (d < TimeSpan.Zero ? "−" : "+") + d.Duration().ToString(d.Minutes != 0 ? @"h\:mm" : "%h") + " h";
    }
    public static string Dia(DateTime t) => t.Date > DateTime.Today ? ", amanhã" : t.Date < DateTime.Today ? ", ontem" : "";
}

// Base dos relógios simples: clique abre o calendário do Windows (Win+N), como o relógio padrão.
abstract class RelogioW : Widget
{
    public override string Categoria => Cat.Relogios;
    public override string Dica => DateTime.Now.ToString("D", RelogioUtil.Pt);
    public override void Acao() => W.Tecla(0x5B, 0x4E);
}

class RelogioFlip : RelogioW
{
    public override string Id => "flip";
    public override string Nome => "Relógio flip";
    public override string Descricao => "Dígitos em placas que viram a cada minuto.";
    public override float Largura => Cfg.D.H12 ? 120 : 102;
    string atual = "", antes = ""; DateTime inicio;
    public override void Desenhar(Ctx c, RectangleF r)
    {
        var n = DateTime.Now; var s = n.ToString(Cfg.D.H12 ? "hhmm" : "HHmm");
        if (s != atual) { antes = atual == "" ? s : atual; atual = s; inicio = n; }
        float p = Math.Min(1, (float)(n - inicio).TotalMilliseconds / 500f);
        if (p < 1) c.Pedir();                                           // anima só durante a virada
        float w = 21, h = 36, x = r.X + 4, y = r.Y + 4;
        for (int i = 0; i < 4; i++)
        {
            if (i == 2) { foreach (var dy in new[] { -6f, 4f }) c.Circulo(new RectangleF(x + 1, y + h / 2 + dy, 3, 3), c.T.Texto2); x += 6; }
            Placa(c, new RectangleF(x, y, w, h), atual[i], antes[i], p); x += w + 2;
        }
        if (Cfg.D.H12) c.Texto(n.ToString("tt", RelogioUtil.Inv), new RectangleF(x + 1, r.Y, r.Right - x, r.Height), 10.5f, c.T.Texto2, P.Semi, Al.Ini);
    }
    // Virada: a aba de cima (velho) dobra revelando o novo; depois a de baixo (novo) cai sobre o velho.
    static void Placa(Ctx c, RectangleF r, char novo, char velho, float p)
    {
        float m = r.Y + r.Height / 2, h2 = r.Height / 2, k = p < 0.5f ? 1 - p * 2 : p * 2 - 1;
        if (novo == velho || p >= 1) { Parte(c, r, r.Y, h2, novo, 1); Parte(c, r, m, h2, novo, 1); }
        else if (p < 0.5f) { Parte(c, r, r.Y, h2 - k * h2, novo, 1); Parte(c, r, m - k * h2, k * h2, velho, k); Parte(c, r, m, h2, velho, 1); }
        else { Parte(c, r, r.Y, h2, novo, 1); Parte(c, r, m, k * h2, novo, k); Parte(c, r, m + k * h2, h2 - k * h2, velho, 1); }
        c.Ret(new RectangleF(r.X, m - 0.6f, r.Width, 1.2f), c.T.Fundo);
    }
    // Faixa [y, y+h] da placa com o dígito, achatada por k em torno do meio (a aba que vira).
    static void Parte(Ctx c, RectangleF r, float y, float h, char ch, float k)
    {
        if (h < 0.1f) return;
        var g = c.G; var st = g.Save(); float m = r.Y + r.Height / 2;
        g.SetClip(new RectangleF(r.X, y, r.Width, h), CombineMode.Intersect);
        g.TranslateTransform(0, m); g.ScaleTransform(1, Math.Max(k, 0.02f)); g.TranslateTransform(0, -m);
        c.Ret(r, c.T.Card, 5); c.Texto(ch.ToString(), r, 26, null, P.Semi);
        if (k < 1) c.Ret(r, Color.FromArgb((int)(90 * (1 - k)), Color.Black), 5);   // sombra da aba virando
        g.Restore(st);
    }
}

class RelogioMundo : RelogioW
{
    public override string Id => "mundo";
    public override string Nome => "Relógios do mundo";
    public override string Descricao => "Três relógios analógicos das cidades que você escolher.";
    public override float Largura => 168;
    public override SizeF Painel => new(300, 182);
    string[] Nomes { get { var n = Ler("cidades", new[] { "Nova York", "Londres", "Tóquio" }); Array.Resize(ref n, 3); return n; } }
    string chave; (string nome, TimeZoneInfo tz)[] fusos;
    (string nome, TimeZoneInfo tz)[] Fusos() { var n = Nomes; var k = string.Join("|", n); if (k != chave) { chave = k; fusos = n.Select(RelogioUtil.Fuso).ToArray(); } return fusos; }
    public override string Dica => string.Join("\n", Fusos().Where(f => f.tz != null).Select(f => $"{f.nome}: {RelogioUtil.HoraC(TimeZoneInfo.ConvertTime(DateTime.UtcNow, f.tz))} ({RelogioUtil.Diferenca(f.tz)})"));
    public override void Desenhar(Ctx c, RectangleF r)
    {
        var f = Fusos(); float w = r.Width / 3;
        for (int i = 0; i < 3; i++)
        {
            RelogioUtil.Cidade(c, new RectangleF(r.X + i * w + (w - 28) / 2, r.Y + 1, 28, 28), f[i].tz);
            c.Texto(f[i].nome, new RectangleF(r.X + i * w, r.Y + 30, w, 14), 10.5f, c.T.Texto2);
        }
    }
    public override void DesenharPainel(Ctx c, RectangleF r)
    {
        var n = Nomes; var f = Fusos();
        c.Texto("Relógios do mundo", r with { Height = 20 }, 14, null, P.Semi, Al.Ini);
        for (int i = 0; i < 3; i++)
        {
            float y = r.Y + 28 + i * 52;
            RelogioUtil.Cidade(c, new RectangleF(r.X, y, 44, 44), f[i].tz);
            var v = c.Entrada(new RectangleF(r.X + 54, y, 150, 26), "mundo" + i, "Cidade", out bool ok, n[i]);
            if (ok) { n[i] = v.Trim(); Por("cidades", n); }
            if (f[i].tz == null) { c.Texto("Cidade não encontrada", new RectangleF(r.X + 56, y + 28, 200, 15), 11, Ctx.Laranja, h: Al.Ini); continue; }
            var t = TimeZoneInfo.ConvertTime(DateTime.UtcNow, f[i].tz);
            c.Texto(RelogioUtil.Diferenca(f[i].tz) + RelogioUtil.Dia(t), new RectangleF(r.X + 56, y + 28, 150, 15), 11, c.T.Texto2, h: Al.Ini);
            c.Texto(RelogioUtil.HoraC(t), new RectangleF(r.X + 206, y, r.Width - 206, 44), Cfg.D.H12 ? 15 : 20, null, P.Semi, Al.Fim);
        }
    }
}

class RelogioHoraMundo : RelogioW
{
    public override string Id => "hora_mundo";
    public override string Nome => "Hora no mundo";
    public override string Descricao => "Mais uma cidade em dígitos grandes, com a diferença de fuso.";
    public override float Largura => 116;
    public override SizeF Painel => new(280, 118);
    string chave; (string nome, TimeZoneInfo tz) fuso;
    (string nome, TimeZoneInfo tz) Fuso() { var s = Ler("cidade", "Londres"); if (s != chave) { chave = s; fuso = RelogioUtil.Fuso(s); } return fuso; }
    public override string Dica => Fuso().tz is { } tz ? $"{fuso.nome}: {RelogioUtil.HoraC(TimeZoneInfo.ConvertTime(DateTime.UtcNow, tz))} ({RelogioUtil.Diferenca(tz)})" : Nome;
    public override void Desenhar(Ctx c, RectangleF r)
    {
        var f = Fuso();
        if (f.tz == null) { c.Texto("Definir cidade", r, 12, c.T.Texto2); return; }
        var t = TimeZoneInfo.ConvertTime(DateTime.UtcNow, f.tz);
        c.Texto(RelogioUtil.HoraC(t), new RectangleF(r.X, r.Y + 3, r.Width, 22), 17, null, P.Semi);
        c.Texto($"{f.nome} · {RelogioUtil.Diferenca(f.tz)}", new RectangleF(r.X, r.Y + 25, r.Width, 15), 11, c.T.Texto2);
    }
    public override void DesenharPainel(Ctx c, RectangleF r)
    {
        var f = Fuso();
        c.Texto("Hora no mundo", r with { Height = 20 }, 14, null, P.Semi, Al.Ini);
        var v = c.Entrada(new RectangleF(r.X, r.Y + 28, r.Width, 28), "hora_mundo", "Cidade (ex.: Tóquio) e Enter", out bool ok, chave);
        if (ok) Por("cidade", v.Trim());
        if (f.tz == null) { c.Texto("Cidade não encontrada. Use nomes em português, como Londres ou Nova York.", new RectangleF(r.X, r.Y + 66, r.Width, 40), 11.5f, Ctx.Laranja, h: Al.Ini); return; }
        var t = TimeZoneInfo.ConvertTime(DateTime.UtcNow, f.tz);
        c.Texto(RelogioUtil.HoraC(t), new RectangleF(r.X, r.Y + 64, 150, 40), 30, null, P.Semi, Al.Ini);
        c.Texto(f.nome, new RectangleF(r.X + 150, r.Y + 66, r.Width - 150, 18), 13, null, P.Semi, Al.Fim);
        c.Texto(RelogioUtil.Diferenca(f.tz) + RelogioUtil.Dia(t), new RectangleF(r.X + 130, r.Y + 86, r.Width - 130, 16), 11.5f, c.T.Texto2, h: Al.Fim);
    }
}

class RelogioSemana : RelogioW
{
    public override string Id => "semana";
    public override string Nome => "7 dias";
    public override string Descricao => "A semana como faixa de dias, com a temperatura de hoje.";
    public override float Largura => 222;
    public override void Tick() => ClimaDados.Tick();
    public override void Desenhar(Ctx c, RectangleF r)
    {
        var hoje = DateTime.Today; var ini = hoje.AddDays(-(int)hoje.DayOfWeek); float w = 23;
        for (int i = 0; i < 7; i++)
        {
            var d = ini.AddDays(i); var q = new RectangleF(r.X + 2 + i * w, r.Y + 3, w - 2, r.Height - 6); bool h = d == hoje;
            if (h) c.Ret(q, c.T.Destaque, 8);
            c.Texto("DSTQQSS"[i].ToString(), q with { Y = q.Y + 2, Height = 14 }, 10.5f, h ? Color.White : c.T.Texto2, P.Semi);
            c.Texto(d.Day.ToString(), q with { Y = q.Y + 17, Height = 19 }, 13.5f, h ? Color.White : c.T.Texto, P.Semi);
        }
        c.Ret(new RectangleF(r.X + 7 * w + 6, r.Y + 10, 1, r.Height - 20), c.T.Borda);
        ClimaDados.Mini(c, new RectangleF(r.X + 7 * w + 12, r.Y, r.Right - r.X - 7 * w - 12, r.Height), 14);
    }
}

class RelogioHoje : RelogioW
{
    public override string Id => "hoje";
    public override string Nome => "Hoje";
    public override string Descricao => "Dia da semana, data, hora e clima num tile só.";
    public override float Largura => 178;
    public override void Tick() => ClimaDados.Tick();
    public override void Desenhar(Ctx c, RectangleF r)
    {
        var n = DateTime.Now;
        c.Texto(RelogioUtil.HoraC(n), new RectangleF(r.X + 6, r.Y + 3, 100, 22), 17, null, P.Semi, Al.Ini);
        c.Texto(RelogioUtil.Semana(n) + n.ToString(", d MMM", RelogioUtil.Pt), new RectangleF(r.X + 6, r.Y + 25, 104, 15), 11, c.T.Texto2, h: Al.Ini);
        c.Ret(new RectangleF(r.X + 112, r.Y + 10, 1, r.Height - 20), c.T.Borda);
        ClimaDados.Mini(c, new RectangleF(r.X + 118, r.Y, r.Width - 118, r.Height), 15);
    }
}

class RelogioData : RelogioW
{
    public override string Id => "data";
    public override string Nome => "Data";
    public override string Descricao => "A data completa, em destaque.";
    public override float Largura => 200;
    public override void Desenhar(Ctx c, RectangleF r)
    {
        var n = DateTime.Now;
        c.Texto(n.ToString("dddd", RelogioUtil.Pt), new RectangleF(r.X + 6, r.Y + 4, r.Width - 12, 15), 11.5f, c.T.Texto2, h: Al.Ini);
        c.Texto(n.ToString("d 'de' MMMM 'de' yyyy", RelogioUtil.Pt), new RectangleF(r.X + 6, r.Y + 19, r.Width - 12, 22), 15, null, P.Semi, Al.Ini);
    }
}

class RelogioDia : RelogioW
{
    public override string Id => "dia";
    public override string Nome => "Número do dia";
    public override string Descricao => "O dia de hoje como página de calendário.";
    public override float Largura => 44;
    public override void Desenhar(Ctx c, RectangleF r)
    {
        var n = DateTime.Now; var p = new RectangleF(r.X + 5, r.Y + 3, 34, 38);
        c.Ret(p, c.T.Card, 7); c.Borda(p, Color.FromArgb(40, c.T.Texto), 7);
        c.Ret(p with { Height = 12 }, Ctx.Vermelho, 7); c.Ret(new RectangleF(p.X, p.Y + 6, p.Width, 6), Ctx.Vermelho);
        c.Texto(n.ToString("MMM", RelogioUtil.Pt).TrimEnd('.').ToUpper(), p with { Y = p.Y + 0.5f, Height = 12 }, 8.5f, Color.White, P.Semi);
        c.Texto(n.Day.ToString(), new RectangleF(p.X, p.Y + 12, p.Width, 26), 18, null, P.Semi);
    }
}

class RelogioAnalogico : RelogioW
{
    public override string Id => "analogico";
    public override string Nome => "Analógico minimalista";
    public override string Descricao => "Ponteiros e marcas das horas num mostrador escuro.";
    public override float Largura => 44;
    public override void Desenhar(Ctx c, RectangleF r) =>
        RelogioUtil.Mostrador(c, new RectangleF(r.X + 2, r.Y + 2, 40, 40), DateTime.Now, Color.FromArgb(22, 22, 26), Color.White, 12, true);
}

class RelogioSegmentos : RelogioW
{
    public override string Id => "segmentos";
    public override string Nome => "Relógio de segmentos";
    public override string Descricao => "A hora em sete segmentos, sob o dia da semana e a data.";
    public override float Largura => Cfg.D.H12 ? 96 : 84;
    static readonly int[] Mapa = [0x3F, 0x06, 0x5B, 0x4F, 0x66, 0x6D, 0x7D, 0x07, 0x7F, 0x6F];   // bits a..g
    public override void Desenhar(Ctx c, RectangleF r)
    {
        var n = DateTime.Now; var s = n.ToString(Cfg.D.H12 ? "hhmm" : "HHmm");
        c.Texto(n.ToString("ddd dd/MM", RelogioUtil.Pt).ToUpper(), new RectangleF(r.X, r.Y + 2, r.Width, 12), 10, c.T.Texto2, P.Semi);
        float dw = 12, dh = 24, t = 2.4f, tw = 4 * dw + 3 * 4 + 5 + (Cfg.D.H12 ? 13 : 0), x = r.X + (r.Width - tw) / 2, y = r.Y + 17;
        for (int i = 0; i < 4; i++)
        {
            if (i == 2) { if (n.Second % 2 == 0) foreach (var dy in new[] { 6f, 15f }) c.Ret(new RectangleF(x, y + dy, 2.4f, 2.4f), c.T.Destaque, 0.6f); x += 6.5f; }
            int m = Cfg.D.H12 && i == 0 && s[0] == '0' ? 0 : Mapa[s[i] - '0'];
            Digito(c, x, y, dw, dh, t, m); x += dw + 4;
        }
        if (Cfg.D.H12) c.Texto(n.ToString("tt", RelogioUtil.Inv), new RectangleF(x - 2, y + dh - 10, 16, 10), 8.5f, c.T.Texto2, P.Semi, Al.Ini);
    }
    static void Digito(Ctx c, float x, float y, float w, float h, float t, int m)
    {
        float s = h / 2 - t * 0.9f;
        RectangleF[] seg =
        [
            new(x + t * 0.7f, y, w - 1.4f * t, t), new(x + w - t, y + t * 0.6f, t, s), new(x + w - t, y + h / 2 + t * 0.3f, t, s),
            new(x + t * 0.7f, y + h - t, w - 1.4f * t, t), new(x, y + h / 2 + t * 0.3f, t, s), new(x, y + t * 0.6f, t, s), new(x + t * 0.7f, y + h / 2 - t / 2, w - 1.4f * t, t),
        ];
        for (int i = 0; i < 7; i++) c.Ret(seg[i], (m >> i & 1) == 1 ? c.T.Destaque : Color.FromArgb(22, c.T.Texto), t / 2);
    }
}

class RelogioClima : RelogioW
{
    public override string Id => "relogio_clima";
    public override string Nome => "Relógio e clima";
    public override string Descricao => "Hora, data e temperatura em três blocos coloridos.";
    public override float Largura => 44;
    public override void Tick() => ClimaDados.Tick();
    public override void Desenhar(Ctx c, RectangleF r)
    {
        var n = DateTime.Now; var d = ClimaDados.D;
        var a = new RectangleF(r.X + 1, r.Y + 1, r.Width - 2, 20); c.Ret(a, Ctx.Azul, 6);
        c.Texto(RelogioUtil.Hora(n), a, 12, Color.White, P.Semi);
        var b = new RectangleF(r.X + 1, r.Y + 23, (r.Width - 4) / 2, 20); c.Ret(b, Ctx.Laranja, 6);
        c.Texto(n.Day.ToString(), b, 11, Color.White, P.Semi);
        var t = b with { X = b.Right + 2 }; c.Ret(t, Ctx.Verde, 6);
        c.Texto(d == null ? "—" : ClimaDados.Graus(d.Temp), t, 10.5f, Color.White, P.Semi);
    }
    public override string Dica => DateTime.Now.ToString("D", RelogioUtil.Pt) + (ClimaDados.D is { } d ? $"\n{ClimaDados.Desc(d.Cod)}, {ClimaDados.Graus(d.Temp)} em {d.Nome}" : "");
}
