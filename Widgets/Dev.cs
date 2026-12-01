using System.Globalization;
using System.Text;
using System.Text.Json;

// HTTP com JSON para os widgets de conta. A chave só vai no cabeçalho, para o próprio serviço.
static class DevHttp
{
    public static async Task<JsonElement> Json(string url, string auth, object corpo = null, params (string k, string v)[] cab)
    {
        using var m = new HttpRequestMessage(corpo == null ? HttpMethod.Get : HttpMethod.Post, url);
        if (auth != null) m.Headers.TryAddWithoutValidation("Authorization", auth);
        foreach (var (k, v) in cab) m.Headers.TryAddWithoutValidation(k, v);
        if (corpo != null) m.Content = new StringContent(JsonSerializer.Serialize(corpo), Encoding.UTF8, "application/json");
        using var r = await Net.Http.SendAsync(m);
        if (!r.IsSuccessStatusCode) throw new HttpRequestException((int)r.StatusCode switch
        {
            401 or 403 => "A chave foi recusada pelo serviço", 404 => "Não encontrado: confira o ID ou o site", 429 => "Limite de consultas; tento de novo mais tarde",
            var n => $"O serviço respondeu {n}"
        });
        return JsonSerializer.Deserialize<JsonElement>(await r.Content.ReadAsStringAsync());
    }
}

// Desenho no estilo do lumabar: ícone de app, número grande, rótulo cinza, % verde e mini linha.
static class DevUI
{
    public static readonly Color Git = Color.FromArgb(57, 211, 83), Leet = Color.FromArgb(255, 161, 22);

    static string Pct(double v) => Math.Abs(v).ToString("0") + "%";
    public static float LVar(Ctx c, double v, float tam) => tam * 0.85f + 1 + c.Medir(Pct(v), tam, P.Semi).Width;
    public static void Var(Ctx c, double v, float x, float y, float h, float tam)            // ▲ 12% verde / ▼ 5% vermelho
    {
        var cor = v >= 0 ? Ctx.Verde : Ctx.Vermelho;
        c.Icone(v >= 0 ? "" : "", new RectangleF(x, y, tam * 0.85f, h), tam * 0.6f, cor);
        c.Texto(Pct(v), new RectangleF(x + tam * 0.85f + 1, y, 60, h), tam, cor, P.Semi, Al.Ini);
    }

    // Tile: ícone 34 à esquerda, número, rótulo e linha à direita. Devolve onde acabam o número e o rótulo.
    public static (float, float) App(Ctx c, RectangleF r, Color cor, string glifo, Color? tinta, string num, string rot, float[] linha, Color corLinha)
    {
        c.IconeApp(new RectangleF(r.X + 5, r.Y + 5, 34, 34), cor, glifo, tinta: tinta);
        bool gl = linha.Length > 1; float x = r.X + 46, w = r.Right - x - (gl ? 52 : 6);
        c.Texto(num, new RectangleF(x, r.Y + 2, w, 24), 18, null, P.Negrito, Al.Ini);
        c.Texto(rot, new RectangleF(x, r.Y + 25, w, 14), 10.5f, c.T.Texto2, h: Al.Ini);
        if (gl) c.Grafico(new RectangleF(r.Right - 46, r.Y + 12, 40, 20), linha, corLinha, false);
        return (x + c.Medir(num, 18, P.Negrito).Width + 5, x + c.Medir(rot, 10.5f).Width + 5);
    }

    // Cabeçalho do card: ícone, nome, rótulo e o número grande à direita.
    public static void Cabeca(Ctx c, RectangleF r, Color cor, string glifo, Color? tinta, string nome, string rot, string num, double? var)
    {
        c.IconeApp(new RectangleF(r.X, r.Y, 42, 42), cor, glifo, tinta: tinta);
        float w = r.Width - 64 - c.Medir(num, 24, P.Negrito).Width;
        c.Texto(nome, new RectangleF(r.X + 52, r.Y + 3, w, 20), 14, null, P.Semi, Al.Ini);
        c.Texto(rot, new RectangleF(r.X + 52, r.Y + 23, w, 17), 11.5f, c.T.Texto2, h: Al.Ini);
        c.Texto(num, new RectangleF(r.Right - 110, r.Y - 2, 110, 30), 24, null, P.Negrito, Al.Fim);
        if (var is double v) Var(c, v, r.Right - LVar(c, v, 11.5f), r.Y + 27, 16, 11.5f);
    }

    // Pedaços na mesma linha: números em branco, palavras em cinza. Devolve o x final.
    public static float Pecas(Ctx c, float x, float y, params (string s, bool forte)[] ps)
    {
        foreach (var (s, f) in ps)
        {
            var p = f ? P.Semi : P.Normal;
            c.Texto(s, new RectangleF(x, y, 120, 14), 10.5f, f ? c.T.Texto : c.T.Texto2, p, Al.Ini);
            x += c.Medir(s, 10.5f, p).Width + (f ? 3 : 7);
        }
        return x;
    }
    public static void Chama(Ctx c, RectangleF r, string n)                                  // 🔥 sequência, no canto direito
    {
        float w = c.Medir(n, 10.5f, P.Semi).Width;
        c.Texto(n, new RectangleF(r.Right - 7 - w, r.Y + 3, w + 2, 14), 10.5f, null, P.Semi, Al.Ini);
        c.Icone("", new RectangleF(r.Right - 21 - w, r.Y + 3, 12, 14), 10, Ctx.Laranja);
    }

    // Grade de dias (níveis 0–4), coluna a coluna, com hoje no canto de baixo à direita.
    public static void Grade(Ctx c, RectangleF r, int[] niv, int linhas, float s, Color cor, bool bola = false)
    {
        float g = s * 0.28f; int cols = (int)((r.Width + g) / (s + g)), n = cols * linhas;
        for (int i = 0; i < n; i++)
        {
            int j = niv.Length - n + i, v = j >= 0 ? niv[j] : 0;
            var q = new RectangleF(r.X + i / linhas * (s + g), r.Y + i % linhas * (s + g), s, s);
            var k = v <= 0 ? Color.FromArgb(36, c.T.Texto) : Color.FromArgb(Math.Min(255, 75 + 45 * v), cor);
            if (bola) c.Circulo(q, k); else c.Ret(q, k, s * 0.22f);
        }
    }

    public static int Sequencia(IList<int> q)                                                 // dias seguidos até hoje (hoje ainda vazio não quebra)
    {
        int i = q.Count - 1, n = 0; if (i >= 0 && q[i] == 0) i--;
        for (; i >= 0 && q[i] > 0; i--) n++;
        return n;
    }
    public static float[] PorDia(int dias, IEnumerable<(DateTime d, double v)> xs)            // índice dias-1 = hoje
    {
        var a = new float[dias];
        foreach (var (d, v) in xs) { int i = dias - 1 - (DateTime.Today - d.Date).Days; if (i >= 0 && i < dias) a[i] += (float)v; }
        return a;
    }
    public static DateTime Dia(string s) => DateTime.ParseExact(s[..10], "yyyy-MM-dd", CultureInfo.InvariantCulture);
    public static DateTime Quando(string s) => DateTimeOffset.Parse(s, CultureInfo.InvariantCulture).LocalDateTime;
    public static string D(DateTime d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    public static float[] Ex(int n, float a, float b, int seed)                               // linha de exemplo
    {
        var r = new Random(seed); return Enumerable.Range(0, n).Select(i => a + (b - a) * i / (n - 1) + (float)(r.NextDouble() - 0.5) * (b - a) * 0.5f).ToArray();
    }
}

// Base: lê a conta a cada N minutos numa Task; até conectar mostra o exemplo.
abstract class DevW : ContaWidget
{
    protected abstract Color Cor { get; }
    protected abstract string Glifo { get; }
    protected virtual Color? Tinta => null;
    protected virtual Color CorLinha => Ctx.Verde;
    protected abstract string Rotulo { get; }
    protected virtual string RotuloPainel => Rotulo;
    protected virtual (string, string)[] Detalhes => [];
    protected virtual bool ComLinha => true;
    protected virtual bool LinhaNoTile => true;
    protected virtual int Minutos => 10;
    protected virtual bool Pronto => Conectado;
    protected abstract void Exemplo();
    protected abstract Task Buscar();                                     // roda fora da UI; usa K (chaves lidas na UI)
    protected virtual void Chaves(Dictionary<string, string> k) { }

    protected double N; protected double? Var; protected float[] Linha = [];
    protected Dictionary<string, string> K = [];
    protected bool ok; protected string erro; DateTime proxima, quando; bool ocupado, antes;
    protected bool Mostra => ok || !Pronto;                               // dados reais ou exemplo (sem "—")
    protected string Num(double v) => Mostra ? Ctx.Compacto(v) : "—";
    protected DevW() => Exemplo();

    public override void Tick()
    {
        bool p = Pronto; if (p && !antes) proxima = default; antes = p;
        if (!p || ocupado || DateTime.Now < proxima) return;
        ocupado = true; proxima = DateTime.Now.AddMinutes(Minutos);
        K = Campos.ToDictionary(f => f.k, f => Campo(f.k)); Chaves(K);
        Task.Run(async () =>
        {
            try { await Buscar(); ok = true; erro = null; quando = DateTime.Now; }
            catch (Exception e)
            {
                erro = e is HttpRequestException { InnerException: null } ? e.Message
                    : e is HttpRequestException or TaskCanceledException ? "Sem conexão com o serviço" : "Resposta inesperada do serviço";
            }
            ocupado = false;
        });
    }
    public override void Desconectou() { ok = false; erro = null; Var = null; Linha = []; Exemplo(); }

    protected virtual void Junto(Ctx c, RectangleF r) { if (Var is double v) DevUI.Var(c, v, r.X, r.Y, r.Height, 10.5f); }   // ao lado do número
    public override void Desenhar(Ctx c, RectangleF r)
    {
        var l = Mostra && LinhaNoTile ? Linha : [];
        var (xn, xr) = DevUI.App(c, r, Cor, Glifo, Tinta, Num(N), Rotulo, l, CorLinha);
        if (Mostra) Junto(c, l.Length > 1 ? new RectangleF(xn, r.Y + 2, 70, 24) : new RectangleF(xr, r.Y + 25, 70, 14));
        Alerta(c, r);
    }
    protected void Alerta(Ctx c, RectangleF r) { if (erro != null) c.Circulo(new RectangleF(r.Right - 9, r.Y + 4, 5, 5), Ctx.Vermelho); }

    public override SizeF PainelDados => new(300, 50 + Detalhes.Length * 22 + (ComLinha ? 84 : 0));
    protected virtual void Area(Ctx c, RectangleF r) => c.Grafico(r, Linha, CorLinha);
    public override void DesenharDados(Ctx c, RectangleF r)
    {
        DevUI.Cabeca(c, r, Cor, Glifo, Tinta, Nome, RotuloPainel, Num(N), Mostra ? Var : null);
        float y = r.Y + 52;
        foreach (var (k, v) in Detalhes)
        {
            c.Texto(k, new RectangleF(r.X, y, r.Width - 100, 20), 12.5f, c.T.Texto2, h: Al.Ini);
            c.Texto(v, new RectangleF(r.Right - 96, y, 96, 20), 12.5f, null, P.Semi, Al.Fim); y += 22;
        }
        if (ComLinha && Mostra) Area(c, new RectangleF(r.X, y + 6, r.Width, r.Bottom - y - 6));
        c.Texto(erro ?? (ok ? $"Atualizado às {quando:HH:mm}" : "Carregando…"), new RectangleF(r.X, r.Bottom + 6, r.Width - 104, 20), 11, erro != null ? Ctx.Vermelho : c.T.Texto2, h: Al.Ini);
    }
}

// ===================== Analytics =====================

class DevSearchConsole : GoogleW
{
    public override string Id => "search_console";
    public override string Nome => "Search Console";
    public override string Categoria => Cat.Analytics;
    public override string Descricao => "Cliques do Google nos últimos 28 dias e a variação.";
    public override float Largura => 128;
    protected override string Escopo => "https://www.googleapis.com/auth/webmasters.readonly";
    protected override string Api => "Google Search Console API";
    public override (string k, string rotulo, bool segredo)[] Campos => [.. base.Campos, ("site", "Propriedade (ex.: sc-domain:seusite.com)", false)];
    protected override Color Cor => Color.White;
    protected override Color? Tinta => Color.FromArgb(66, 133, 244);
    protected override string Glifo => "";
    protected override string Rotulo => "cliques";
    protected override string RotuloPainel => "cliques · 28 dias";
    protected override bool LinhaNoTile => false;
    protected override (string, string)[] Detalhes => [("28 dias anteriores", Num(ant))];
    double ant;
    protected override void Exemplo() { N = 834; ant = 701; Var = 19; Linha = DevUI.Ex(28, 20, 40, 3); }
    protected override async Task Buscar()
    {
        // Um pedido só: cliques por dia nos últimos 56 dias (os cliques somam certinho).
        var h = DateTime.Today;
        var j = await DevHttp.Json($"https://www.googleapis.com/webmasters/v3/sites/{Uri.EscapeDataString(K["site"])}/searchAnalytics/query", "Bearer " + await Acesso(),
            new { startDate = DevUI.D(h.AddDays(-55)), endDate = DevUI.D(h), dimensions = new[] { "date" }, dataState = "all", rowLimit = 100 });
        var d = DevUI.PorDia(56, j.TryGetProperty("rows", out var rs) ? rs.EnumerateArray().Select(x => (DevUI.Dia(x.GetProperty("keys")[0].GetString()), x.GetProperty("clicks").GetDouble())) : []);
        N = d[28..].Sum(); ant = d[..28].Sum(); Var = ant > 0 ? (N - ant) / ant * 100 : null; Linha = d[28..];
    }
}

class DevDataFast : DevW
{
    public override string Id => "datafast";
    public override string Nome => "Gráfico do DataFast";
    public override string Categoria => Cat.Analytics;
    public override string Descricao => "Visitantes por dia em 14 dias, total da semana e variação.";
    public override float Largura => 150;
    public override string Servico => "datafast";
    public override (string k, string rotulo, bool segredo)[] Campos => [("chave", "Chave da API do site (df_…)", true)];
    public override string ComoConectar => "https://datafa.st/docs/api-introduction";
    public override string Explicacao => "Cole a chave da API do site (df_…), criada nas configurações do site.";
    protected override Color Cor => Color.FromArgb(249, 115, 22);
    protected override string Glifo => "";
    protected override Color CorLinha => Cor;
    protected override string Rotulo => "visitantes · 7 dias";
    protected override (string, string)[] Detalhes => [("Semana anterior", Num(ant))];
    double ant;
    protected override void Exemplo() { N = 4049; ant = 3067; Var = 32; Linha = DevUI.Ex(14, 400, 700, 5); }
    Task<JsonElement> G(string q) => DevHttp.Json("https://datafa.st/api/v1/analytics/" + q, "Bearer " + K["chave"]);
    async Task<double> Total(DateTime a, DateTime b)
    {
        var d = (await G($"overview?startAt={DevUI.D(a)}&endAt={DevUI.D(b)}&fields=visitors")).GetProperty("data");
        return d.GetArrayLength() > 0 ? d[0].GetProperty("visitors").GetDouble() : 0;
    }
    protected override async Task Buscar()
    {
        var h = DateTime.Today;
        var j = await G($"timeseries?fields=visitors&interval=day&startAt={DevUI.D(h.AddDays(-13))}&endAt={DevUI.D(h)}");
        Linha = DevUI.PorDia(14, j.GetProperty("data").EnumerateArray().Select(x => (DevUI.Dia(x.GetProperty("timestamp").GetString()), x.GetProperty("visitors").GetDouble())));
        N = await Total(h.AddDays(-6), h); ant = await Total(h.AddDays(-13), h.AddDays(-7)); Var = ant > 0 ? (N - ant) / ant * 100 : null;
    }
    public override void Desenhar(Ctx c, RectangleF r)                    // cabeçalho "Visitantes", número à direita e área laranja embaixo
    {
        c.IconeApp(new RectangleF(r.X + 7, r.Y + 5, 14, 14), Cor, Glifo);
        c.Texto("Visitantes", new RectangleF(r.X + 25, r.Y + 3, 70, 18), 11.5f, null, P.Semi, Al.Ini);
        c.Texto(Num(N), new RectangleF(r.Right - 76, r.Y + 2, 70, 20), 15, null, P.Negrito, Al.Fim);
        float w = Mostra && Var is double v ? DevUI.LVar(c, v, 10) : 0;
        if (w > 0) DevUI.Var(c, Var.Value, r.Right - 6 - w, r.Y + 24, 14, 10);
        if (Mostra) c.Grafico(new RectangleF(r.X + 7, r.Y + 23, r.Width - 20 - w, 16), Linha, Cor);
        Alerta(c, r);
    }
}

class DevPlausible : DevW
{
    public override string Id => "plausible";
    public override string Nome => "Plausible";
    public override string Categoria => Cat.Analytics;
    public override string Descricao => "Visitantes da semana no Plausible, com a tendência.";
    public override float Largura => 198;
    public override string Servico => "plausible";
    public override (string k, string rotulo, bool segredo)[] Campos => [("chave", "Chave da Stats API", true), ("site", "Domínio do site (ex.: seusite.com)", false)];
    public override string ComoConectar => "https://plausible.io/docs/stats-api";
    public override string Explicacao => "Crie uma chave da Stats API e informe o domínio do site.";
    protected override Color Cor => Color.FromArgb(94, 80, 236);
    protected override string Glifo => "";
    protected override string Rotulo => "visitantes · 7 dias";
    protected override (string, string)[] Detalhes => [("Semana anterior", Num(ant))];
    double ant;
    protected override void Exemplo() { N = 8214; ant = 7081; Var = 16; Linha = DevUI.Ex(14, 900, 1350, 7); }
    Task<JsonElement> Q(object o) => DevHttp.Json("https://plausible.io/api/v2/query", "Bearer " + K["chave"], o);
    async Task<double> Total(DateTime a, DateTime b)
    {
        var r = (await Q(new { site_id = K["site"], metrics = new[] { "visitors" }, date_range = new[] { DevUI.D(a), DevUI.D(b) } })).GetProperty("results");
        return r.GetArrayLength() > 0 ? r[0].GetProperty("metrics")[0].GetDouble() : 0;
    }
    protected override async Task Buscar()
    {
        var h = DateTime.Today;
        N = await Total(h.AddDays(-6), h); ant = await Total(h.AddDays(-13), h.AddDays(-7)); Var = ant > 0 ? (N - ant) / ant * 100 : null;
        var j = await Q(new { site_id = K["site"], metrics = new[] { "visitors" }, date_range = new[] { DevUI.D(h.AddDays(-13)), DevUI.D(h) }, dimensions = new[] { "time:day" } });
        Linha = DevUI.PorDia(14, j.GetProperty("results").EnumerateArray().Select(x => (DevUI.Dia(x.GetProperty("dimensions")[0].GetString()), x.GetProperty("metrics")[0].GetDouble())));
    }
}

class DevDub : DevW
{
    public override string Id => "dub";
    public override string Nome => "Dub";
    public override string Categoria => Cat.Analytics;
    public override string Descricao => "Cliques nos seus links curtos na semana.";
    public override float Largura => 176;
    public override string Servico => "dub";
    public override (string k, string rotulo, bool segredo)[] Campos => [("chave", "Chave da API (dub_…)", true)];
    public override string ComoConectar => "https://dub.co/docs/api-reference/authentication";
    public override string Explicacao => "Crie uma chave da API com permissão \"Read only\" e cole aqui.";
    protected override Color Cor => Color.FromArgb(12, 12, 12);
    protected override string Glifo => "";
    protected override string Rotulo => "cliques · 7 dias";
    protected override void Exemplo() { N = 3906; Linha = DevUI.Ex(14, 200, 330, 11); }
    Task<JsonElement> G(string q) => DevHttp.Json("https://api.dub.co/analytics?event=clicks&interval=7d&" + q, "Bearer " + K["chave"]);
    protected override async Task Buscar()
    {
        var j = await G("groupBy=count");
        N = (j.ValueKind == JsonValueKind.Array ? j[0] : j).GetProperty("clicks").GetDouble();
        Linha = (await G("groupBy=timeseries")).EnumerateArray().Select(x => (float)x.GetProperty("clicks").GetDouble()).ToArray();
    }
}

// ===================== Desenvolvedor =====================

class DevResend : DevW
{
    public override string Id => "resend";
    public override string Nome => "Resend";
    public override string Categoria => Cat.Dev;
    public override string Descricao => "E-mails enviados na semana e quantos foram entregues.";
    public override float Largura => 176;
    public override string Servico => "resend";
    public override (string k, string rotulo, bool segredo)[] Campos => [("chave", "Chave da API (re_…)", true)];
    public override string ComoConectar => "https://resend.com/api-keys";
    public override string Explicacao => "Cole uma chave \"Full access\" (a Resend não tem chave só de leitura).";
    protected override Color Cor => Color.FromArgb(12, 12, 12);
    protected override string Glifo => "";
    protected override string Rotulo => "e-mails · 7 dias";
    protected override (string, string)[] Detalhes => [("Entregues", Num(entregues))];
    protected override int Minutos => 15;
    double entregues;
    protected override void Exemplo() { N = 1248; entregues = 1221; Linha = DevUI.Ex(7, 140, 210, 13); }
    protected override async Task Buscar()
    {
        // Lista do mais novo ao mais antigo, 100 por página, até passar de 7 dias.
        var desde = DateTime.Now.AddDays(-7); var l = new List<(DateTime d, bool ok)>(); string depois = null;
        for (int p = 0; p < 30; p++)
        {
            var j = await DevHttp.Json("https://api.resend.com/emails?limit=100" + (depois == null ? "" : "&after=" + depois), "Bearer " + K["chave"]);
            bool fim = false;
            foreach (var e in j.GetProperty("data").EnumerateArray())
            {
                var d = DevUI.Quando(e.GetProperty("created_at").GetString());
                if (d < desde) { fim = true; break; }
                l.Add((d, e.TryGetProperty("last_event", out var ev) && ev.ValueKind == JsonValueKind.String && ev.GetString() is "delivered" or "opened" or "clicked"));
                depois = e.GetProperty("id").GetString();
            }
            if (fim || !j.GetProperty("has_more").GetBoolean()) break;
            await Task.Delay(250);
        }
        N = l.Count; entregues = l.Count(x => x.ok); Linha = DevUI.PorDia(7, l.Select(x => (x.d, 1.0)));
    }
    protected override void Junto(Ctx c, RectangleF r)                    // ✓ 98% entregues
    {
        if (N <= 0) return;
        c.Icone("", r with { Width = 10 }, 9, Ctx.Verde);
        c.Texto((entregues / N * 100).ToString("0") + "%", new RectangleF(r.X + 11, r.Y, 50, r.Height), 10.5f, Ctx.Verde, P.Semi, Al.Ini);
    }
}

class DevLinear : DevW
{
    public override string Id => "linear";
    public override string Nome => "Linear";
    public override string Categoria => Cat.Dev;
    public override string Descricao => "Issues atribuídas a você e quantas estão em andamento.";
    public override float Largura => 226;
    public override string Servico => "linear";
    public override (string k, string rotulo, bool segredo)[] Campos => [("chave", "Chave pessoal da API (lin_api_…)", true)];
    public override string ComoConectar => "https://linear.app/developers/graphql";
    public override string Explicacao => "Crie uma chave pessoal em Settings › Security & access.";
    protected override Color Cor => Color.FromArgb(94, 106, 210);
    protected override string Glifo => "";
    protected override Color CorLinha => Color.FromArgb(150, 150, 158);
    protected override string Rotulo => Mostra ? $"abertas · {andamento:0} em andamento" : "abertas";
    protected override string RotuloPainel => "issues atribuídas a você";
    protected override (string, string)[] Detalhes => [("Em andamento", Num(andamento))];
    protected override int Minutos => 5;
    double andamento;
    protected override void Exemplo() { N = 6; andamento = 2; Linha = DevUI.Ex(14, 1, 3, 17); }
    protected override async Task Buscar()
    {
        // Abertas = estado que não é "completed" nem "canceled"; a linha mostra quantas mexeram por dia.
        var j = await DevHttp.Json("https://api.linear.app/graphql", K["chave"], new { query = "{ viewer { assignedIssues(first: 250, filter: { state: { type: { nin: [\"completed\", \"canceled\"] } } }) { nodes { updatedAt state { type } } } } }" });
        var ns = j.GetProperty("data").GetProperty("viewer").GetProperty("assignedIssues").GetProperty("nodes").EnumerateArray().ToList();
        N = ns.Count; andamento = ns.Count(x => x.GetProperty("state").GetProperty("type").GetString() == "started");
        Linha = DevUI.PorDia(14, ns.Select(x => (DevUI.Quando(x.GetProperty("updatedAt").GetString()), 1.0)));
    }
}

class DevSupabase : DevW
{
    public override string Id => "supabase";
    public override string Nome => "Supabase";
    public override string Categoria => Cat.Dev;
    public override string Descricao => "Requisições de API do projeto em 24 h e a saúde dos serviços.";
    public override float Largura => 210;
    public override string Servico => "supabase";
    public override (string k, string rotulo, bool segredo)[] Campos => [("token", "Token de acesso (sbp_…)", true), ("ref", "ID do projeto (ref)", false)];
    public override string ComoConectar => "https://supabase.com/docs/reference/api/introduction";
    public override string Explicacao => "Crie um token de acesso (de preferência só leitura) e informe o ref do projeto.";
    protected override Color Cor => Color.FromArgb(28, 28, 28);
    protected override Color? Tinta => Color.FromArgb(62, 207, 142);
    protected override string Glifo => "";
    protected override string Rotulo => "API · 24 horas";
    protected override string RotuloPainel => "requisições de API · 24 h";
    protected override (string, string)[] Detalhes => [("Saúde dos serviços", !Mostra ? "—" : ruins == "" ? "tudo ok" : ruins)];
    protected override int Minutos => 5;
    string ruins = "";                                                    // serviços com problema ("" = todos saudáveis)
    protected override void Exemplo() { N = 41800; ruins = ""; Linha = DevUI.Ex(24, 1400, 2100, 19); }
    protected override async Task Buscar()
    {
        string b = $"https://api.supabase.com/v1/projects/{K["ref"]}/", a = "Bearer " + K["token"];
        var j = await DevHttp.Json(b + "analytics/endpoints/usage.api-counts?interval=1day", a);
        Linha = j.GetProperty("result").EnumerateArray().Select(x => (float)(x.GetProperty("total_rest_requests").GetDouble() + x.GetProperty("total_auth_requests").GetDouble()
            + x.GetProperty("total_storage_requests").GetDouble() + x.GetProperty("total_realtime_requests").GetDouble())).ToArray();
        N = Linha.Sum();
        var s = await DevHttp.Json(b + "health?services=auth,db,rest,realtime,storage", a);
        ruins = string.Join(", ", s.EnumerateArray().Where(x => x.GetProperty("status").GetString() != "ACTIVE_HEALTHY").Select(x => x.GetProperty("name").GetString()));
    }
    protected override void Junto(Ctx c, RectangleF r)                    // bolinha verde "ok" ou vermelha "falha"
    {
        var k = ruins == "" ? Ctx.Verde : Ctx.Vermelho;
        c.Circulo(new RectangleF(r.X + 1, r.Y + r.Height / 2 - 3, 6, 6), k);
        c.Texto(ruins == "" ? "ok" : "falha", new RectangleF(r.X + 10, r.Y, 50, r.Height), 10.5f, k, P.Semi, Al.Ini);
    }
}

// GitHub: um token clássico serve para os três widgets.
abstract class DevGitHubW : DevW
{
    public override string Categoria => Cat.Dev;
    public override string Servico => "github";
    public override (string k, string rotulo, bool segredo)[] Campos => [("token", "Token clássico (ghp_…)", true)];
    public override string ComoConectar => "https://docs.github.com/pt/authentication/keeping-your-account-and-data-secure/managing-your-personal-access-tokens";
    public override string Explicacao => "Crie um token clássico com os escopos notifications e read:user.";
    protected override Color Cor => Color.FromArgb(36, 41, 47);
    protected override string Glifo => "";
    protected Task<JsonElement> Rest(string p) => DevHttp.Json("https://api.github.com/" + p, "Bearer " + K["token"], null, ("Accept", "application/vnd.github+json"), ("X-GitHub-Api-Version", "2022-11-28"));
    protected async Task<JsonElement> Gql(string q) => (await DevHttp.Json("https://api.github.com/graphql", "Bearer " + K["token"], new { query = q })).GetProperty("data").GetProperty("viewer");
    protected async Task<List<JsonElement>> NaoLidas()                    // /notifications só traz as não lidas (até 5 páginas de 50)
    {
        var l = new List<JsonElement>();
        for (int p = 1; p <= 5; p++) { var j = await Rest("notifications?per_page=50&page=" + p); l.AddRange(j.EnumerateArray()); if (j.GetArrayLength() < 50) break; }
        return l;
    }
}

class DevGitHubAtividade : DevGitHubW
{
    public override string Id => "github_atividade";
    public override string Nome => "Atividade do GitHub";
    public override string Descricao => "Sua grade de contribuições e a sequência de dias.";
    public override float Largura => 150;
    protected override string Rotulo => "contribuições no último ano";
    protected override (string, string)[] Detalhes => [("Hoje", Num(Hoje)), ("Últimos 7 dias", Num(Semana)), ("Sequência", Mostra ? DevUI.Sequencia(qtd) + " dias" : "—")];
    int Hoje => qtd.Length > 0 ? qtd[^1] : 0;
    int Semana => qtd.TakeLast(7).Sum();
    protected override int Minutos => 30;
    static readonly string[] Niveis = ["NONE", "FIRST_QUARTILE", "SECOND_QUARTILE", "THIRD_QUARTILE", "FOURTH_QUARTILE"];
    int[] niv = [], qtd = [];
    protected override void Exemplo()
    {
        var r = new Random(23); niv = Enumerable.Range(0, 371).Select(i => i > 340 ? r.Next(1, 5) : r.Next(-1, 5)).Select(v => Math.Max(0, v)).ToArray();
        qtd = niv.Select(v => v * 2).ToArray(); qtd[^1] = 6; N = qtd.Sum();
    }
    protected override async Task Buscar()
    {
        var cal = (await Gql("{ viewer { contributionsCollection { contributionCalendar { totalContributions weeks { contributionDays { contributionCount contributionLevel } } } } } }"))
            .GetProperty("contributionsCollection").GetProperty("contributionCalendar");
        var dias = cal.GetProperty("weeks").EnumerateArray().SelectMany(w => w.GetProperty("contributionDays").EnumerateArray()).ToList();
        qtd = dias.Select(x => x.GetProperty("contributionCount").GetInt32()).ToArray();
        niv = dias.Select(x => Array.IndexOf(Niveis, x.GetProperty("contributionLevel").GetString())).ToArray();
        N = cal.GetProperty("totalContributions").GetDouble();
    }
    public override void Desenhar(Ctx c, RectangleF r)                    // "6 hoje  37 semana   🔥 23" e a grade embaixo
    {
        DevUI.Pecas(c, r.X + 7, r.Y + 3, (Num(Hoje), true), ("hoje", false), (Num(Semana), true), ("semana", false));
        DevUI.Chama(c, r, Mostra ? DevUI.Sequencia(qtd).ToString() : "—");
        DevUI.Grade(c, new RectangleF(r.X + 7, r.Y + 19, r.Width - 14, 21), Mostra ? niv : [], 3, 6.3f, DevUI.Git);
        Alerta(c, r);
    }
    protected override void Area(Ctx c, RectangleF r) => DevUI.Grade(c, r, niv, 7, 9.5f, DevUI.Git);
    public override SizeF PainelDados => new(300, 50 + 3 * 22 + 96);
}

class DevGitHubNotif : DevGitHubW
{
    public override string Id => "github";
    public override string Nome => "GitHub";
    public override string Descricao => "Notificações não lidas do GitHub.";
    public override float Largura => 140;
    protected override string Rotulo => Mostra ? "não lidas · " + login : "não lidas";
    protected override (string, string)[] Detalhes => Mostra ? ultimas : [];
    protected override bool ComLinha => false;
    protected override int Minutos => 2;
    string login; (string, string)[] ultimas = [];
    protected override void Exemplo() { N = 7; login = "seunome"; ultimas = [("Revisão pedida: cache de imagens", "app-web"), ("Novo comentário na issue #42", "api"), ("O CI falhou em main", "infra")]; }
    protected override async Task Buscar()
    {
        login = (await Rest("user")).GetProperty("login").GetString();
        var l = await NaoLidas(); N = l.Count;
        ultimas = l.Take(4).Select(x => (x.GetProperty("subject").GetProperty("title").GetString(), x.GetProperty("repository").GetProperty("name").GetString())).ToArray();
    }
    public override void Desenhar(Ctx c, RectangleF r)                    // número grande, rótulo e o ícone pequeno no canto
    {
        c.Texto(Num(N), new RectangleF(r.X + 9, r.Y + 2, r.Width - 40, 24), 18, null, P.Negrito, Al.Ini);
        c.Texto(Rotulo, new RectangleF(r.X + 9, r.Y + 25, r.Width - 16, 14), 10.5f, c.T.Texto2, h: Al.Ini);
        c.IconeApp(new RectangleF(r.Right - 23, r.Y + 6, 17, 17), Cor, Glifo);
        Alerta(c, r);
    }
}

class DevGitHubResumo : DevGitHubW
{
    public override string Id => "github_resumo";
    public override string Nome => "Resumo do GitHub";
    public override string Descricao => "Notificações, PRs abertos e estrelas num só lugar.";
    public override float Largura => 140;
    protected override string Rotulo => "notificações não lidas";
    protected override (string, string)[] Detalhes => [("PRs abertos seus", Num(prs)), ("Estrelas nos seus repositórios", Num(estrelas))];
    protected override bool ComLinha => false;
    protected override int Minutos => 5;
    double prs, estrelas;
    protected override void Exemplo() { N = 7; prs = 3; estrelas = 248; }
    protected override async Task Buscar()
    {
        N = (await NaoLidas()).Count;
        var v = await Gql("{ viewer { pullRequests(states: OPEN) { totalCount } repositories(ownerAffiliations: OWNER, first: 100, orderBy: {field: STARGAZERS, direction: DESC}) { nodes { stargazerCount } } } }");
        prs = v.GetProperty("pullRequests").GetProperty("totalCount").GetDouble();
        estrelas = v.GetProperty("repositories").GetProperty("nodes").EnumerateArray().Sum(x => x.GetProperty("stargazerCount").GetDouble());
    }
    public override void Desenhar(Ctx c, RectangleF r)                    // ícone e três linhas: não lidas, PRs e estrelas
    {
        c.IconeApp(new RectangleF(r.X + 5, r.Y + 5, 34, 34), Cor, Glifo);
        (string, double)[] ls = [("Não lidas", N), ("PRs", prs), ("Estrelas", estrelas)];
        for (int i = 0; i < 3; i++)
        {
            var q = new RectangleF(r.X + 46, r.Y + 4 + i * 12.3f, r.Width - 53, 12);
            c.Texto(ls[i].Item1, q, 9.5f, c.T.Texto2, h: Al.Ini);
            c.Texto(Num(ls[i].Item2), q, 9.5f, null, P.Semi, Al.Fim);
        }
        Alerta(c, r);
    }
}

class DevLeetCode : DevW
{
    public override string Id => "leetcode";
    public override string Nome => "LeetCode";
    public override string Categoria => Cat.Dev;
    public override string Descricao => "Problemas resolvidos e a sequência de dias no LeetCode.";
    public override float Largura => 140;
    public override string Servico => "leetcode";
    public override (string k, string rotulo, bool segredo)[] Campos => [("usuario", "Seu nome de usuário", false)];
    public override string ComoConectar => "https://leetcode.com/";
    public override string Explicacao => "Digite o nome de usuário do seu perfil público. Não precisa de chave.";
    protected override Color Cor => Color.FromArgb(40, 40, 40);
    protected override Color? Tinta => DevUI.Leet;
    protected override string Glifo => "";
    protected override string Rotulo => "problemas resolvidos";
    protected override (string, string)[] Detalhes => [("Fácil · Médio · Difícil", Mostra ? $"{f} · {m} · {d}" : "—"), ("Sequência", Mostra ? DevUI.Sequencia(dias) + " dias" : "—")];
    protected override int Minutos => 30;
    int[] dias = []; int f, m, d;
    static int Nivel(int n) => n <= 0 ? 0 : n <= 1 ? 1 : n <= 3 ? 2 : n <= 6 ? 3 : 4;
    protected override void Exemplo()
    {
        var r = new Random(14); dias = Enumerable.Range(0, 182).Select(i => i > 167 ? r.Next(1, 6) : Math.Max(0, r.Next(-3, 6))).ToArray();
        N = 412; f = 168; m = 197; d = 47;
    }
    protected override async Task Buscar()
    {
        // GraphQL público que o próprio site usa (o LeetCode não tem API oficial documentada).
        var j = await DevHttp.Json("https://leetcode.com/graphql", null, new
        {
            query = "query($u: String!) { matchedUser(username: $u) { submitStatsGlobal { acSubmissionNum { difficulty count } } userCalendar { submissionCalendar } } }",
            variables = new { u = K["usuario"] }
        }, ("Referer", "https://leetcode.com"));
        var u = j.GetProperty("data").GetProperty("matchedUser");
        if (u.ValueKind != JsonValueKind.Object) throw new HttpRequestException("Usuário não encontrado no LeetCode");
        var ac = u.GetProperty("submitStatsGlobal").GetProperty("acSubmissionNum").EnumerateArray().ToDictionary(x => x.GetProperty("difficulty").GetString(), x => x.GetProperty("count").GetInt32());
        N = ac["All"]; f = ac["Easy"]; m = ac["Medium"]; d = ac["Hard"];
        var cal = JsonSerializer.Deserialize<Dictionary<string, int>>(u.GetProperty("userCalendar").GetProperty("submissionCalendar").GetString());
        dias = DevUI.PorDia(182, cal.Select(kv => (DateTimeOffset.FromUnixTimeSeconds(long.Parse(kv.Key)).UtcDateTime, (double)kv.Value))).Select(v => (int)v).ToArray();
    }
    public override void Desenhar(Ctx c, RectangleF r)                    // "412 resolvidos   🔥 14" e bolinhas laranja
    {
        DevUI.Pecas(c, r.X + 7, r.Y + 3, (Num(N), true), ("resolvidos", false));
        DevUI.Chama(c, r, Mostra ? DevUI.Sequencia(dias).ToString() : "—");
        DevUI.Grade(c, new RectangleF(r.X + 7, r.Y + 19, r.Width - 14, 21), Mostra ? dias.Select(Nivel).ToArray() : [], 3, 6.3f, DevUI.Leet, true);
        Alerta(c, r);
    }
    protected override void Area(Ctx c, RectangleF r) => DevUI.Grade(c, r, dias.Select(Nivel).ToArray(), 7, 9.5f, DevUI.Leet, true);
    public override SizeF PainelDados => new(300, 50 + 2 * 22 + 96);
}
