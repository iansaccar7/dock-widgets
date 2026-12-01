using System.Drawing.Drawing2D;
using System.Globalization;
using System.Text;

// Relógio grande: "5:43" em negrito, ":59" em cinza, AM/PM e a data embaixo (12/24 h conforme as configurações).
class Relogio : Widget
{
    public override string Id => "relogio";
    public override string Nome => "Relógio";
    public override string Categoria => Cat.Relogios;
    public override string Descricao => "Hora grande e legível, com a data.";
    public override float Largura => Cfg.D.H12 ? 112 : 100;
    public override string Dica => DateTime.Now.ToString("D");
    public override void Desenhar(Ctx c, RectangleF r)
    {
        var n = DateTime.Now; float b = r.Y + 24;
        float x = RelogioUtil.Base(c, RelogioUtil.Hora(n), r.X + 9, b, 22, c.T.Texto);
        x = RelogioUtil.Base(c, n.ToString(":ss"), x, b, 14, c.T.Texto2, P.Semi);
        if (Cfg.D.H12) RelogioUtil.Base(c, n.ToString("tt", RelogioUtil.Inv), x + 3, b, 10, c.T.Texto);
        c.Texto(RelogioUtil.Cap(RelogioUtil.Curto(n, "ddd d MMM")), new RectangleF(r.X + 9, r.Y + 27, r.Width - 12, 13), 10, c.T.Texto2, h: Al.Ini);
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
    public static string Curto(DateTime t, string f) => t.ToString(f, Pt).Replace(".", "");  // abreviações sem ponto
    public static string Cap(string s) => s.Length > 0 ? char.ToUpper(s[0]) + s[1..] : s;

    // Texto pela linha de base, para misturar tamanhos ("5:43" + ":59" + "PM"); devolve o x seguinte.
    public static float Base(Ctx c, string s, float x, float b, float tam, Color cor, P p = P.Negrito)
    {
        var f = Ctx.Fonte(tam, p).FontFamily; var st = p == P.Negrito ? FontStyle.Bold : FontStyle.Regular;
        c.Texto(s, new RectangleF(x, b - tam * f.GetCellAscent(st) / f.GetEmHeight(st), 400, tam * 1.4f), tam, cor, p, Al.Ini, Al.Ini);
        return x + c.Medir(s, tam, p).Width;
    }
    // Hora (e AM/PM menor) encostada à direita em x; devolve a largura usada.
    public static float HoraDir(Ctx c, DateTime t, float x, float b, float tam)
    {
        string h = Hora(t), ap = Cfg.D.H12 ? t.ToString("tt", Inv) : "";
        float w = c.Medir(h, tam, P.Negrito).Width + (ap == "" ? 0 : c.Medir(ap, tam * 0.48f, P.Negrito).Width + 2);
        float e = Base(c, h, x - w, b, tam, c.T.Texto);
        if (ap != "") Base(c, ap, e + 2, b, tam * 0.48f, c.T.Texto);
        return w;
    }

    public static void Mostrador(Ctx c, RectangleF r, DateTime t, Color fundo, Color tinta, int marcas, bool seg)
    {
        float cx = r.X + r.Width / 2, cy = r.Y + r.Height / 2, R = r.Width / 2, e = R > 15 ? 1 : 0.75f;
        PointF Q(float g, float l) { var a = g * MathF.PI / 180; return new(cx + l * MathF.Sin(a), cy - l * MathF.Cos(a)); }
        c.Circulo(r, fundo); c.Borda(r, Color.FromArgb(45, c.T.Texto), R);
        for (int i = 0; i < marcas; i++)
        {
            bool q = marcas < 12 || i % 3 == 0;                         // marcas das 12, 3, 6 e 9 mais fortes
            c.Linha(Q(i * 360f / marcas, R * (q ? 0.66f : 0.72f)), Q(i * 360f / marcas, R * 0.84f), Color.FromArgb(q ? 230 : 150, tinta), 1.5f * e);
        }
        c.Linha(new(cx, cy), Q((t.Hour % 12 + t.Minute / 60f) * 30, R * 0.5f), tinta, 2.6f * e);
        c.Linha(new(cx, cy), Q((t.Minute + t.Second / 60f) * 6, R * 0.76f), tinta, 1.8f * e);
        if (seg) c.Linha(Q(t.Second * 6 + 180, R * 0.18f), Q(t.Second * 6, R * 0.82f), Ctx.Laranja, 1);
        c.Circulo(new RectangleF(cx - 2 * e, cy - 2 * e, 4 * e, 4 * e), Ctx.Laranja);
    }
    // Relógio de uma cidade: branco de dia, preto à noite.
    public static void Cidade(Ctx c, RectangleF r, TimeZoneInfo tz)
    {
        if (tz == null) { c.Circulo(r, Color.FromArgb(30, c.T.Texto)); c.Texto("?", r, r.Height * 0.5f, c.T.Texto2, P.Semi); return; }
        var t = TimeZoneInfo.ConvertTime(DateTime.UtcNow, tz); bool dia = t.Hour is >= 6 and < 18;
        Mostrador(c, r, t, dia ? Color.FromArgb(246, 246, 248) : Color.FromArgb(18, 18, 20), dia ? Color.FromArgb(28, 28, 30) : Color.White, r.Width > 34 ? 12 : 4, false);
    }
    // Sigla da cidade: "Nova York" → "NY", "Londres" → "LON", "Tóquio" → "TOQ".
    public static string Sigla(string n)
    {
        n ??= ""; var p = n.Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(w => w.Length > 2).ToArray();
        var s = p.Length > 1 ? string.Concat(p.Select(w => w[0])) : n.Length > 3 ? n[..3] : n;
        return new string(s.Normalize(NormalizationForm.FormD).Where(ch => CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark).ToArray()).ToUpper();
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
        return d == TimeSpan.Zero ? "mesma hora" : (d < TimeSpan.Zero ? "−" : "+") + d.Duration().ToString(d.Minutes != 0 ? @"h\:mm" : "%h") + "h";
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
    public override float Largura => Cfg.D.H12 ? 128 : 110;
    string atual = "", antes = ""; DateTime inicio;
    public override void Desenhar(Ctx c, RectangleF r)
    {
        var n = DateTime.Now; var s = n.ToString(Cfg.D.H12 ? "hhmm" : "HHmm");
        if (s != atual) { antes = atual == "" ? s : atual; atual = s; inicio = n; }
        float p = Math.Min(1, (float)(n - inicio).TotalMilliseconds / 500f);
        if (p < 1) c.Pedir();                                           // anima só durante a virada
        float w = 22, h = 34, x = r.X + 6, y = r.Y + 5;
        for (int i = 0; i < 4; i++) { Placa(c, new RectangleF(x, y, w, h), atual[i], antes[i], p); x += w + (i == 1 ? 7 : 2); }
        if (Cfg.D.H12) c.Texto(n.ToString("tt", RelogioUtil.Inv), new RectangleF(x + 1, y + h - 13, 20, 12), 9.5f, c.T.Texto2, P.Negrito, Al.Ini);
    }
    // Virada: a aba de cima (velho) dobra revelando o novo; depois a de baixo (novo) cai sobre o velho.
    static void Placa(Ctx c, RectangleF r, char novo, char velho, float p)
    {
        float m = r.Y + r.Height / 2, h2 = r.Height / 2, k = p < 0.5f ? 1 - p * 2 : p * 2 - 1;
        if (novo == velho || p >= 1) { Parte(c, r, r.Y, h2, novo, 1); Parte(c, r, m, h2, novo, 1); }
        else if (p < 0.5f) { Parte(c, r, r.Y, h2 - k * h2, novo, 1); Parte(c, r, m - k * h2, k * h2, velho, k); Parte(c, r, m, h2, velho, 1); }
        else { Parte(c, r, r.Y, h2, novo, 1); Parte(c, r, m, k * h2, novo, k); Parte(c, r, m + k * h2, h2 - k * h2, velho, 1); }
        c.Ret(new RectangleF(r.X, m - 0.6f, r.Width, 1.2f), Color.FromArgb(210, 0, 0, 0));
    }
    // Faixa [y, y+h] da placa escura com o dígito, achatada por k em torno do meio (a aba que vira).
    static void Parte(Ctx c, RectangleF r, float y, float h, char ch, float k)
    {
        if (h < 0.1f) return;
        var g = c.G; var st = g.Save(); float m = r.Y + r.Height / 2;
        g.SetClip(new RectangleF(r.X, y, r.Width, h), CombineMode.Intersect);
        g.TranslateTransform(0, m); g.ScaleTransform(1, Math.Max(k, 0.02f)); g.TranslateTransform(0, -m);
        using (var pa = Ctx.Caminho(r, 5)) using (var b = new LinearGradientBrush(RectangleF.Inflate(r, 0, 1), Color.FromArgb(48, 48, 52), Color.FromArgb(20, 20, 22), 90f)) g.FillPath(b, pa);
        c.Texto(ch.ToString(), r, 24, Color.White, P.Negrito);
        if (k < 1) c.Ret(r, Color.FromArgb((int)(90 * (1 - k)), Color.Black), 5);   // sombra da aba virando
        g.Restore(st);
    }
}

class RelogioMundo : RelogioW
{
    public override string Id => "mundo";
    public override string Nome => "Relógios do mundo";
    public override string Descricao => "Três relógios analógicos das cidades que você escolher.";
    public override float Largura => 124;
    public override SizeF Painel => new(300, 182);
    string[] Nomes { get { var n = Ler("cidades", new[] { "Nova York", "Londres", "Tóquio" }); Array.Resize(ref n, 3); return n; } }
    string chave; (string nome, TimeZoneInfo tz)[] fusos;
    (string nome, TimeZoneInfo tz)[] Fusos() { var n = Nomes; var k = string.Join("|", n); if (k != chave) { chave = k; fusos = n.Select(RelogioUtil.Fuso).ToArray(); } return fusos; }
    public override string Dica => string.Join("\n", Fusos().Where(f => f.tz != null).Select(f => $"{f.nome}: {RelogioUtil.HoraC(TimeZoneInfo.ConvertTime(DateTime.UtcNow, f.tz))} ({RelogioUtil.Diferenca(f.tz)})"));
    public override void Desenhar(Ctx c, RectangleF r)
    {
        var f = Fusos(); float w = (r.Width - 8) / 3;
        for (int i = 0; i < 3; i++)
        {
            float x = r.X + 4 + i * w;
            RelogioUtil.Cidade(c, new RectangleF(x + (w - 26) / 2, r.Y + 3, 26, 26), f[i].tz);
            c.Texto(RelogioUtil.Sigla(f[i].nome), new RectangleF(x, r.Y + 30, w, 12), 9.5f, c.T.Texto2, P.Negrito);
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
    public override float Largura => Cfg.D.H12 ? 176 : 164;
    public override SizeF Painel => new(280, 118);
    string chave; (string nome, TimeZoneInfo tz) fuso;
    (string nome, TimeZoneInfo tz) Fuso() { var s = Ler("cidade", "Londres"); if (s != chave) { chave = s; fuso = RelogioUtil.Fuso(s); } return fuso; }
    public override string Dica => Fuso().tz is { } tz ? $"{fuso.nome}: {RelogioUtil.HoraC(TimeZoneInfo.ConvertTime(DateTime.UtcNow, tz))} ({RelogioUtil.Diferenca(tz)})" : Nome;
    public override void Desenhar(Ctx c, RectangleF r)
    {
        var f = Fuso();
        if (f.tz == null) { c.Texto("Definir cidade", r, 11, c.T.Texto2); return; }
        var t = TimeZoneInfo.ConvertTime(DateTime.UtcNow, f.tz);
        float aw = r.Width - RelogioUtil.HoraDir(c, t, r.Right - 10, r.Y + 30, 22) - 30;
        c.Circulo(new RectangleF(r.X + 10, r.Y + 11.5f, 7, 7), t.Hour is >= 6 and < 18 ? Ctx.Amarelo : Color.FromArgb(150, 160, 215));
        c.Texto(f.nome, new RectangleF(r.X + 21, r.Y + 7, aw - 11, 16), 12.5f, null, P.Negrito, Al.Ini);
        string dia = t.Date > DateTime.Today ? "Amanhã" : t.Date < DateTime.Today ? "Ontem" : "Hoje";
        c.Texto($"{dia}, {RelogioUtil.Diferenca(f.tz)}", new RectangleF(r.X + 10, r.Y + 24, aw, 13), 10, c.T.Texto2, h: Al.Ini);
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
    public override float Largura => 214;
    public override void Tick() => ClimaDados.Tick();
    public override void Desenhar(Ctx c, RectangleF r)
    {
        var hoje = DateTime.Today; float w = (r.Width - 12) / 7;
        c.Texto(RelogioUtil.Cap(hoje.ToString("MMMM", RelogioUtil.Pt)), new RectangleF(r.X + 9, r.Y + 2, 110, 14), 11, null, P.Negrito, Al.Ini);
        ClimaDados.Mini(c, new RectangleF(r.X + 110, r.Y + 2, r.Width - 118, 14), 10.5f, true);
        for (int i = 0; i < 7; i++)
        {
            var d = hoje.AddDays(i); var q = new RectangleF(r.X + 7 + i * w, r.Y + 16, w - 2, 26);
            if (i == 0) c.Ret(q, Ctx.Azul, 7);                                    // hoje em azul
            c.Texto(RelogioUtil.Cap(RelogioUtil.Curto(d, "ddd")), q with { Y = q.Y + 2, Height = 10 }, 9, i == 0 ? Color.White : c.T.Texto2, P.Semi);
            c.Texto(d.Day.ToString(), q with { Y = q.Y + 12, Height = 13 }, 12, i == 0 ? Color.White : c.T.Texto, P.Negrito);
        }
    }
}

class RelogioHoje : RelogioW
{
    public override string Id => "hoje";
    public override string Nome => "Hoje";
    public override string Descricao => "Dia da semana, data, hora e clima num tile só.";
    public override float Largura => 160;
    public override void Tick() => ClimaDados.Tick();
    public override void Desenhar(Ctx c, RectangleF r)
    {
        var n = DateTime.Now;
        c.Texto(RelogioUtil.Semana(n).ToUpper(), new RectangleF(r.X + 10, r.Y + 6, 80, 12), 9.5f, Ctx.Vermelho, P.Negrito, Al.Ini);
        c.Texto(RelogioUtil.Curto(n, "d 'de' MMM"), new RectangleF(r.X + 10, r.Y + 18, 82, 21), 16, null, P.Negrito, Al.Ini);
        c.Ret(new RectangleF(r.X + 94, r.Y + 9, 1, r.Height - 18), c.T.Borda);
        RelogioUtil.HoraDir(c, n, r.Right - 9, r.Y + 20, 15);
        ClimaDados.Mini(c, new RectangleF(r.X + 98, r.Y + 24, r.Width - 107, 14), 10.5f, true, c.T.Texto2);
    }
}

class RelogioData : RelogioW
{
    public override string Id => "data";
    public override string Nome => "Data";
    public override string Descricao => "A data completa, em destaque.";
    public override float Largura => 146;
    public override void Desenhar(Ctx c, RectangleF r)
    {
        var n = DateTime.Now;
        c.Texto(RelogioUtil.Cap(n.ToString("dddd", RelogioUtil.Pt)), new RectangleF(r.X + 10, r.Y + 5, r.Width - 16, 14), 11, c.T.Texto2, P.Semi, Al.Ini);
        c.Texto(n.ToString("d 'de' MMMM", RelogioUtil.Pt), new RectangleF(r.X + 10, r.Y + 19, r.Width - 16, 21), 16, null, P.Negrito, Al.Ini);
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
        var n = DateTime.Now;
        c.Texto(RelogioUtil.Curto(n, "ddd").ToUpper(), new RectangleF(r.X, r.Y + 5, r.Width, 11), 9, Ctx.Vermelho, P.Negrito);
        c.Texto(n.Day.ToString(), new RectangleF(r.X, r.Y + 15, r.Width, 25), 22);
    }
}

class RelogioAnalogico : RelogioW
{
    public override string Id => "analogico";
    public override string Nome => "Analógico minimalista";
    public override string Descricao => "Ponteiros e marcas das horas num mostrador escuro.";
    public override float Largura => 44;
    public override void Desenhar(Ctx c, RectangleF r) =>
        RelogioUtil.Mostrador(c, new RectangleF(r.X + 4, r.Y + 4, 36, 36), DateTime.Now, Color.FromArgb(32, 34, 42), Color.White, 12, true);
}

class RelogioSegmentos : RelogioW
{
    public override string Id => "segmentos";
    public override string Nome => "Relógio de segmentos";
    public override string Descricao => "A hora em sete segmentos, sob o dia da semana e a data.";
    public override float Largura => 126;
    static readonly int[] Mapa = [0x3F, 0x06, 0x5B, 0x4F, 0x66, 0x6D, 0x7D, 0x07, 0x7F, 0x6F];   // bits a..g
    public override void Desenhar(Ctx c, RectangleF r)
    {
        var n = DateTime.Now; var s = n.ToString(Cfg.D.H12 ? "hhmm" : "HHmm"); var dia = RelogioUtil.Semana(n).ToUpper();
        var pi = new RectangleF(r.X + 8, r.Y + 4, c.Medir(dia, 7.5f, P.Negrito).Width + 10, 11);       // dia da semana na pílula vermelha
        c.Borda(pi, Ctx.Vermelho, 5.5f); c.Texto(dia, pi, 7.5f, Ctx.Vermelho, P.Negrito);
        c.Texto(RelogioUtil.Curto(n, "d MMM").ToUpper() + (Cfg.D.H12 ? n.ToString(" tt", RelogioUtil.Inv) : ""), new RectangleF(pi.Right + 5, r.Y + 3, r.Right - pi.Right - 9, 13), 10.5f, null, P.Negrito, Al.Ini);
        float dw = 22, dh = 23, x = r.X + (r.Width - 106) / 2, y = r.Y + 18;
        for (int i = 0; i < 4; i++)
        {
            if (i == 2) { if (n.Second % 2 == 0) foreach (var dy in new[] { 6f, 15f }) c.Ret(new RectangleF(x - 0.3f, y + dy, 2.6f, 2.6f), c.T.Texto, 1.3f); x += 6; }
            Digito(c, x, y, dw, dh, 3.4f, Mapa[s[i] - '0']); x += dw + 4;
        }
    }
    static void Digito(Ctx c, float x, float y, float w, float h, float t, int m)
    {
        float s = h / 2 - t * 0.9f;
        RectangleF[] seg =
        [
            new(x + t * 0.7f, y, w - 1.4f * t, t), new(x + w - t, y + t * 0.6f, t, s), new(x + w - t, y + h / 2 + t * 0.3f, t, s),
            new(x + t * 0.7f, y + h - t, w - 1.4f * t, t), new(x, y + h / 2 + t * 0.3f, t, s), new(x, y + t * 0.6f, t, s), new(x + t * 0.7f, y + h / 2 - t / 2, w - 1.4f * t, t),
        ];
        for (int i = 0; i < 7; i++) c.Ret(seg[i], (m >> i & 1) == 1 ? c.T.Texto : Color.FromArgb(26, c.T.Texto), t / 2);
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
        var n = DateTime.Now; var d = ClimaDados.D; float m = r.Y + 22; var verm = Color.FromArgb(255, 62, 22);
        c.Ret(r with { Height = 22 }, verm, 11); c.Ret(new RectangleF(r.X, r.Y + 11, r.Width, 11), verm);                  // hora: bloco vermelho em cima
        c.Ret(new RectangleF(r.X, m, 21, 22), Color.Black, 11); c.Ret(new RectangleF(r.X, m, 21, 11), Color.Black); c.Ret(new RectangleF(r.X + 10, m, 11, 22), Color.Black);
        string h = RelogioUtil.Hora(n), ap = Cfg.D.H12 ? n.ToString("tt", RelogioUtil.Inv) : ""; var esc = Color.FromArgb(18, 18, 18);
        float x = r.X + (r.Width - c.Medir(h, 13, P.Negrito).Width - (ap == "" ? 0 : c.Medir(ap, 6.5f, P.Negrito).Width + 1)) / 2;
        x = RelogioUtil.Base(c, h, x, r.Y + 16, 13, esc);
        if (ap != "") RelogioUtil.Base(c, ap, x + 1, r.Y + 16, 6.5f, esc);
        c.Texto(RelogioUtil.Cap(RelogioUtil.Curto(n, "ddd")), new RectangleF(r.X, m + 2, 21, 9), 7.5f, Color.White, P.Semi);       // dia: bloco preto
        c.Texto(n.Day.ToString(), new RectangleF(r.X, m + 9, 21, 13), 11, Color.White, P.Negrito);
        var t = new RectangleF(r.X + 24, m + 2.5f, 17, 17); c.Circulo(t, Color.FromArgb(208, 208, 214));                         // temperatura: círculo cinza
        c.Texto(d == null ? "—" : ClimaDados.Graus(d.Temp), t, 7.5f, esc, P.Negrito);
        if (c.Sobre(r)) c.Ret(r, Color.FromArgb(24, 255, 255, 255), 12);
    }
    public override string Dica => DateTime.Now.ToString("D", RelogioUtil.Pt) + (ClimaDados.D is { } d ? $"\n{ClimaDados.Desc(d.Cod)}, {ClimaDados.Graus(d.Temp)} em {d.Nome}" : "");
}
