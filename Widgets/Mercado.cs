using System.Globalization;
using System.Text.Json;

// Cotação: preço, variação em % e a linha do dia (Ok = false quando a API falhou).
class MercadoCot { public string Nome, Moeda = ""; public double Preco, Var; public float[] Linha = []; public bool Ok; }

// Base: lista de ativos no card e atualização a cada 60 s numa Task.
abstract class MercadoW : Widget
{
    public override string Categoria => Cat.Mercado;
    protected abstract string Padrao { get; }
    protected virtual int Max => 1;
    protected virtual string Rotulo(string n) => n;
    protected abstract Task<MercadoCot> Buscar(string s);
    public override SizeF Painel => new(300, Max == 1 ? 206 : 238);
    static readonly CultureInfo Pt = new("pt-BR");
    string Lista => Ler("ativos", Padrao);
    string[] nomes = []; MercadoCot[] cots = []; string carregada; DateTime proxima; bool ocupado;
    MercadoCot Cot(int i) => i < cots.Length ? cots[i] : null;

    public override void Tick()
    {
        var l = Lista;
        if (l != carregada) { carregada = l; cots = []; proxima = default; nomes = l.Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries).Select(s => s.ToUpperInvariant()).Take(Max).ToArray(); }
        if (ocupado || DateTime.Now < proxima) return;
        ocupado = true; proxima = DateTime.Now.AddSeconds(60); var ns = nomes;
        Task.Run(async () =>
        {
            var r = await Task.WhenAll(ns.Select(async n => { try { return await Buscar(n); } catch { return new MercadoCot { Nome = n }; } }));
            if (l == carregada) cots = r;
            ocupado = false;
        });
    }

    static string Preco(MercadoCot q) => q?.Ok == true ? q.Moeda + q.Preco.ToString(q.Preco >= 10000 ? "N0" : q.Preco >= 1 ? "N2" : "N4", Pt) : "—";
    static Color Cor(MercadoCot q) => q.Var >= 0 ? Ctx.Verde : Ctx.Vermelho;
    static void Variacao(Ctx c, MercadoCot q, RectangleF r, float tam, string f = "0.00")
    {
        if (q?.Ok == true) c.Texto((q.Var >= 0 ? "+" : "") + q.Var.ToString(f, Pt) + "%", r, tam, Cor(q), P.Semi, Al.Fim);
    }

    public override void Desenhar(Ctx c, RectangleF r)
    {
        if (Max == 1)
        {
            var q = Cot(0);
            c.Texto(Rotulo(nomes.FirstOrDefault()), new RectangleF(r.X + 5, r.Y + 4, 80, 15), 11.5f, c.T.Texto2, P.Semi, Al.Ini);
            c.Texto(Preco(q), new RectangleF(r.X + 5, r.Y + 20, 86, 20), 15, null, P.Semi, Al.Ini);
            Variacao(c, q, new RectangleF(r.Right - 62, r.Y + 4, 58, 14), 10.5f);
            if (q?.Ok == true) c.Grafico(new RectangleF(r.Right - 58, r.Y + 21, 54, 18), q.Linha, Cor(q));
            return;
        }
        float w = r.Width / Max;
        for (int i = 0; i < nomes.Length; i++)
        {
            var q = Cot(i); var b = new RectangleF(r.X + i * w + 6, r.Y + 4, w - 12, r.Height - 8);
            if (i > 0) c.Ret(new RectangleF(r.X + i * w, r.Y + 10, 1, r.Height - 20), c.T.Borda);
            c.Texto(Rotulo(nomes[i]), b with { Height = 15 }, 10.5f, c.T.Texto2, P.Semi, Al.Ini);
            Variacao(c, q, b with { Height = 15 }, 10f, "0.0");
            c.Texto(Preco(q), new RectangleF(b.X, b.Y + 16, b.Width, 20), 14, null, P.Semi, Al.Ini);
        }
    }

    public override void DesenharPainel(Ctx c, RectangleF r)
    {
        c.Texto(Nome, r with { Height = 20 }, 14, null, P.Semi, Al.Ini);
        var v = c.Entrada(new RectangleF(r.X, r.Y + 26, r.Width, 30), Id, $"Ex.: {Padrao} e Enter", out bool ok, Lista);
        if (ok && v.Trim() != "") { Por("ativos", v.Trim().ToUpperInvariant()); Tick(); }
        float y = r.Y + 66, h = (r.Bottom - y) / Max;
        for (int i = 0; i < nomes.Length; i++)
        {
            var q = Cot(i); var b = new RectangleF(r.X, y + i * h, r.Width, h - 6); c.Card(b);
            var t = RectangleF.Inflate(b, -10, -7);
            c.Texto(Rotulo(nomes[i]), t with { Height = 15 }, 12, c.T.Texto2, P.Semi, Al.Ini);
            c.Texto(Preco(q), new RectangleF(t.X, t.Y + 15, 140, 24), 19, null, P.Semi, Al.Ini);
            var g = h > 80 ? new RectangleF(t.X, t.Y + 46, t.Width, t.Height - 46) : new RectangleF(t.X + 140, t.Y + 17, t.Width - 140, t.Height - 17);
            Variacao(c, q, new RectangleF(g.X, t.Y, t.Right - g.X, 15), 12);
            if (q?.Ok == true) c.Grafico(g, q.Linha, Cor(q));
            else if (q != null) c.Texto("Sem dados (API indisponível ou ativo inválido)", g, 11, c.T.Texto2);
        }
    }

    protected static string Moeda(string m) => m switch { "USD" or "USDT" => "$", "BRL" => "R$", "EUR" => "€", "GBP" => "£", _ => "" };

    // Yahoo Finance (não oficial, sem chave): preço, fechamento anterior e a linha de 5 em 5 min.
    protected static async Task<MercadoCot> Yahoo(string t)
    {
        using var d = JsonDocument.Parse(await Net.Http.GetStringAsync($"https://query1.finance.yahoo.com/v8/finance/chart/{Uri.EscapeDataString(t)}?range=1d&interval=5m"));
        var r = d.RootElement.GetProperty("chart").GetProperty("result")[0]; var m = r.GetProperty("meta");
        double p = m.GetProperty("regularMarketPrice").GetDouble(), a = m.GetProperty("chartPreviousClose").GetDouble();
        var l = r.GetProperty("indicators").GetProperty("quote")[0].TryGetProperty("close", out var cl)
            ? cl.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.Number).Select(e => e.GetSingle()).ToArray() : [];
        return new() { Nome = t, Moeda = Moeda(m.GetProperty("currency").GetString()), Preco = p, Var = (p - a) / a * 100, Linha = l, Ok = true };
    }
    // Binance: ticker de 24 h e velas de 1 h.
    protected static async Task<MercadoCot> Binance(string par)
    {
        static double N(JsonElement e) => double.Parse(e.GetString(), CultureInfo.InvariantCulture);
        using var t = JsonDocument.Parse(await Net.Http.GetStringAsync($"https://api.binance.com/api/v3/ticker/24hr?symbol={Uri.EscapeDataString(par)}"));
        using var k = JsonDocument.Parse(await Net.Http.GetStringAsync($"https://api.binance.com/api/v3/klines?symbol={Uri.EscapeDataString(par)}&interval=1h&limit=24"));
        return new()
        {
            Nome = par, Moeda = par.EndsWith("USDT") ? "$" : "", Preco = N(t.RootElement.GetProperty("lastPrice")), Var = N(t.RootElement.GetProperty("priceChangePercent")),
            Linha = k.RootElement.EnumerateArray().Select(x => (float)N(x[4])).ToArray(), Ok = true,
        };
    }
}

class MercadoAcao : MercadoW
{
    public override string Id => "acao_grafico";
    public override string Nome => "Gráfico de ação";
    public override string Descricao => "Um ticker com a linha do dia.";
    public override float Largura => 152;
    protected override string Padrao => "AAPL";
    protected override Task<MercadoCot> Buscar(string s) => Yahoo(s);
}

class MercadoAcoes : MercadoW
{
    public override string Id => "acoes";
    public override string Nome => "Lista de ações";
    public override string Descricao => "Três tickers de uma vez, com preço e variação.";
    public override float Largura => 222;
    protected override string Padrao => "AAPL, MSFT, NVDA";
    protected override int Max => 3;
    protected override Task<MercadoCot> Buscar(string s) => Yahoo(s);
}

class MercadoCripto : MercadoW
{
    public override string Id => "cripto";
    public override string Nome => "Cripto";
    public override string Descricao => "Preço de uma moeda, variação em 24 h e a linha do dia (Binance).";
    public override float Largura => 152;
    protected override string Padrao => "BTCUSDT";
    protected override string Rotulo(string n) => n != null && n.EndsWith("USDT") ? n[..^4] : n;
    protected override Task<MercadoCot> Buscar(string s) => Binance(s);
}
