using System.Drawing.Drawing2D;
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

    static string Preco(MercadoCot q, bool moeda = true) => q?.Ok == true ? (moeda ? q.Moeda : "") + q.Preco.ToString(q.Preco >= 10000 ? "N0" : q.Preco >= 1 ? "N2" : "N4", Pt) : "—";
    static Color Cor(MercadoCot q) => q.Var >= 0 ? Ctx.Verde : Ctx.Vermelho;
    static string Pct(MercadoCot q, string f = "0.00") => q?.Ok == true ? (q.Var >= 0 ? "+" : "") + q.Var.ToString(f, Pt) + "%" : "";
    static void Variacao(Ctx c, MercadoCot q, RectangleF r, float tam, string f = "0.00")
    {
        if (q?.Ok == true) c.Texto(Pct(q, f), r, tam, Cor(q), P.Semi, Al.Fim);
    }

    public override void Desenhar(Ctx c, RectangleF r)
    {
        if (Max > 1)                                                   // lista: ticker / preço / % colorido
        {
            float h = (r.Height - 6) / Max;
            for (int i = 0; i < nomes.Length; i++)
            {
                var q = Cot(i); var l = new RectangleF(r.X + 10, r.Y + 3 + i * h, r.Width - 20, h);
                c.Texto(Rotulo(nomes[i]), l with { Width = 50 }, 10.5f, null, P.Negrito, Al.Ini);
                c.Texto(Preco(q, false), new RectangleF(l.X + 54, l.Y, 66, h), 10.5f, null, P.Normal, Al.Ini);
                if (q?.Ok == true) c.Texto(Pct(q), l, 10.5f, Cor(q), P.Normal, Al.Fim);
            }
            return;
        }
        var a = Cot(0); bool cripto = this is MercadoCripto; float x = r.X + 9;
        if (cripto)                                                    // moeda: círculo com a cor típica e a inicial
        {
            var m = new RectangleF(x, r.Y + 5.5f, 13, 13); var n = nomes.FirstOrDefault() ?? "";
            c.Circulo(m, n.StartsWith("ETH") ? Color.FromArgb(98, 126, 234) : n.StartsWith("SOL") ? Color.FromArgb(153, 69, 255) : Color.FromArgb(247, 147, 26));
            c.Texto(n.Length > 0 ? n[..1] : "", m, 8.5f, Color.White, P.Negrito); x += 17;
        }
        c.Texto(Rotulo(nomes.FirstOrDefault()), new RectangleF(x, r.Y + 3, 64, 16), cripto ? 11.5f : 12, null, P.Negrito, Al.Ini);
        c.Texto(Preco(a, false), new RectangleF(r.Right - 76, r.Y + 3, 68, 16), 12.5f, null, P.Negrito, Al.Fim);
        if (a?.Ok != true) return;
        var g = new RectangleF(r.X + 8, r.Y + 25.5f, r.Width - 16, 13.5f);                  // linha embaixo do %, como no lumabar
        c.Texto(cripto ? (a.Var >= 0 ? "▲ " : "▼ ") + Math.Abs(a.Var).ToString("0.00", Pt) + "%" : Pct(a), new RectangleF(r.Right - 76, r.Y + 16, 68, 11), 9.5f, Cor(a), P.Semi, Al.Fim);
        if (cripto) Curva(c, g, a.Linha, Cor(a)); else c.Grafico(g, a.Linha, Cor(a));
    }
    // Linha suave com área e um ponto no fim (cripto).
    static void Curva(Ctx c, RectangleF r, float[] v, Color cor)
    {
        if (v.Length < 2) return;
        float lo = v.Min(), hi = Math.Max(v.Max(), lo + 1e-6f);
        var p = v.Select((y, i) => new PointF(r.X + r.Width * i / (v.Length - 1), r.Bottom - r.Height * (y - lo) / (hi - lo))).ToArray();
        using (var a = new GraphicsPath()) using (var b = new LinearGradientBrush(RectangleF.Inflate(r, 0, 1), Color.FromArgb(70, cor), Color.FromArgb(0, cor), 90f))
        { a.AddCurve(p, 0.5f); a.AddLine(r.Right, r.Bottom, r.X, r.Bottom); a.CloseFigure(); c.G.FillPath(b, a); }
        using (var pen = new Pen(cor, 1.8f) { LineJoin = LineJoin.Round }) c.G.DrawCurve(pen, p, 0.5f);
        c.Circulo(new RectangleF(p[^1].X - 2.5f, p[^1].Y - 2.5f, 5, 5), cor);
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
            c.Texto(Preco(q), new RectangleF(t.X, t.Y + 15, 140, 24), 19, null, P.Negrito, Al.Ini);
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
    public override float Largura => 140;
    protected override string Padrao => "AAPL";
    protected override Task<MercadoCot> Buscar(string s) => Yahoo(s);
}

class MercadoAcoes : MercadoW
{
    public override string Id => "acoes";
    public override string Nome => "Lista de ações";
    public override string Descricao => "Três tickers de uma vez, com preço e variação.";
    public override float Largura => 196;
    protected override string Padrao => "AAPL, MSFT, NVDA";
    protected override int Max => 3;
    protected override Task<MercadoCot> Buscar(string s) => Yahoo(s);
}

class MercadoCripto : MercadoW
{
    public override string Id => "cripto";
    public override string Nome => "Cripto";
    public override string Descricao => "Preço de uma moeda, variação em 24 h e a linha do dia (Binance).";
    public override float Largura => 160;
    protected override string Padrao => "BTCUSDT";
    protected override string Rotulo(string n) => n != null && n.EndsWith("USDT") ? n[..^4] + "/USDT" : n;
    protected override Task<MercadoCot> Buscar(string s) => Binance(s);
}
