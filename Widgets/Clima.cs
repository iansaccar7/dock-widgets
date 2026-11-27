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
    // Ícone por código WMO (Segoe Fluent Icons não tem chuva/neve próprios: nuvem com gotas, asterisco, raio).
    public static void Icone(Ctx c, int cod, bool dia, RectangleF r, float tam)
    {
        var (g, cor) = cod switch
        {
            <= 1 => dia ? ("", Ctx.Laranja) : ("", c.T.Texto),
            2 or 3 => ("", c.T.Texto2),
            45 or 48 => ("", c.T.Texto2),
            >= 95 => ("", Ctx.Laranja),
            (>= 71 and <= 77) or 85 or 86 => ("", Ctx.Ciano),
            _ => ("", Ctx.Azul),
        };
        c.Icone(g, r, tam, cor);
    }
    // Ícone + temperatura atual (usado também pelos relógios).
    public static void Mini(Ctx c, RectangleF r, float tam = 15)
    {
        if (D == null) { c.Texto("—", r, tam, c.T.Texto2); return; }
        Icone(c, D.Cod, D.Dia, r with { Width = tam + 9 }, tam + 3);
        c.Texto(Graus(D.Temp), new RectangleF(r.X + tam + 11, r.Y, r.Width - tam - 11, r.Height), tam, null, P.Semi, Al.Ini);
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

    // Sem previsão: "Definir cidade", o erro ou "Carregando…".
    protected static bool Vazio(Ctx c, RectangleF r)
    {
        if (D != null) return false;
        c.Texto(ClimaDados.Cidade == "" ? "Definir cidade" : ClimaDados.Erro ?? "Carregando…", r, 12, c.T.Texto2);
        return true;
    }
    // Coluna rótulo / ícone / temperatura (por hora e próximos dias).
    protected static void Coluna(Ctx c, RectangleF q, string rot, int cod, bool dia, float temp)
    {
        c.Texto(rot, q with { Height = 13 }, 10.5f, c.T.Texto2);
        ClimaDados.Icone(c, cod, dia, new RectangleF(q.X, q.Y + 13, q.Width, 16), 14);
        c.Texto(Gr(temp), new RectangleF(q.X, q.Y + 29, q.Width, 15), 11.5f, null, P.Semi);
    }
    protected static void Horas(Ctx c, RectangleF r, int n)
    {
        float w = r.Width / n;
        for (int i = 0; i < n && i < D.Horas.Count; i++)
        {
            var h = D.Horas[i];
            Coluna(c, new RectangleF(r.X + i * w, r.Y, w, r.Height), i == 0 && w >= 30 ? "Agora" : h.t.ToString(Cfg.D.H12 ? (w >= 32 ? "h tt" : "ht") : "H'h'", CultureInfo.InvariantCulture), h.cod, h.dia, h.temp);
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
            c.Icone("", new RectangleF(r.X, r.Y + 70, r.Width, 60), 44, c.T.Texto2);
            c.Texto(ClimaDados.Cidade == "" ? "Digite sua cidade abaixo para ver o clima." : ClimaDados.Erro ?? "Carregando…", new RectangleF(r.X, r.Y + 140, r.Width, 24), 13, c.T.Texto2);
            return;
        }
        var hj = D.Dias[0];
        // cabeçalho
        ClimaDados.Icone(c, D.Cod, D.Dia, new RectangleF(r.X, r.Y, 46, 50), 34);
        c.Texto(Gr(D.Temp), new RectangleF(r.X + 50, r.Y, 100, 50), 34, null, P.Semi, Al.Ini);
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
            c.Texto(i == 0 ? "Hoje" : d.d.ToString("ddd", Pt), new RectangleF(x, yy, 44, 22), 12.5f, null, P.Semi, Al.Ini);
            ClimaDados.Icone(c, d.cod, true, new RectangleF(x + 44, yy, 24, 22), 14);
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
    public override float Largura => 96;
    public override void Desenhar(Ctx c, RectangleF r)
    {
        if (Vazio(c, r)) return;
        var h = D.Dias[0];
        ClimaDados.Icone(c, D.Cod, D.Dia, new RectangleF(r.X, r.Y, 32, r.Height), 22);
        c.Texto(Gr(D.Temp), new RectangleF(r.X + 34, r.Y + 4, r.Width - 34, 20), 17, null, P.Semi, Al.Ini);
        c.Texto($"↑{Gr(h.max)} ↓{Gr(h.min)}", new RectangleF(r.X + 34, r.Y + 25, r.Width - 34, 15), 11, c.T.Texto2, h: Al.Ini);
    }
}

class ClimaDetalhes : ClimaW
{
    public override string Id => "clima_detalhes";
    public override string Nome => "Detalhes do clima";
    public override string Descricao => "Vento, chance de chuva e a variação do dia.";
    public override float Largura => 190;
    public override void Desenhar(Ctx c, RectangleF r)
    {
        if (Vazio(c, r)) return;
        var h = D.Dias[0]; float w = r.Width / 3;
        Celula(c, new RectangleF(r.X, r.Y + 3, w, 38), "Vento", $"{D.Vento:0} km/h", 14);
        Celula(c, new RectangleF(r.X + w, r.Y + 3, w, 38), "Chuva", $"{h.prob}%", 14);
        Celula(c, new RectangleF(r.X + 2 * w, r.Y + 3, w, 38), "Dia", $"{Gr(h.min)}–{Gr(h.max)}", 14);
    }
}

class ClimaPrevisao : ClimaW
{
    public override string Id => "previsao";
    public override string Nome => "Hoje e previsão";
    public override string Descricao => "Hoje ao lado dos próximos três dias.";
    public override float Largura => 200;
    public override void Desenhar(Ctx c, RectangleF r)
    {
        if (Vazio(c, r)) return;
        var h = D.Dias[0];
        ClimaDados.Icone(c, D.Cod, D.Dia, new RectangleF(r.X, r.Y, 30, r.Height), 20);
        c.Texto(Gr(D.Temp), new RectangleF(r.X + 32, r.Y + 4, 52, 20), 17, null, P.Semi, Al.Ini);
        c.Texto($"↑{Gr(h.max)} ↓{Gr(h.min)}", new RectangleF(r.X + 32, r.Y + 25, 56, 15), 10.5f, c.T.Texto2, h: Al.Ini);
        c.Ret(new RectangleF(r.X + 90, r.Y + 8, 1, r.Height - 16), c.T.Borda);
        float w = (r.Width - 94) / 3;
        for (int i = 1; i < 4 && i < D.Dias.Count; i++)
            Coluna(c, new RectangleF(r.X + 94 + (i - 1) * w, r.Y, w, r.Height), D.Dias[i].d.ToString("ddd", Pt), D.Dias[i].cod, true, D.Dias[i].max);
    }
}

class ClimaStatus : ClimaW
{
    public override string Id => "clima_status";
    public override string Nome => "Clima em palavras";
    public override string Descricao => "As condições por extenso, com a cidade.";
    public override float Largura => 180;
    public override void Desenhar(Ctx c, RectangleF r)
    {
        if (Vazio(c, r)) return;
        c.Texto(ClimaDados.Desc(D.Cod), new RectangleF(r.X + 4, r.Y + 4, r.Width - 8, 20), 15, null, P.Semi, Al.Ini);
        c.Texto($"{Gr(D.Temp)} em {D.Nome}", new RectangleF(r.X + 4, r.Y + 25, r.Width - 8, 15), 11.5f, c.T.Texto2, h: Al.Ini);
    }
}

class ClimaHoras : ClimaW
{
    public override string Id => "horario";
    public override string Nome => "Por hora";
    public override string Descricao => "A previsão das próximas seis horas.";
    public override float Largura => 210;
    public override void Desenhar(Ctx c, RectangleF r) { if (!Vazio(c, r)) Horas(c, r, 6); }
}

class ClimaSol : ClimaW
{
    public override string Id => "sol";
    public override string Nome => "Nascer e pôr do sol";
    public override string Descricao => "Onde o sol está entre o nascer e o pôr.";
    public override float Largura => 124;
    public override void Desenhar(Ctx c, RectangleF r)
    {
        if (Vazio(c, r)) return;
        var d = D.Dias[0]; string hm = Cfg.D.H12 ? "h:mm" : "HH:mm";
        float f = (float)((D.Agora - d.nascer) / (d.por - d.nascer)), k = Math.Clamp(f, 0, 1), chao = r.Y + 27;
        var a = new RectangleF(r.X + 18, r.Y + 6, r.Width - 36, 42);     // elipse; só a metade de cima aparece
        c.Linha(new(r.X + 4, chao), new(r.Right - 4, chao), Color.FromArgb(60, c.T.Texto), 1);
        using (var p = new Pen(Color.FromArgb(80, c.T.Texto), 1.3f) { DashStyle = DashStyle.Dash }) c.G.DrawArc(p, a, 180, 180);
        if (k > 0.01f) { using var p = new Pen(Ctx.Laranja, 2f); c.G.DrawArc(p, a, 180, 180 * k); }
        double ang = Math.PI * (1 + k);
        float sx = a.X + a.Width / 2 * (1 + (float)Math.Cos(ang)), sy = chao + a.Height / 2 * (float)Math.Sin(ang);
        c.Circulo(new RectangleF(sx - 4.5f, sy - 4.5f, 9, 9), f is >= 0 and <= 1 ? Ctx.Laranja : c.T.Texto2);
        c.Texto(d.nascer.ToString(hm), new RectangleF(r.X + 2, chao + 5, 50, 12), 10.5f, c.T.Texto2, h: Al.Ini);
        c.Texto(d.por.ToString(hm), new RectangleF(r.Right - 52, chao + 5, 50, 12), 10.5f, c.T.Texto2, h: Al.Fim);
    }
    public override string Dica => D is { } d ? $"Nascer do sol {d.Dias[0].nascer:HH:mm} · Pôr do sol {d.Dias[0].por:HH:mm}" : Nome;
}
