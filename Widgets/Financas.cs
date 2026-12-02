using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;

// ===================== Finanças: receita das lojas (Polar, Stripe, Dodo, Shopify, Lemon Squeezy, Paddle, Gumroad) =====================

// Receita líquida por dia de um serviço (Dias[29] = hoje), na moeda da conta.
class FinDados { public double[] Dias; public string Moeda = "USD", Erro; public DateTime Quando; }
class FinErro(string m) : Exception(m);

static class FinUtil
{
    public static readonly CultureInfo BR = new("pt-BR");
    public static readonly ConcurrentDictionary<string, FinDados> Dados = new();      // por Servico: um fetch alimenta o widget e o gráfico
    public static readonly ConcurrentDictionary<string, DateTime> Prox = new();       // próxima atualização de cada serviço
    static readonly ConcurrentDictionary<string, (double t, DateTime quando)> taxas = new();
    public static DateTime Ini => DateTime.Today.AddDays(-29);                         // primeiro dos 30 dias

    static string Simbolo(string m) => m switch { "USD" => "$", "BRL" => "R$", "EUR" => "€", "GBP" => "£", _ => m + " " };
    public static string Valor(double v, string m) => double.IsNaN(v) ? "—" : (v < 0 ? "-" : "") + Simbolo(m) + (Math.Abs(v) >= 1e6 ? Ctx.Compacto(Math.Abs(v)) : Math.Abs(v).ToString("N0", BR));
    public static double Div(string m) => m?.Length == 3 && "BIF CLP DJF GNF JPY KMF KRW MGA PYG RWF UGX VND VUV XAF XOF XPF".Contains(m.ToUpperInvariant()) ? 1 : 100;   // centavos → moeda
    public static string Data(DateTime d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    public static DateTime Dia(string s) => DateTime.ParseExact(s[..10], "yyyy-MM-dd", CultureInfo.InvariantCulture);   // balde diário da API
    public static DateTime Local(string s) => DateTimeOffset.Parse(s, CultureInfo.InvariantCulture).LocalDateTime;
    public static double Num(JsonElement e) => e.ValueKind == JsonValueKind.Number ? e.GetDouble() : e.ValueKind == JsonValueKind.String ? double.Parse(e.GetString(), CultureInfo.InvariantCulture) : 0;
    public static bool Sim(JsonElement e, string k) => e.TryGetProperty(k, out var x) && x.ValueKind == JsonValueKind.True;

    // Câmbio do dia (frankfurter.app), guardado por 6 h.
    public static async Task<double> TaxaAsync(string de, string para)
    {
        if (de == para) return 1;
        if (taxas.TryGetValue(de + para, out var c) && c.quando > DateTime.Now.AddHours(-6)) return c.t;
        using var j = JsonDocument.Parse(await Net.Http.GetStringAsync($"https://api.frankfurter.app/latest?from={de}&to={para}"));
        var t = j.RootElement.GetProperty("rates").GetProperty(para).GetDouble();
        taxas[de + para] = (t, DateTime.Now); return t;
    }

    public static async Task<JsonElement> Json(string url, Action<HttpRequestMessage> cab, HttpContent corpo = null)
    {
        using var q = new HttpRequestMessage(corpo == null ? HttpMethod.Get : HttpMethod.Post, url) { Content = corpo };
        cab?.Invoke(q);
        using var r = await Net.Http.SendAsync(q);
        r.EnsureSuccessStatusCode();
        using var d = JsonDocument.Parse(await r.Content.ReadAsStringAsync());
        return d.RootElement.Clone();
    }
    public static Task<JsonElement> Bearer(string url, string chave, string accept = null) =>
        Json(url, q => { q.Headers.Authorization = new("Bearer", chave); if (accept != null) q.Headers.Accept.ParseAdd(accept); });
}

// Base: tile de valor (30 dias) ou de gráfico (semana, % e linha de 14 dias). Atualiza a cada 15 min numa Task.
abstract class FinW : ContaWidget
{
    public override string Categoria => Cat.Financas;
    public virtual bool Grafico => false;
    public abstract string Loja { get; }
    protected virtual string Curto => Loja;
    protected virtual string Oque => "Receita líquida";
    public override string Id => Grafico ? Servico + "_grafico" : Servico;
    public override string Nome => Grafico ? "Gráfico do " + Curto : Loja;
    public override string Descricao => Grafico ? Oque + " da semana, variação e a linha de 14 dias." : Oque + " dos últimos 30 dias.";
    public override float Largura => Grafico ? 172 : 136;
    public override SizeF PainelDados => new(340, 196);
    protected abstract Color Cor { get; }
    protected virtual Color Tinta => Color.White;
    protected virtual Color? Contorno => null;
    protected abstract string Marca { get; }                                    // letra ou glifo da Segoe Fluent Icons
    protected abstract double[] Exemplo { get; }                                // 30 dias, semana, % (até conectar)
    protected abstract Task Buscar(Action<DateTime, double, string> somar);    // receita por dia, na moeda (ex.: 12,50 USD)
    public FinDados D => Conectado && FinUtil.Dados.TryGetValue(Servico, out var d) ? d : null;
    float[] ex;

    public override void Tick() => Atualizar();
    public override void Desconectou() { FinUtil.Dados.TryRemove(Servico, out _); FinUtil.Prox.TryRemove(Servico, out _); }

    public void Atualizar()
    {
        if (!Conectado || FinUtil.Prox.TryGetValue(Servico, out var p) && DateTime.Now < p) return;
        FinUtil.Prox[Servico] = DateTime.Now.AddMinutes(15);
        Task.Run(async () =>
        {
            var d = new FinDados { Quando = DateTime.Now };
            try
            {
                var por = new Dictionary<string, double[]>();
                await Buscar((dia, v, m) =>
                {
                    int i = 29 - (DateTime.Today - dia.Date).Days; m = m.ToUpperInvariant();
                    if (i is < 0 or > 29) return;
                    if (!por.TryGetValue(m, out var a)) por[m] = a = new double[30];
                    a[i] += v;
                });
                d.Moeda = por.Count == 0 ? "USD" : por.MaxBy(kv => kv.Value.Sum()).Key; d.Dias = new double[30];
                foreach (var (m, a) in por)                                      // moedas misturadas: converte para a principal
                {
                    double t; try { t = await FinUtil.TaxaAsync(m, d.Moeda); } catch { continue; }
                    for (int i = 0; i < 30; i++) d.Dias[i] += a[i] * t;
                }
            }
            catch (Exception e)
            {
                var v = FinUtil.Dados.GetValueOrDefault(Servico);
                d = new FinDados { Dias = v?.Dias, Moeda = v?.Moeda ?? "USD", Quando = v?.Quando ?? default, Erro = Motivo(e) };
                FinUtil.Prox[Servico] = DateTime.Now.AddMinutes(2);
            }
            if (Conectado) FinUtil.Dados[Servico] = d;
        });
    }
    public static string Motivo(Exception e) => e switch
    {
        FinErro => e.Message,
        HttpRequestException { StatusCode: HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden } => "Chave recusada pelo serviço",
        HttpRequestException { StatusCode: HttpStatusCode s } => $"Erro {(int)s} do serviço",
        _ => "Sem conexão ou resposta inesperada",
    };

    // Total de 30 dias, últimos 7, % contra os 7 anteriores e a linha de 14 dias.
    (double tot, double sem, double? pct, float[] linha, string m) Numeros()
    {
        if (!Conectado)
        {
            var r = new Random(Servico.Sum(ch => ch)); float v = 1;
            ex ??= Enumerable.Range(0, 14).Select(_ => v = Math.Max(0.3f, v + (float)(r.NextDouble() - 0.4) * 0.3f)).ToArray();
            return (Exemplo[0], Exemplo[1], Exemplo[2], ex, "USD");
        }
        var x = D?.Dias; if (x == null) return (double.NaN, double.NaN, null, null, D?.Moeda ?? "USD");
        double s = x[23..].Sum(), a = x[16..23].Sum();
        return (x.Sum(), s, a > 0 ? (s / a - 1) * 100 : null, x[16..].Select(d => (float)d).ToArray(), D.Moeda);
    }

    public void Logo(Ctx c, RectangleF r)                                       // ícone redondo na cor da marca
    {
        c.Circulo(r, Cor);
        if (Contorno is Color k) { using var pen = new Pen(k, Math.Max(1, r.Width / 14)); c.G.DrawEllipse(pen, RectangleF.Inflate(r, -r.Width / 14, -r.Width / 14)); }
        if (Marca[0] >= '') c.Icone(Marca, r, r.Height * 0.55f, Tinta);
        else c.Texto(Marca, r with { Y = r.Y + r.Height * 0.04f }, r.Height * 0.6f, Tinta, P.Negrito);
    }

    static void Variacao(Ctx c, double? p, RectangleF r, float tam)          // ▲ 27% verde / ▼ 5% vermelho
    {
        if (p is not double v) return;
        var cor = v >= 0 ? Ctx.Verde : Ctx.Vermelho; var s = Math.Abs(v).ToString("0", FinUtil.BR) + "%";
        float w = c.Medir(s, tam, P.Semi).Width, h = tam * 0.3f, x = r.Right - w - h * 2.2f - tam * 0.3f, y = r.Y + r.Height / 2, k = v >= 0 ? 1 : -1;
        using var b = new SolidBrush(cor);
        c.G.FillPolygon(b, new PointF[] { new(x, y + h * k), new(x + h * 2.2f, y + h * k), new(x + h * 1.1f, y - h * k) });
        c.Texto(s, r, tam, cor, P.Semi, Al.Fim);
    }

    static void Linha(Ctx c, RectangleF g, float[] v, float min)              // linha verde com área e ponto no fim
    {
        float hi = v.Max(); if (hi - min < 1e-6f) hi = min + 1;
        c.Grafico(g, v, Ctx.Verde, min: min, max: hi);
        float y = g.Bottom - g.Height * Math.Clamp((v[^1] - min) / (hi - min), 0, 1);
        c.Circulo(new RectangleF(g.Right - 2.2f, y - 2.2f, 4.4f, 4.4f), Ctx.Verde);
    }

    public override void Desenhar(Ctx c, RectangleF r)
    {
        var (tot, sem, pct, linha, m) = Numeros();
        if (!Grafico)
        {
            Logo(c, new RectangleF(r.Right - 24, r.Y + 7, 15, 15));
            c.Texto(FinUtil.Valor(tot, m), new RectangleF(r.X + 9, r.Y + 4, r.Width - 36, 22), 18, null, P.Negrito, Al.Ini);
            c.Texto("receita líquida · 30 dias", new RectangleF(r.X + 9, r.Y + 25, r.Width - 14, 13), 10, c.T.Texto2, h: Al.Ini);
            return;
        }
        Logo(c, new RectangleF(r.X + 8, r.Y + 4, 13, 13));
        var v = FinUtil.Valor(sem, m); float w = c.Medir(v, 12.5f, P.Negrito).Width + 2;
        c.Texto("Receita líquida", new RectangleF(r.X + 25, r.Y + 3, r.Width - 39 - w, 15), 11, null, P.Semi, Al.Ini);
        c.Texto(v, new RectangleF(r.Right - 9 - w, r.Y + 3, w, 15), 12.5f, null, P.Negrito, Al.Fim);
        Variacao(c, pct, new RectangleF(r.Right - 70, r.Y + 14, 61, 10), 9.5f);
        if (linha != null) { float lo = linha.Min(), hi = linha.Max(); Linha(c, new RectangleF(r.X + 9, r.Y + 27, r.Width - 20, 13), linha, lo - (hi - lo) * 0.3f); }
    }

    // Card conectado: total, semana, % e a linha dos 30 dias.
    public override void DesenharDados(Ctx c, RectangleF r)
    {
        var (tot, sem, pct, _, m) = Numeros(); var d = D;
        Logo(c, new RectangleF(r.X, r.Y + 2, 22, 22));
        c.Texto(Loja, new RectangleF(r.X + 30, r.Y, r.Width - 30, 26), 15, null, P.Semi, Al.Ini);
        c.Texto(FinUtil.Valor(tot, m), new RectangleF(r.X, r.Y + 34, 200, 32), 26, null, P.Negrito, Al.Ini);
        c.Texto("receita líquida · 30 dias", new RectangleF(r.X, r.Y + 66, 200, 16), 12, c.T.Texto2, h: Al.Ini);
        c.Texto("últimos 7 dias", new RectangleF(r.Right - 130, r.Y + 34, 130, 14), 11, c.T.Texto2, h: Al.Fim);
        c.Texto(FinUtil.Valor(sem, m), new RectangleF(r.Right - 130, r.Y + 48, 130, 22), 17, null, P.Semi, Al.Fim);
        Variacao(c, pct, new RectangleF(r.Right - 130, r.Y + 70, 130, 14), 11.5f);
        if (d?.Dias != null) Linha(c, new RectangleF(r.X + 2, r.Y + 96, r.Width - 6, r.Height - 100), d.Dias.Select(x => (float)x).ToArray(), Math.Min(0, (float)d.Dias.Min()));
        else c.Texto(d?.Erro == null ? "Buscando…" : "Sem dados", new RectangleF(r.X, r.Y + 96, r.Width, r.Height - 100), 13, c.T.Texto2);
        var st = d == null ? "Buscando…" : d.Erro ?? "Atualizado às " + d.Quando.ToString("HH:mm");
        c.Texto(st, new RectangleF(r.X, r.Bottom + 6, r.Width - 110, 20), 11.5f, d?.Erro != null ? Ctx.Vermelho : c.T.Texto2, h: Al.Ini);
    }
}

// ---- Polar: GET /v1/metrics/ (net_revenue por dia, em centavos de dólar) ----
class FinPolar : FinW
{
    public override string Servico => "polar";
    public override string Loja => "Polar";
    protected override Color Cor => Color.FromArgb(14, 14, 16);
    protected override Color? Contorno => Color.FromArgb(200, 255, 255, 255);
    protected override string Marca => "";
    protected override double[] Exemplo => [1407, 651, 27];
    public override (string k, string rotulo, bool segredo)[] Campos => [("token", "Token de acesso da organização", true)];
    public override string ComoConectar => "https://polar.sh/docs/integrate/oat";
    public override string Explicacao => "Crie um token da organização com o escopo metrics:read. Ele fica só neste PC.";
    protected override async Task Buscar(Action<DateTime, double, string> somar)
    {
        var j = await FinUtil.Bearer($"https://api.polar.sh/v1/metrics/?start_date={FinUtil.Data(FinUtil.Ini)}&end_date={FinUtil.Data(DateTime.Today)}&interval=day&metrics=net_revenue", Campo("token"));
        foreach (var p in j.GetProperty("periods").EnumerateArray())
            somar(FinUtil.Dia(p.GetProperty("timestamp").GetString()), p.TryGetProperty("net_revenue", out var v) ? FinUtil.Num(v) / 100 : 0, "USD");
    }
}
class FinPolarG : FinPolar { public override bool Grafico => true; }

// ---- Visão geral do Polar: receita e pedidos (30 dias), assinaturas ativas e MRR (hoje), na mesma chamada /v1/metrics/ e com a mesma chave ----
class FinPolarResumo : ContaWidget
{
    public override string Id => "polar_resumo";
    public override string Nome => "Visão geral do Polar";
    public override string Categoria => Cat.Financas;
    public override string Descricao => "Receita e pedidos dos últimos 30 dias, assinaturas ativas e MRR do Polar.";
    public override string Servico => "polar";
    public override float Largura => 272;
    public override SizeF PainelDados => new(340, 236);
    static FinPolar Polar => (FinPolar)Achar("polar");                         // mesma marca, campos e explicação do widget Polar
    public override (string k, string rotulo, bool segredo)[] Campos => Polar.Campos;
    public override string ComoConectar => Polar.ComoConectar;
    public override string Explicacao => Polar.Explicacao;
    static readonly double[] Ex = [1407, 1281, 52, 34, 980];                    // receita, líquida, pedidos, assinaturas ativas, MRR (exemplo)
    double[] v; float[] linha; string erro; DateTime quando, prox; int ocupado;
    double[] V => Conectado ? v : Ex;

    public override void Tick()
    {
        if (!Conectado || DateTime.Now < prox || Interlocked.Exchange(ref ocupado, 1) == 1) return;
        prox = DateTime.Now.AddMinutes(15);
        Task.Run(async () =>
        {
            try
            {
                var j = await FinUtil.Bearer($"https://api.polar.sh/v1/metrics/?start_date={FinUtil.Data(FinUtil.Ini)}&end_date={FinUtil.Data(DateTime.Today)}&interval=day" +
                    "&metrics=revenue&metrics=net_revenue&metrics=orders&metrics=active_subscriptions&metrics=monthly_recurring_revenue", Campo("token"));
                var ps = j.GetProperty("periods").EnumerateArray().ToArray();
                if (ps.Length == 0) throw new FinErro("O Polar não mandou dados");
                static double N(JsonElement p, string k) => p.TryGetProperty(k, out var x) ? FinUtil.Num(x) : 0;
                double S(string k) => ps.Sum(p => N(p, k));
                v = [S("revenue") / 100, S("net_revenue") / 100, S("orders"), N(ps[^1], "active_subscriptions"), N(ps[^1], "monthly_recurring_revenue") / 100];   // dinheiro vem em centavos
                linha = ps.Select(p => (float)N(p, "revenue") / 100).ToArray(); erro = null; quando = DateTime.Now;
            }
            catch (Exception e) { erro = FinW.Motivo(e); prox = DateTime.Now.AddMinutes(2); }
            ocupado = 0;
        });
    }
    public override void Desconectou() { v = null; linha = null; erro = null; prox = default; }

    static string Usd(double[] x, int i) => x == null ? "—" : FinUtil.Valor(x[i], "USD");
    static string Qtd(double[] x, int i) => x == null ? "—" : Ctx.Compacto(x[i]);

    public override void Desenhar(Ctx c, RectangleF r)
    {
        var x = V; Polar.Logo(c, new RectangleF(r.X + 8, r.Y + 13, 18, 18));
        (string n, string rot)[] cs = [(Usd(x, 0), "receita"), (Qtd(x, 2), "pedidos"), (Qtd(x, 3), "assinaturas"), (Usd(x, 4), "MRR")];
        float w = (r.Width - 34) / 4;
        for (int i = 0; i < 4; i++)
        {
            var q = new RectangleF(r.X + 34 + i * w, r.Y, w - 4, r.Height);
            c.Texto(cs[i].n, q with { Y = r.Y + 5, Height = 20 }, 14, null, P.Negrito, Al.Ini);
            c.Texto(cs[i].rot, q with { Y = r.Y + 25, Height = 13 }, 10, c.T.Texto2, h: Al.Ini);
        }
        if (erro != null) c.Circulo(new RectangleF(r.Right - 9, r.Y + 4, 5, 5), Ctx.Vermelho);
    }

    public override void DesenharDados(Ctx c, RectangleF r)
    {
        var x = v;
        Polar.Logo(c, new RectangleF(r.X, r.Y + 2, 22, 22));
        c.Texto("Polar", new RectangleF(r.X + 30, r.Y, 150, 26), 15, null, P.Semi, Al.Ini);
        c.Texto("últimos 30 dias", new RectangleF(r.Right - 150, r.Y, 150, 26), 11.5f, c.T.Texto2, h: Al.Fim);
        (string n, string rot)[] cs = [(Usd(x, 0), "receita · líquida " + Usd(x, 1)), (Qtd(x, 2), "pedidos"), (Qtd(x, 3), "assinaturas ativas"), (Usd(x, 4), "receita recorrente (MRR)")];
        float w = (r.Width - 6) / 2;
        for (int i = 0; i < 4; i++)
        {
            var b = new RectangleF(r.X + i % 2 * (w + 6), r.Y + 34 + i / 2 * 56, w, 50); c.Card(b);
            c.Texto(cs[i].n, new RectangleF(b.X + 10, b.Y + 5, b.Width - 20, 24), 18, null, P.Negrito, Al.Ini);
            c.Texto(cs[i].rot, new RectangleF(b.X + 10, b.Y + 29, b.Width - 20, 15), 11, c.T.Texto2, h: Al.Ini);
        }
        var g = new RectangleF(r.X + 2, r.Y + 156, r.Width - 4, r.Height - 160);
        if (linha != null) c.Grafico(g, linha, Ctx.Verde, min: 0);
        else c.Texto(erro == null ? "Buscando…" : "Sem dados", g, 13, c.T.Texto2);
        c.Texto(erro ?? (x != null ? "Receita por dia · atualizado às " + quando.ToString("HH:mm") : "Buscando…"), new RectangleF(r.X, r.Bottom + 6, r.Width - 110, 20), 11.5f, erro != null ? Ctx.Vermelho : c.T.Texto2, h: Al.Ini);
    }
}

// ---- Stripe: GET /v1/balance_transactions (campo net = valor menos taxas; reembolsos entram negativos) ----
class FinStripe : FinW
{
    public override string Servico => "stripe";
    public override string Loja => "Stripe";
    protected override Color Cor => Color.FromArgb(99, 91, 255);
    protected override string Marca => "S";
    protected override double[] Exemplo => [5336, 2980, 31];
    public override (string k, string rotulo, bool segredo)[] Campos => [("chave", "Chave restrita (rk_live_…)", true)];
    public override string ComoConectar => "https://docs.stripe.com/keys/restricted-api-keys";
    public override string Explicacao => "Crie uma chave restrita só com leitura de saldo (Balance). Ela fica só neste PC.";
    const string Receita = " charge payment refund payment_refund payment_failure_refund payment_reversal refund_failure adjustment stripe_fee stripe_fx_fee tax_fee application_fee application_fee_refund ";
    protected override async Task Buscar(Action<DateTime, double, string> somar)
    {
        string u = $"https://api.stripe.com/v1/balance_transactions?limit=100&created[gte]={new DateTimeOffset(FinUtil.Ini).ToUnixTimeSeconds()}", depois = "";
        for (int n = 0; n < 100; n++)
        {
            var j = await FinUtil.Bearer(u + depois, Campo("chave"));
            foreach (var t in j.GetProperty("data").EnumerateArray())
            {
                depois = "&starting_after=" + t.GetProperty("id").GetString();
                if (!Receita.Contains(" " + t.GetProperty("type").GetString() + " ")) continue;     // ignora repasses, transferências etc.
                var m = t.GetProperty("currency").GetString();
                somar(DateTimeOffset.FromUnixTimeSeconds(t.GetProperty("created").GetInt64()).LocalDateTime, FinUtil.Num(t.GetProperty("net")) / FinUtil.Div(m), m);
            }
            if (!FinUtil.Sim(j, "has_more")) break;
        }
    }
}
class FinStripeG : FinStripe { public override bool Grafico => true; }

// ---- Dodo Payments: GET /balances/ledger (créditos menos impostos, taxas e reembolsos; sem os repasses) ----
class FinDodo : FinW
{
    public override string Servico => "dodo";
    public override string Loja => "Dodo Payments";
    protected override string Curto => "Dodo";
    protected override Color Cor => Color.FromArgb(198, 244, 50);
    protected override Color Tinta => Color.FromArgb(20, 20, 20);
    protected override string Marca => "D";
    protected override double[] Exemplo => [3630, 1101, 19];
    public override (string k, string rotulo, bool segredo)[] Campos => [("chave", "Chave de API", true)];
    public override string ComoConectar => "https://docs.dodopayments.com/api-reference/introduction";
    public override string Explicacao => "Em Developer → API Keys, crie uma chave com leitura em Balances. Fica só neste PC.";
    const string Fora = " payout payout_fees payout_reversal payout_fees_reversal reserve_hold reserve_release currency_conversion ";
    protected override async Task Buscar(Action<DateTime, double, string> somar)
    {
        var k = Campo("chave"); var b = k.StartsWith("dodo_test_") ? "https://test.dodopayments.com" : "https://live.dodopayments.com";
        var ini = FinUtil.Ini.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
        for (int n = 0; n < 50; n++)
        {
            var itens = (await FinUtil.Bearer($"{b}/balances/ledger?created_at_gte={ini}&page_size=100&page_number={n}", k)).GetProperty("items");
            foreach (var e in itens.EnumerateArray())
            {
                if (Fora.Contains(" " + e.GetProperty("event_type").GetString() + " ")) continue;
                var m = e.GetProperty("currency").GetString();
                somar(FinUtil.Local(e.GetProperty("created_at").GetString()), (FinUtil.Sim(e, "is_credit") ? 1 : -1) * FinUtil.Num(e.GetProperty("amount")) / FinUtil.Div(m), m);
            }
            if (itens.GetArrayLength() < 100) break;
        }
    }
}
class FinDodoG : FinDodo { public override bool Grafico => true; }

// ---- Shopify: Admin GraphQL, ShopifyQL "FROM sales SHOW net_sales" por dia (escopo read_reports) ----
class FinShopify : FinW
{
    public override string Servico => "shopify";
    public override string Loja => "Shopify";
    protected override string Oque => "Vendas líquidas";
    protected override Color Cor => Color.FromArgb(94, 142, 62);
    protected override string Marca => "";
    protected override double[] Exemplo => [17491, 4610, 18];
    public override (string k, string rotulo, bool segredo)[] Campos => [("loja", "Domínio (minhaloja.myshopify.com)", false), ("token", "Token shpat_… ou client_id:client_secret", true)];
    public override string ComoConectar => "https://shopify.dev/docs/apps/build/dev-dashboard/get-api-access-tokens";
    public override string Explicacao => "App da sua loja com o escopo read_reports. Token e domínio ficam só neste PC.";
    static string tok; static DateTime expira;
    public override void Desconectou() { base.Desconectou(); tok = null; }
    protected override async Task Buscar(Action<DateTime, double, string> somar)
    {
        var s = Campo("loja").Trim().ToLowerInvariant().Replace("https://", "").Replace("http://", "").TrimEnd('/');
        if (!s.Contains('.')) s += ".myshopify.com";
        if (!s.EndsWith(".myshopify.com")) throw new FinErro("Use o domínio .myshopify.com da loja");   // o token só vai para a Shopify
        var t = Campo("token"); int i = t.IndexOf(':');
        if (i > 0 && !t.StartsWith("shpat_"))                                   // app do Dev Dashboard: troca client_id:secret por um token de 24 h
        {
            if (tok == null || DateTime.Now > expira)
            {
                var o = await FinUtil.Json($"https://{s}/admin/oauth/access_token", null, new FormUrlEncodedContent(new Dictionary<string, string>
                    { ["grant_type"] = "client_credentials", ["client_id"] = t[..i], ["client_secret"] = t[(i + 1)..] }));
                tok = o.GetProperty("access_token").GetString(); expira = DateTime.Now.AddHours(23);
            }
            t = tok;
        }
        const string q = "{ shop { currencyCode } shopifyqlQuery(query: \"FROM sales SHOW net_sales TIMESERIES day SINCE -29d UNTIL today\") { tableData { rows } parseErrors } }";
        var j = await FinUtil.Json($"https://{s}/admin/api/2026-10/graphql.json", r => r.Headers.Add("X-Shopify-Access-Token", t),
            new StringContent(JsonSerializer.Serialize(new { query = q }), Encoding.UTF8, "application/json"));
        if (j.TryGetProperty("errors", out _)) throw new FinErro("Consulta recusada (o app precisa de read_reports)");
        var x = j.GetProperty("data"); var m = x.GetProperty("shop").GetProperty("currencyCode").GetString(); var r = x.GetProperty("shopifyqlQuery");
        if (r.GetProperty("parseErrors").GetArrayLength() > 0) throw new FinErro("Erro na consulta ShopifyQL");
        foreach (var l in r.GetProperty("tableData").GetProperty("rows").EnumerateArray())
            somar(FinUtil.Dia(l.GetProperty("day").GetString()), FinUtil.Num(l.GetProperty("net_sales")), m);
    }
}
class FinShopifyG : FinShopify { public override bool Grafico => true; }

// ---- Lemon Squeezy: GET /v1/orders (total − impostos − reembolsos, em USD) ----
class FinLemon : FinW
{
    public override string Servico => "lemon";
    public override string Loja => "Lemon Squeezy";
    protected override string Oque => "Receita após impostos e reembolsos";
    protected override Color Cor => Color.FromArgb(112, 71, 235);
    protected override Color Tinta => Color.FromArgb(255, 200, 60);
    protected override string Marca => "L";
    protected override double[] Exemplo => [2970, 812, 27];
    public override (string k, string rotulo, bool segredo)[] Campos => [("chave", "Chave de API", true)];
    public override string ComoConectar => "https://docs.lemonsqueezy.com/api/getting-started/requests";
    public override string Explicacao => "Crie uma chave em Settings → API no painel da Lemon Squeezy. Fica só neste PC.";
    protected override async Task Buscar(Action<DateTime, double, string> somar)
    {
        for (int n = 1; n <= 50; n++)
        {
            var j = await FinUtil.Bearer($"https://api.lemonsqueezy.com/v1/orders?page[size]=100&page[number]={n}", Campo("chave"), "application/vnd.api+json");
            bool fim = false;
            foreach (var o in j.GetProperty("data").EnumerateArray())             // vem do mais novo para o mais velho
            {
                var a = o.GetProperty("attributes"); var dia = FinUtil.Local(a.GetProperty("created_at").GetString());
                if (dia < FinUtil.Ini) { fim = true; break; }
                if (a.GetProperty("status").GetString() is "paid" or "partial_refund")
                    somar(dia, (FinUtil.Num(a.GetProperty("total_usd")) - FinUtil.Num(a.GetProperty("tax_usd")) - FinUtil.Num(a.GetProperty("refunded_amount_usd"))) / 100, "USD");
            }
            if (fim || n >= j.GetProperty("meta").GetProperty("page").GetProperty("lastPage").GetInt32()) break;
        }
    }
}
class FinLemonG : FinLemon { public override bool Grafico => true; }

// ---- Paddle Billing: GET /metrics/revenue (receita líquida de impostos e taxas, por dia) ----
class FinPaddle : FinW
{
    public override string Servico => "paddle";
    public override string Loja => "Paddle";
    protected override Color Cor => Color.FromArgb(253, 221, 53);
    protected override Color Tinta => Color.FromArgb(20, 20, 20);
    protected override string Marca => "P";
    protected override double[] Exemplo => [8807, 2272, 12];
    public override (string k, string rotulo, bool segredo)[] Campos => [("chave", "Chave de API", true)];
    public override string ComoConectar => "https://developer.paddle.com/api-reference/about/api-keys";
    public override string Explicacao => "Crie uma chave de API só com a permissão metrics.read. Ela fica só neste PC.";
    protected override async Task Buscar(Action<DateTime, double, string> somar)
    {
        var j = (await FinUtil.Bearer($"https://api.paddle.com/metrics/revenue?from={FinUtil.Data(FinUtil.Ini)}&to={FinUtil.Data(DateTime.Today.AddDays(1))}", Campo("chave"))).GetProperty("data");
        var m = j.GetProperty("currency_code").GetString();
        foreach (var p in j.GetProperty("timeseries").EnumerateArray())
            somar(FinUtil.Dia(p.GetProperty("timestamp").GetString()), FinUtil.Num(p.GetProperty("amount")) / FinUtil.Div(m), m);
    }
}
class FinPaddleG : FinPaddle { public override bool Grafico => true; }

// ---- Gumroad: GET /v2/sales (preço − taxa do Gumroad; ignora reembolsadas e estornadas) ----
class FinGumroad : FinW
{
    public override string Servico => "gumroad";
    public override string Loja => "Gumroad";
    protected override string Oque => "O que sobrou depois da taxa";
    protected override Color Cor => Color.FromArgb(255, 144, 232);
    protected override Color Tinta => Color.FromArgb(20, 20, 20);
    protected override Color? Contorno => Color.FromArgb(20, 20, 20);
    protected override string Marca => "G";
    protected override double[] Exemplo => [1613, 453, 36];
    public override (string k, string rotulo, bool segredo)[] Campos => [("token", "Token de acesso", true)];
    public override string ComoConectar => "https://gumroad.com/help/article/280-create-application-api";
    public override string Explicacao => "Crie um app para a API e gere o token de acesso (view_sales). Fica só neste PC.";
    protected override async Task Buscar(Action<DateTime, double, string> somar)
    {
        string pag = "";
        for (int n = 0; n < 100; n++)
        {
            var j = await FinUtil.Bearer($"https://api.gumroad.com/v2/sales?after={FinUtil.Data(FinUtil.Ini.AddDays(-1))}{pag}", Campo("token"));
            foreach (var v in j.GetProperty("sales").EnumerateArray())
            {
                if (FinUtil.Sim(v, "refunded") || FinUtil.Sim(v, "chargedback")) continue;
                var m = v.GetProperty("currency").GetString();
                somar(FinUtil.Local(v.GetProperty("created_at").GetString()), (FinUtil.Num(v.GetProperty("price")) - FinUtil.Num(v.GetProperty("gumroad_fee"))) / FinUtil.Div(m), m);
            }
            if (!j.TryGetProperty("next_page_key", out var k) || k.ValueKind != JsonValueKind.String) break;
            pag = "&page_key=" + Uri.EscapeDataString(k.GetString());
        }
    }
}
class FinGumroadG : FinGumroad { public override bool Grafico => true; }

// ===================== Receita total: soma de todas as lojas conectadas, com meta do mês =====================
class FinTotal : Widget
{
    public override string Id => "receita_total";
    public override string Nome => "Receita total";
    public override string Categoria => Cat.Financas;
    public override string Descricao => "Soma dos últimos 30 dias de todas as lojas, com a meta do mês.";
    public override float Largura => 156;
    public override SizeF Painel => new(320, 298);
    static IEnumerable<FinW> Lojas => Todos.OfType<FinW>().Where(w => !w.Grafico);
    static readonly string[] moedas = ["", "USD", "BRL", "EUR", "GBP"];        // "" = a da primeira loja conectada
    double total = double.NaN; string moeda = "USD"; bool misto, falhou, ocupado; int conectadas; DateTime prox;
    double Meta => Ler("meta", 15000.0);
    string Escolhida => Ler("moeda", "");

    public override void Tick()
    {
        foreach (var l in Lojas) l.Atualizar();                                 // mesmo fetch dos widgets de cada loja
        if (ocupado || DateTime.Now < prox) return;
        ocupado = true; prox = DateTime.Now.AddSeconds(30);
        Task.Run(async () =>
        {
            var ds = Lojas.Select(l => l.D).Where(d => d?.Dias != null).ToList();
            string m = Escolhida is { Length: 3 } e ? e : ds.FirstOrDefault()?.Moeda ?? "USD";
            double s = 0; bool f = false;
            foreach (var d in ds) try { s += d.Dias.Sum() * await FinUtil.TaxaAsync(d.Moeda, m); } catch { f = true; }
            (total, moeda, misto, falhou, conectadas) = (ds.Count > 0 ? s : double.NaN, m, ds.Any(d => d.Moeda != m), f, Lojas.Count(l => l.Conectado));
            ocupado = false;
        });
    }

    (double v, string m, bool ex) Valores() => conectadas == 0 ? (8551, Escolhida is { Length: 3 } e ? e : "USD", true) : (total, moeda, false);
    float Frac(double v) => Meta > 0 && !double.IsNaN(v) ? (float)(v / Meta) : 0;
    static string Pct(float f) => (f * 100).ToString("0", FinUtil.BR) + "%";
    static string Mes => DateTime.Today.ToString("MMM", FinUtil.BR).TrimEnd('.') + " " + (100 * DateTime.Today.Day / DateTime.DaysInMonth(DateTime.Today.Year, DateTime.Today.Month)) + "%";

    public override void Desenhar(Ctx c, RectangleF r)
    {
        var (v, m, _) = Valores(); float f = Frac(v); var a = new RectangleF(r.X + 7, r.Y + 6, 32, 32);
        c.Anel(a, f, Ctx.Verde, 3.4f);
        c.Texto(Pct(f), a, 9, null, P.Semi);
        c.Texto(FinUtil.Valor(v, m), new RectangleF(r.X + 46, r.Y + 4, r.Width - 52, 22), 18, null, P.Negrito, Al.Ini);
        c.Texto($"de {FinUtil.Valor(Meta, m)} · {Mes}", new RectangleF(r.X + 46, r.Y + 25, r.Width - 50, 13), 10, c.T.Texto2, h: Al.Ini);
    }

    public override void DesenharPainel(Ctx c, RectangleF r)
    {
        var (v, m, ex) = Valores(); float f = Frac(v); var a = new RectangleF(r.X, r.Y, 66, 66);
        c.Anel(a, f, Ctx.Verde, 6);
        c.Texto(Pct(f), a, 15, null, P.Semi);
        c.Texto(FinUtil.Valor(v, m), new RectangleF(r.X + 80, r.Y + 2, r.Width - 80, 30), 26, null, P.Negrito, Al.Ini);
        c.Texto($"de {FinUtil.Valor(Meta, m)} · meta do mês", new RectangleF(r.X + 80, r.Y + 32, r.Width - 80, 16), 12, c.T.Texto2, h: Al.Ini);
        c.Texto($"Ritmo: {Pct(f)} da meta com {Mes.Split(' ')[1]} do mês", new RectangleF(r.X + 80, r.Y + 49, r.Width - 80, 16), 12, c.T.Texto2, h: Al.Ini);
        float y = r.Y + 80;
        var t = c.Entrada(new RectangleF(r.X, y, r.Width - 88, 32), Id + ".meta", "Meta mensal e Enter", out bool ok, Meta.ToString("N0", FinUtil.BR));
        if (ok && double.TryParse(t, NumberStyles.Number, FinUtil.BR, out var nm) && nm > 0) { Por("meta", nm); prox = default; }
        var q = new RectangleF(r.Right - 80, y, 80, 32); c.Ret(q, Color.FromArgb(22, c.T.Texto), 8);
        if (c.Botao(q, "Moeda da soma (clique para trocar)")) { Por("moeda", moedas[(Array.IndexOf(moedas, Escolhida) + 1) % moedas.Length]); prox = default; }
        c.Texto(Escolhida == "" ? "Auto" : Escolhida, q, 13, null, P.Semi);
        y += 44;
        foreach (var l in Lojas)
        {
            var d = l.D; bool con = l.Conectado;
            l.Logo(c, new RectangleF(r.X, y + 3, 16, 16));
            c.Texto(l.Loja, new RectangleF(r.X + 24, y, 150, 22), 12.5f, null, h: Al.Ini);
            var s = !con ? "não conectado" : d?.Dias != null ? FinUtil.Valor(d.Dias.Sum(), d.Moeda) : d?.Erro != null ? "erro" : "buscando…";
            c.Texto(s, new RectangleF(r.Right - 140, y, 140, 22), 12.5f, d?.Dias != null ? c.T.Texto : d?.Erro != null ? Ctx.Vermelho : c.T.Texto2, d?.Dias != null ? P.Semi : P.Normal, Al.Fim);
            y += 22;
        }
        var nota = ex ? "Exemplo: conecte uma loja clicando no widget dela." : falhou ? "Sem cotação para uma das moedas; ela ficou de fora."
            : misto ? $"Convertido para {m} pela cotação do dia (frankfurter.app)." : "";
        c.Texto(nota, new RectangleF(r.X, y + 6, r.Width, 16), 11, c.T.Texto2, h: Al.Ini);
    }
}
