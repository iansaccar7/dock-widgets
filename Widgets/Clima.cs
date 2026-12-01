using System.Drawing.Drawing2D;
using System.Globalization;
using System.Text.Json;

// Previsão de uma cidade (horários no fuso da cidade).
class ClimaPrev
{
    public string Busca, Nome; public double Lat, Lon; public int Offset;
    public float Temp, Vento, Chuva, Umidade; public int Cod; public bool Dia;
    public List<(DateTime t, float temp, int cod, bool dia)> Horas = new();
    public List<(DateTime d, float max, float min, int cod, int prob, DateTime nascer, DateTime por)> Dias = new();
    public DateTime Agora => DateTime.UtcNow.AddSeconds(Offset);
}

// Serviço compartilhado (Open-Meteo, sem chave): geocoding da cidade e previsão a cada 30 min.
static class ClimaDados
{
    public static ClimaPrev D; public static string Erro;
    static ClimaPrev novo; static string carregada; static DateTime proxima; static bool ocupado;
    public static string Cidade => Cfg.Ler("clima.cidade", "").Trim();

    public static void Tick()
    {
        var cid = Cidade;
        if (cid != carregada) { carregada = cid; D = null; Erro = null; proxima = default; }
        var n = novo; novo = null;
        if (n != null && n.Busca == cid)       // Cfg só na thread da interface
        {
            D = n; Cfg.Por("clima.lat", n.Lat); Cfg.Por("clima.lon", n.Lon); Cfg.Por("clima.nome", n.Nome);
            Cfg.Por("clima.nascer", n.Dias[0].nascer.ToString("HH:mm", CultureInfo.InvariantCulture));
            Cfg.Por("clima.por", n.Dias[0].por.ToString("HH:mm", CultureInfo.InvariantCulture));
        }
        if (cid == "" || ocupado || DateTime.Now < proxima) return;
        ocupado = true; proxima = DateTime.Now.AddMinutes(30);
        double? lat = Cfg.Ler<double?>("clima.lat", null), lon = Cfg.Ler<double?>("clima.lon", null); var nome = Cfg.Ler("clima.nome", cid);
        Task.Run(async () =>
        {
            try { novo = await Buscar(cid, lat, lon, nome); Erro = null; }
            catch (Exception e) { bool rede = e is HttpRequestException or TaskCanceledException; Erro = rede ? "Sem conexão" : "Cidade não encontrada"; if (rede) proxima = DateTime.Now.AddMinutes(2); }
            ocupado = false;
        });
    }

    // Nova cidade (do campo no card): esquece coordenadas e busca de novo.
    public static void Definir(string v)
    {
        Cfg.Por("clima.cidade", v.Trim());
        foreach (var k in new[] { "clima.lat", "clima.lon", "clima.nome", "clima.nascer", "clima.por" }) Cfg.D.Extra.Remove(k);
        carregada = null; Tick();
    }

    static async Task<ClimaPrev> Buscar(string cid, double? lat, double? lon, string nome)
    {
        if (lat == null || lon == null)
        {
            using var g = JsonDocument.Parse(await Net.Http.GetStringAsync("https://geocoding-api.open-meteo.com/v1/search?count=1&language=pt&name=" + Uri.EscapeDataString(cid)));
            var a = g.RootElement.GetProperty("results")[0];
            lat = a.GetProperty("latitude").GetDouble(); lon = a.GetProperty("longitude").GetDouble(); nome = a.GetProperty("name").GetString();
        }
        using var doc = JsonDocument.Parse(await Net.Http.GetStringAsync(FormattableString.Invariant($"https://api.open-meteo.com/v1/forecast?latitude={lat}&longitude={lon}") +
            "&current=temperature_2m,weather_code,wind_speed_10m,precipitation,relative_humidity_2m,is_day&hourly=temperature_2m,weather_code,is_day" +
            "&daily=weather_code,temperature_2m_max,temperature_2m_min,sunrise,sunset,precipitation_probability_max&timezone=auto&forecast_days=4&forecast_hours=12"));
        var j = doc.RootElement; var c = j.GetProperty("current"); var h = j.GetProperty("hourly"); var d = j.GetProperty("daily");
        var p = new ClimaPrev
        {
            Busca = cid, Nome = nome, Lat = lat.Value, Lon = lon.Value, Offset = j.GetProperty("utc_offset_seconds").GetInt32(),
            Temp = F(c, "temperature_2m"), Cod = (int)F(c, "weather_code"), Vento = F(c, "wind_speed_10m"), Chuva = F(c, "precipitation"),
            Umidade = F(c, "relative_humidity_2m"), Dia = F(c, "is_day") == 1,
        };
        for (int i = 0; i < h.GetProperty("time").GetArrayLength(); i++)
            p.Horas.Add((T(h, "time", i), F(h, "temperature_2m", i), (int)F(h, "weather_code", i), F(h, "is_day", i) == 1));
        for (int i = 0; i < d.GetProperty("time").GetArrayLength(); i++)
            p.Dias.Add((T(d, "time", i), F(d, "temperature_2m_max", i), F(d, "temperature_2m_min", i), (int)F(d, "weather_code", i),
                (int)F(d, "precipitation_probability_max", i), T(d, "sunrise", i), T(d, "sunset", i)));
        if (p.Dias.Count == 0) throw new Exception();
        return p;
    }
    static float F(JsonElement e, string k, int i = -1) { var v = e.GetProperty(k); if (i >= 0) v = v[i]; return v.ValueKind == JsonValueKind.Number ? v.GetSingle() : 0; }
    static DateTime T(JsonElement e, string k, int i) => DateTime.Parse(e.GetProperty(k)[i].GetString(), CultureInfo.InvariantCulture);

    public static string Graus(float v) => (MathF.Round(v) + 0f).ToString("0") + "°";
    public static string Desc(int c) => c switch
    {
        0 => "Céu limpo", 1 => "Quase limpo", 2 => "Parcialmente nublado", 3 => "Nublado", 45 or 48 => "Neblina",
        51 or 53 or 55 => "Garoa", 56 or 57 => "Garoa congelante", 61 => "Chuva fraca", 63 => "Chuva", 65 => "Chuva forte", 66 or 67 => "Chuva congelante",
        71 => "Neve fraca", 73 => "Neve", 75 => "Neve forte", 77 => "Grãos de neve", 80 => "Pancadas leves", 81 => "Pancadas de chuva", 82 => "Pancadas fortes",
        85 or 86 => "Pancadas de neve", 95 => "Trovoada", 96 or 99 => "Trovoada com granizo", _ => "—",
    };

    // Ícone colorido por código WMO, desenhado com formas (a Segoe Fluent Icons é monocromática). s = lado do ícone.
    public static void Icone(Ctx c, int cod, bool dia, RectangleF r, float s)
    {
        float x = r.X + r.Width / 2, y = r.Y + r.Height / 2;
        if (cod <= 1) { Astro(c, x, y, s, dia); return; }
        if (cod == 2) { Astro(c, x + s * 0.17f, y - s * 0.15f, s * 0.7f, dia); Nuvem(c, x - s * 0.06f, y + s * 0.1f, s * 0.78f, false); return; }
        bool chuva = cod is (>= 51 and <= 67) or (>= 80 and <= 82), neve = cod is (>= 71 and <= 77) or 85 or 86, raio = cod >= 95;
        float ny = cod == 3 ? y : y - s * 0.13f, b = ny + s * 0.34f;          // nuvem e o que cai embaixo dela
        Nuvem(c, x, ny, s * 0.9f, chuva || raio);
        for (int i = -1; i <= 1; i++)
        {
            float dx = x + i * s * 0.24f;
            if (chuva) c.Linha(new(dx + s * 0.04f, b), new(dx - s * 0.03f, b + s * 0.13f), Color.FromArgb(64, 156, 255), s * 0.08f);
            if (neve) c.Circulo(new RectangleF(dx - s * 0.05f, b + s * 0.02f, s * 0.1f, s * 0.1f), Color.FromArgb(150, 210, 255));
            if (cod is 45 or 48 && i < 1) c.Linha(new(x - s * (0.34f - i * 0.1f), b + s * (0.15f + i * 0.11f)), new(x + s * (0.3f + i * 0.1f), b + s * (0.15f + i * 0.11f)), Color.FromArgb(160, 168, 182), s * 0.07f);
        }
        if (raio)
        {
            PointF Q(float a, float d) => new(x + a * s, b - s * 0.06f + d * s);
            using var br = new SolidBrush(Ctx.Amarelo);
            c.G.FillPolygon(br, new[] { Q(0.02f, 0), Q(-0.1f, 0.15f), Q(-0.01f, 0.15f), Q(-0.06f, 0.28f), Q(0.1f, 0.1f), Q(0.01f, 0.1f), Q(0.08f, 0) });
        }
    }
    // Sol amarelo com raios, ou lua crescente.
    static void Astro(Ctx c, float x, float y, float s, bool dia)
    {
        if (dia)
        {
            for (int i = 0; i < 8; i++)
            {
                float co = MathF.Cos(i * MathF.PI / 4) * s, si = MathF.Sin(i * MathF.PI / 4) * s;
                c.Linha(new(x + co * 0.34f, y + si * 0.34f), new(x + co * 0.46f, y + si * 0.46f), Color.FromArgb(255, 200, 20), s * 0.075f);
            }
            var n = new RectangleF(x - s * 0.25f, y - s * 0.25f, s * 0.5f, s * 0.5f);
            using var b = new LinearGradientBrush(n, Color.FromArgb(255, 224, 70), Color.FromArgb(255, 168, 0), 90f); c.G.FillEllipse(b, n);
            return;
        }
        // círculo menos outro deslocado para cima e à direita (arcos pelos pontos de interseção)
        float R = s * 0.36f, r2 = R * 0.82f, dx = R * 0.62f, dy = -R * 0.5f, d = MathF.Sqrt(dx * dx + dy * dy), A = (R * R - r2 * r2 + d * d) / (2 * d), g = 180 / MathF.PI;
        float al = MathF.Acos(A / R) * g, be = MathF.Acos((d - A) / r2) * g, fc = MathF.Atan2(dy, dx) * g;
        using var p = new GraphicsPath();
        p.AddArc(x - R, y - R, 2 * R, 2 * R, fc + al, 360 - 2 * al);
        p.AddArc(x + dx - r2, y + dy - r2, 2 * r2, 2 * r2, fc + 180 + be, -2 * be);
        using var br = new SolidBrush(Color.FromArgb(255, 224, 138)); c.G.FillPath(br, p);
    }
    // Nuvem branca (ou cinza, com chuva): base arredondada + dois "morros".
    static void Nuvem(Ctx c, float x, float y, float w, bool escura)
    {
        using var p = new GraphicsPath(FillMode.Winding);
        using (var b0 = Ctx.Caminho(new RectangleF(x - w * 0.5f, y, w, w * 0.3f), w * 0.15f)) p.AddPath(b0, false);
        p.AddEllipse(x - w * 0.19f, y - w * 0.27f, w * 0.54f, w * 0.54f);
        p.AddEllipse(x - w * 0.39f, y - w * 0.11f, w * 0.34f, w * 0.34f);
        using (var pen = new Pen(Color.FromArgb(45, 0, 0, 0), 1.6f)) c.G.DrawPath(pen, p);
        using var b = new LinearGradientBrush(new RectangleF(x - w / 2, y - w * 0.28f, w, w * 0.6f), escura ? Color.FromArgb(214, 219, 228) : Color.White,
            escura ? Color.FromArgb(148, 158, 174) : Color.FromArgb(204, 212, 226), 90f);
        c.G.FillPath(b, p);
    }
    // Gota azul (chuva), centrada em x, y.
    public static void Gota(Ctx c, float x, float y, float s, Color cor)
    {
        float r = s * 0.28f, cy = y + s * 0.14f;
        using var p = new GraphicsPath(); p.AddArc(x - r, cy - r, 2 * r, 2 * r, -30, 240); p.AddLine(x - r * 0.866f, cy - r * 0.5f, x, cy - 2 * r); p.CloseFigure();
        using var b = new SolidBrush(cor); c.G.FillPath(b, p);
    }
    // Ícone + temperatura atual (usado pelos relógios); dir = encostado à direita.
    public static void Mini(Ctx c, RectangleF r, float tam = 15, bool dir = false, Color? cor = null)
    {
        if (D == null) { c.Texto("—", r, tam, c.T.Texto2, h: dir ? Al.Fim : Al.Ini); return; }
        var t = Graus(D.Temp); float tw = c.Medir(t, tam, P.Semi).Width, iw = tam * 1.3f, x = dir ? r.Right - tw - iw - 2 : r.X;
        Icone(c, D.Cod, D.Dia, new RectangleF(x, r.Y, iw, r.Height), iw);
        c.Texto(t, new RectangleF(x + iw + 2, r.Y, tw + 4, r.Height), tam, cor, P.Semi, Al.Ini);
    }
}

// Base dos widgets de clima: todos abrem o mesmo card (previsão completa + cidade).
abstract class ClimaW : Widget
{
    public override string Categoria => Cat.Clima;
    public override SizeF Painel => new(340, 300);
    public override string Dica => D is { } d ? $"{ClimaDados.Desc(d.Cod)}, {ClimaDados.Graus(d.Temp)} em {d.Nome}" : Nome;
    public override void Tick() => ClimaDados.Tick();
    protected static ClimaPrev D => ClimaDados.D;
    protected static readonly CultureInfo Pt = new("pt-BR");
    protected static string Gr(float v) => ClimaDados.Graus(v);
    protected static string Dsem(DateTime d) { var s = d.ToString("ddd", Pt).Replace(".", ""); return char.ToUpper(s[0]) + s[1..]; }   // "Sex"

    // Sem previsão: "Definir cidade", o erro ou "Carregando…".
    protected static bool Vazio(Ctx c, RectangleF r, Color? cor = null)
    {
        if (D != null) return false;
        c.Texto(ClimaDados.Cidade == "" ? "Definir cidade" : ClimaDados.Erro ?? "Carregando…", r, 11, cor ?? c.T.Texto2);
        return true;
    }
    // Ícone grande, temperatura em negrito e uma linha cinza embaixo (lado esquerdo dos tiles).
    protected static void Agora(Ctx c, RectangleF r, string sub, float lw)
    {
        ClimaDados.Icone(c, D.Cod, D.Dia, new RectangleF(r.X + 4, r.Y, 28, r.Height), 26);
        c.Texto(Gr(D.Temp), new RectangleF(r.X + 35, r.Y + 4, lw - 35, 22), 19, null, P.Negrito, Al.Ini);
        c.Texto(sub, new RectangleF(r.X + 36, r.Y + 26, lw - 36, 13), 9.5f, c.T.Texto2, h: Al.Ini);
    }
    // Coluna rótulo / ícone / temperatura (por hora e próximos dias); a mínima vai ao lado, em cinza.
    protected static void Coluna(Ctx c, RectangleF q, string rot, int cod, bool dia, float temp, float? min = null, bool forte = false)
    {
        c.Texto(rot, new RectangleF(q.X, q.Y + 3, q.Width, 11), 9.5f, forte ? c.T.Texto : c.T.Texto2, forte ? P.Negrito : P.Semi);
        ClimaDados.Icone(c, cod, dia, new RectangleF(q.X, q.Y + 14, q.Width, 15), 15);
        string t = Gr(temp), m = min is float v ? Gr(v) : "";
        float wt = c.Medir(t, 11, P.Negrito).Width, wm = m == "" ? 0 : c.Medir(m, 10).Width + 3, x = q.X + (q.Width - wt - wm) / 2;
        c.Texto(t, new RectangleF(x, q.Y + 29, wt + 4, 13), 11, null, P.Negrito, Al.Ini);
        if (m != "") c.Texto(m, new RectangleF(x + wt + 3, q.Y + 29.5f, wm + 4, 13), 10, c.T.Texto2, h: Al.Ini);
    }
    protected static void Horas(Ctx c, RectangleF r, int n, bool realce = false)
    {
        float w = r.Width / n;
        for (int i = 0; i < n && i < D.Horas.Count; i++)
        {
            var h = D.Horas[i]; var q = new RectangleF(r.X + i * w, r.Y, w, r.Height);
            if (realce && i == 0) c.Ret(RectangleF.Inflate(q, -1, -3), Color.FromArgb(26, c.T.Texto), 8);   // coluna "Agora" realçada
            Coluna(c, q, i == 0 && w >= 28 ? "Agora" : h.t.ToString(Cfg.D.H12 ? "htt" : "H'h'", CultureInfo.InvariantCulture), h.cod, h.dia, h.temp, forte: realce && i == 0);
        }
    }
    // Valor em cima, rótulo embaixo.
    protected static void Celula(Ctx c, RectangleF q, string rot, string val, float tam)
    {
        c.Texto(val, q with { Height = q.Height * 0.58f }, tam, null, P.Semi);
        c.Texto(rot, new RectangleF(q.X, q.Y + q.Height * 0.6f, q.Width, q.Height * 0.4f), 11, c.T.Texto2);
    }

    public override void DesenharPainel(Ctx c, RectangleF r)
    {
        var v = c.Entrada(new RectangleF(r.X, r.Bottom - 30, r.Width, 30), "clima.cidade", "Cidade (ex.: São Paulo) e Enter", out bool ok, ClimaDados.Cidade);
        if (ok) ClimaDados.Definir(v);
        if (D == null)
        {
            c.Icone("", new RectangleF(r.X, r.Y + 70, r.Width, 60), 44, c.T.Texto2);
            c.Texto(ClimaDados.Cidade == "" ? "Digite sua cidade abaixo para ver o clima." : ClimaDados.Erro ?? "Carregando…", new RectangleF(r.X, r.Y + 140, r.Width, 24), 13, c.T.Texto2);
            return;
        }
        var hj = D.Dias[0];
        // cabeçalho
        ClimaDados.Icone(c, D.Cod, D.Dia, new RectangleF(r.X, r.Y + 2, 46, 46), 42);
        c.Texto(Gr(D.Temp), new RectangleF(r.X + 52, r.Y, 100, 50), 34, null, P.Negrito, Al.Ini);
        c.Texto(ClimaDados.Desc(D.Cod), new RectangleF(r.X + 140, r.Y + 6, r.Width - 140, 20), 15, null, P.Semi, Al.Fim);
        c.Texto($"{D.Nome}  ↑{Gr(hj.max)} ↓{Gr(hj.min)}", new RectangleF(r.X + 120, r.Y + 28, r.Width - 120, 16), 11.5f, c.T.Texto2, h: Al.Fim);
        // detalhes
        string hm = Cfg.D.H12 ? "h:mm" : "HH:mm"; float w = r.Width / 4, y = r.Y + 58;
        Celula(c, new RectangleF(r.X, y, w, 36), "Vento", $"{D.Vento:0} km/h", 13);
        Celula(c, new RectangleF(r.X + w, y, w, 36), "Umidade", $"{D.Umidade:0}%", 13);
        Celula(c, new RectangleF(r.X + 2 * w, y, w, 36), "Chuva agora", $"{D.Chuva:0.#} mm", 13);
        Celula(c, new RectangleF(r.X + 3 * w, y, w, 36), "Nascer · pôr", $"{hj.nascer.ToString(hm)}–{hj.por.ToString(hm)}", 12);
        // próximas 12 horas
        var hr = new RectangleF(r.X, r.Y + 102, r.Width, 54); c.Card(hr);
        Horas(c, RectangleF.Inflate(hr, -4, -5), 12);
        // 4 dias
        var dr = new RectangleF(r.X, r.Y + 164, r.Width, 96); c.Card(dr);
        float lo = D.Dias.Min(x => x.min), hi = Math.Max(D.Dias.Max(x => x.max), lo + 1);
        for (int i = 0; i < D.Dias.Count && i < 4; i++)
        {
            var d = D.Dias[i]; float yy = dr.Y + 4 + i * 22, x = dr.X + 10;
            c.Texto(i == 0 ? "Hoje" : Dsem(d.d), new RectangleF(x, yy, 44, 22), 12.5f, null, P.Semi, Al.Ini);
            ClimaDados.Icone(c, d.cod, true, new RectangleF(x + 44, yy, 24, 22), 18);
            if (d.prob > 0) c.Texto($"{d.prob}%", new RectangleF(x + 70, yy, 36, 22), 11, Ctx.Azul, h: Al.Ini);
            c.Texto(Gr(d.min), new RectangleF(x + 104, yy, 32, 22), 12, c.T.Texto2, h: Al.Fim);
            var b = new RectangleF(x + 144, yy + 9, dr.Right - x - 196, 4); c.Ret(b, Color.FromArgb(36, c.T.Texto), 2);
            c.Ret(new RectangleF(b.X + b.Width * (d.min - lo) / (hi - lo), b.Y, Math.Max(4, b.Width * (d.max - d.min) / (hi - lo)), 4), Ctx.Laranja, 2);
            c.Texto(Gr(d.max), new RectangleF(dr.Right - 46, yy, 36, 22), 12, null, P.Semi, Al.Fim);
        }
    }
}

class ClimaAgora : ClimaW
{
    public override string Id => "clima";
    public override string Nome => "Clima";
    public override string Descricao => "Temperatura agora, com a máxima e a mínima de hoje.";
    public override float Largura => 94;
    public override void Desenhar(Ctx c, RectangleF r)
    {
        if (!Vazio(c, r)) Agora(c, r, $"↑{Gr(D.Dias[0].max)} ↓{Gr(D.Dias[0].min)}", r.Width);
    }
}

class ClimaDetalhes : ClimaW
{
    public override string Id => "clima_detalhes";
    public override string Nome => "Detalhes do clima";
    public override string Descricao => "Vento, chance de chuva e a variação do dia.";
    public override float Largura => 172;
    public override void Desenhar(Ctx c, RectangleF r)
    {
        if (Vazio(c, r)) return;
        var h = D.Dias[0]; var azul = Color.FromArgb(64, 156, 255);
        Agora(c, r, ClimaDados.Desc(D.Cod), 92);
        c.Ret(new RectangleF(r.X + 94, r.Y + 9, 1, r.Height - 18), c.T.Borda);
        float x = r.X + 102, y = r.Y + 3.5f, lh = 12.4f;
        for (int i = 0; i < 3; i++) c.Linha(new(x + (i == 1 ? 0 : 1.5f), y + 3 + i * 3.2f), new(x + new[] { 8f, 10, 6 }[i], y + 3 + i * 3.2f), azul, 1.3f);   // vento
        ClimaDados.Gota(c, x + 5, y + lh * 1.5f, 10, azul);
        c.Texto("↑↓", new RectangleF(x - 1, y + 2 * lh, 14, lh), 9, Ctx.Laranja, P.Negrito, Al.Ini);
        var t = new RectangleF(x + 15, y, r.Right - x - 18, lh);
        c.Texto($"{D.Vento:0} km/h", t, 10.5f, null, P.Semi, Al.Ini);
        c.Texto($"{h.prob}%", t with { Y = y + lh }, 10.5f, null, P.Semi, Al.Ini);
        c.Texto($"{Gr(h.max)} / {Gr(h.min)}", t with { Y = y + 2 * lh }, 10.5f, null, P.Semi, Al.Ini);
    }
}

class ClimaPrevisao : ClimaW
{
    public override string Id => "previsao";
    public override string Nome => "Hoje e previsão";
    public override string Descricao => "Hoje ao lado dos próximos três dias.";
    public override float Largura => 216;
    public override void Desenhar(Ctx c, RectangleF r)
    {
        if (Vazio(c, r)) return;
        Agora(c, r, "Hoje", 82);
        c.Ret(new RectangleF(r.X + 84, r.Y + 9, 1, r.Height - 18), c.T.Borda);
        float w = (r.Width - 90) / 3;
        for (int i = 1; i < 4 && i < D.Dias.Count; i++)
            Coluna(c, new RectangleF(r.X + 87 + (i - 1) * w, r.Y, w, r.Height), Dsem(D.Dias[i].d), D.Dias[i].cod, true, D.Dias[i].max, D.Dias[i].min);
    }
}

class ClimaStatus : ClimaW
{
    public override string Id => "clima_status";
    public override string Nome => "Clima em palavras";
    public override string Descricao => "As condições por extenso, com a cidade.";
    public override float Largura => 190;
    public override bool Cartao => false;                  // o próprio card é azul (de dia) ou anil (à noite)
    public override void Desenhar(Ctx c, RectangleF r)
    {
        bool dia = D?.Dia != false;
        using (var p = Ctx.Caminho(r, 12)) using (var b = new LinearGradientBrush(r, dia ? Color.FromArgb(92, 168, 255) : Color.FromArgb(60, 74, 132), dia ? Color.FromArgb(30, 108, 230) : Color.FromArgb(22, 28, 62), 50f)) c.G.FillPath(b, p);
        if (c.Sobre(r)) c.Ret(r, Color.FromArgb(28, 255, 255, 255), 12);
        if (Vazio(c, r, Color.White)) return;
        string t = Gr(D.Temp), s = ClimaDados.Desc(D.Cod); float tw = c.Medir(t, 30, P.Leve).Width, aw = r.Width - tw - 52;
        ClimaDados.Icone(c, D.Cod, D.Dia, new RectangleF(r.Right - 32, r.Y + 8, 30, 30), 30);
        c.Texto(t, new RectangleF(r.Right - 35 - tw, r.Y, tw + 4, r.Height), 30, Color.White, P.Leve, Al.Ini);
        c.Texto(s, new RectangleF(r.X + 11, r.Y + 5, aw, 19), Math.Clamp(13.5f * aw / c.Medir(s, 13.5f, P.Negrito).Width, 9.5f, 13.5f), Color.White, P.Negrito, Al.Ini);
        c.Texto(D.Nome, new RectangleF(r.X + 11, r.Y + 24, aw, 15), 11.5f, Color.FromArgb(225, 255, 255, 255), h: Al.Ini);
    }
}

class ClimaHoras : ClimaW
{
    public override string Id => "horario";
    public override string Nome => "Por hora";
    public override string Descricao => "A previsão das próximas seis horas.";
    public override float Largura => 206;
    public override void Desenhar(Ctx c, RectangleF r) { if (!Vazio(c, r)) Horas(c, RectangleF.Inflate(r, -4, 0), 6, true); }
}

class ClimaSol : ClimaW
{
    public override string Id => "sol";
    public override string Nome => "Nascer e pôr do sol";
    public override string Descricao => "Onde o sol está entre o nascer e o pôr.";
    public override float Largura => Cfg.D.H12 ? 150 : 140;
    public override void Desenhar(Ctx c, RectangleF r)
    {
        if (Vazio(c, r)) return;
        var d = D.Dias[0]; string hm = Cfg.D.H12 ? "h:mm tt" : "HH:mm";
        float f = (float)((D.Agora - d.nascer) / (d.por - d.nascer)), k = Math.Clamp(f, 0, 1);
        // arco raso: trecho de um círculo grande que passa pelas pontas e pelo topo
        float W = r.Width - 14, s = 10, R = (W * W / 4 + s * s) / (2 * s), th = MathF.Asin(W / 2 / R) * 180 / MathF.PI, cx = r.X + r.Width / 2, top = r.Y + 8;
        var a = new RectangleF(cx - R, top, 2 * R, 2 * R);
        using (var p = new Pen(Color.FromArgb(55, c.T.Texto), 1.6f)) c.G.DrawArc(p, a, 270 - th, 2 * th);
        if (k > 0.01f) using (var p = new Pen(Ctx.Laranja, 1.8f) { StartCap = LineCap.Round, EndCap = LineCap.Round }) c.G.DrawArc(p, a, 270 - th, 2 * th * k);
        float ang = (270 - th + 2 * th * k) * MathF.PI / 180, sx = cx + R * MathF.Cos(ang), sy = top + R + R * MathF.Sin(ang);
        bool ceu = f is >= 0 and <= 1;
        if (ceu) c.Circulo(new RectangleF(sx - 6, sy - 6, 12, 12), Color.FromArgb(80, Ctx.Amarelo));
        c.Circulo(new RectangleF(sx - 3.5f, sy - 3.5f, 7, 7), ceu ? Ctx.Amarelo : c.T.Texto2);
        Horizonte(c, r.X + 14, r.Y + 33, 12, true);
        Horizonte(c, r.Right - 14, r.Y + 33, 12, false);
        c.Texto(d.nascer.ToString(hm, CultureInfo.InvariantCulture), new RectangleF(r.X + 24, r.Y + 26, 60, 14), 10.5f, null, P.Negrito, Al.Ini);
        c.Texto(d.por.ToString(hm, CultureInfo.InvariantCulture), new RectangleF(r.Right - 84, r.Y + 26, 60, 14), 10.5f, null, P.Negrito, Al.Fim);
    }
    // Meio sol laranja na linha do horizonte, com seta para cima (nascer) ou para baixo (pôr).
    static void Horizonte(Ctx c, float x, float y, float s, bool sobe)
    {
        var cor = Ctx.Laranja; float h = y + s * 0.2f, t = y - s * 0.5f, k = sobe ? 2.5f : -2.5f, b = sobe ? t : t + 2.5f;
        using (var br = new SolidBrush(cor)) c.G.FillPie(br, x - s * 0.28f, h - s * 0.28f, s * 0.56f, s * 0.56f, 180, 180);
        c.Linha(new(x - s * 0.5f, h + 0.6f), new(x + s * 0.5f, h + 0.6f), cor, 1.3f);
        c.Linha(new(x - 2.5f, b + k), new(x, b), cor, 1.3f); c.Linha(new(x, b), new(x + 2.5f, b + k), cor, 1.3f);
    }
    public override string Dica => D is { } d ? $"Nascer do sol {d.Dias[0].nascer:HH:mm} · Pôr do sol {d.Dias[0].por:HH:mm}" : Nome;
}
