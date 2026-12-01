using System.Globalization;
using System.Text.Json;

// ===================== IA: limites dos planos e saldo das APIs =====================

// Uma linha: rótulo | barra (Frac < 0 = sem barra) | quando reseta (ou nota em cinza) | valor em negrito.
record IALinha(string Rotulo, float Frac, DateTime? Reseta, string Valor, string Nota = null)
{
    public static IALinha Pct(string rotulo, float frac, DateTime reseta) => new(rotulo, frac, reseta, $"{frac * 100:0}%");
}

// Ícone do serviço: cor típica da marca + glifo da Segoe Fluent Icons ou letra (sem logos).
record IAMarca(string Nome, Color Cor, string Glifo = null, string Letra = null, Color? Tinta = null);

// O que o tile "Limites de IA" lê de cada widget (implementado pelos próprios widgets).
interface IAFonte { string Id { get; } string Nome { get; } IAMarca Marca { get; } IALinha[] Linhas { get; } string Selo { get; } void Tick(); }

static class IAUi
{
    public static readonly IAMarca Claude = new("Claude", Color.FromArgb(217, 119, 87), Letra: "C"),
        ChatGPT = new("ChatGPT", Color.FromArgb(16, 163, 127), Glifo: "\uE8BD"),
        Gemini = new("Gemini", Color.FromArgb(76, 123, 244), Glifo: "\uE735"),
        Grok = new("Grok", Color.FromArgb(206, 206, 214), Letra: "G", Tinta: Color.FromArgb(20, 20, 22)),
        DeepSeek = new("DeepSeek", Color.FromArgb(77, 107, 254), Letra: "D"),
        Glm = new("GLM", Color.FromArgb(40, 40, 44), Letra: "Z"),
        OpenCode = new("OpenCode", Color.FromArgb(40, 40, 44), Glifo: "\uE756"),
        Cursor = new("Cursor", Color.FromArgb(40, 40, 44), Glifo: "\uF158");

    static readonly CultureInfo Pt = new("pt-BR");
    static readonly DateTime T0 = DateTime.Now;                              // exemplos contam a partir da abertura do dock
    public static DateTime Em(double horas) => T0.AddHours(horas);
    public static string Dinheiro(string moeda, double v) => (moeda == "CNY" ? "¥" : "$") + v.ToString("N2", Pt);

    // "2h 14m" até 24 h; depois o dia: "qui 15".
    public static string Quando(DateTime? t)
    {
        if (t is not DateTime d) return null;
        var f = d - DateTime.Now;
        return f.TotalMinutes < 1 ? "agora" : f.TotalHours < 1 ? $"{f.Minutes}m" : f.TotalHours < 24 ? $"{(int)f.TotalHours}h {f.Minutes}m" : d.ToString("ddd d", Pt).Replace(".", "");
    }

    public static void Icone(Ctx c, RectangleF r, IAMarca m) => c.IconeApp(r, m.Cor, m.Glifo, m.Letra, m.Tinta);
    public static void Selo(Ctx c, RectangleF r, string s, float tam) { c.Ret(r, Ctx.Laranja, r.Height / 2); c.Texto(s, r, tam, Color.FromArgb(40, 24, 0), P.Semi); }

    // Linhas alinhadas em colunas (largura medida pelo texto), centradas na altura de a.
    public static void Linhas(Ctx c, RectangleF a, IALinha[] ls, float tam, float h)
    {
        float wr = ls.Max(l => c.Medir(l.Rotulo, tam, P.Semi).Width) + tam * 0.8f, wv = ls.Max(l => c.Medir(l.Valor, tam, P.Negrito).Width) + 1,
            wq = ls.Max(l => c.Medir(Quando(l.Reseta) ?? l.Nota, tam - 1).Width) + 1, xv = a.Right - wv, xq = xv - tam * 0.8f - wq, esp = Math.Min(5, tam * 0.38f);
        for (int i = 0; i < ls.Length; i++)
        {
            var l = ls[i]; float y = a.Y + (a.Height - h * ls.Length) / 2 + i * h;
            c.Texto(l.Rotulo, new RectangleF(a.X, y, wr, h), tam, null, P.Semi, Al.Ini);
            if (l.Frac >= 0 && xq - tam - a.X - wr > 8) c.Barra(new RectangleF(a.X + wr, y + (h - esp) / 2, xq - tam - a.X - wr, esp), l.Frac, Ctx.Verde);
            c.Texto(Quando(l.Reseta) ?? l.Nota, new RectangleF(xq, y, wq, h), tam - 1, c.T.Texto2, h: Al.Fim);
            c.Texto(l.Valor, new RectangleF(xv, y, wv, h), tam, null, P.Negrito, Al.Fim);
        }
    }

    // Tile: ícone grande à esquerda e as linhas; "grande" = uma métrica com número grande (Uso do Claude, Uso do OpenCode).
    public static void Tile(Ctx c, RectangleF r, IAFonte f, bool grande)
    {
        var ic = new RectangleF(r.X + 4, r.Y + 4, 36, 36); Icone(c, ic, f.Marca);
        if (f.Selo != null) Selo(c, new RectangleF(ic.X + 1, ic.Bottom - 8, ic.Width - 2, 11), f.Selo, 7.5f);
        var a = new RectangleF(ic.Right + 9, r.Y, r.Right - ic.Right - 17, r.Height); var ls = f.Linhas;
        if (!grande) { Linhas(c, a, ls, ls.Length > 2 ? 10.5f : 11.5f, ls.Length > 2 ? 12.5f : 14.5f); return; }
        var l = ls[0]; var t = new RectangleF(a.X, r.Y + 3, a.Width, 15);
        c.Texto(l.Rotulo, t, 11.5f, null, P.Semi, Al.Ini);
        c.Texto(Quando(l.Reseta) ?? l.Nota, t, 10.5f, c.T.Texto2, h: Al.Fim);
        c.Texto(l.Valor, new RectangleF(a.X, r.Y + (l.Frac >= 0 ? 16 : 19), a.Width, 20), 16, null, P.Negrito, Al.Ini);
        if (l.Frac >= 0) c.Barra(new RectangleF(a.X, r.Y + 36, a.Width, 4), l.Frac, Ctx.Verde);
    }

    // Card ao clicar: cabeçalho com ícone, nome e selo; as linhas maiores; e um texto explicativo.
    public static SizeF TamCard(int n, int linhasTexto) => new(320, 54 + n * 26 + (linhasTexto > 0 ? 12 + linhasTexto * 16 : 0));
    public static void Card(Ctx c, RectangleF r, IAFonte f, string texto)
    {
        var ic = new RectangleF(r.X, r.Y, 34, 34); Icone(c, ic, f.Marca);
        c.Texto(f.Nome, new RectangleF(ic.Right + 10, r.Y, r.Width - 44, 34), 15, null, P.Semi, Al.Ini);
        if (f.Selo != null) { float w = c.Medir(f.Selo, 11, P.Semi).Width + 16; Selo(c, new RectangleF(r.Right - w, r.Y + 8, w, 18), f.Selo, 11); }
        var b = new RectangleF(r.X, r.Y + 44, r.Width, f.Linhas.Length * 26 + 10); c.Card(b);
        Linhas(c, RectangleF.Inflate(b, -12, -5), f.Linhas, 13, 26);
        c.Paragrafo(texto, new RectangleF(r.X, b.Bottom + 10, r.Width, r.Bottom - b.Bottom - 10), 12);
    }
}

// ===================== Prévia: o desenho pronto, com números de exemplo até existir a conexão =====================
abstract class IAPrevia : Widget, IAFonte
{
    public override string Categoria => Cat.IA;
    public abstract IAMarca Marca { get; }
    public IALinha[] Dados { get; set; }                                       // números reais (null = sem conexão: mostra o Exemplo)
    protected abstract IALinha[] Exemplo { get; }
    protected virtual bool Grande => false;
    protected virtual string Motivo => "";
    public IALinha[] Linhas => Dados ?? Exemplo;
    public string Selo => Dados == null ? "Prévia" : null;
    public override float Largura => Grande ? 150 : 236;
    public override SizeF Painel => IAUi.TamCard(Linhas.Length, Dados != null ? 0 : Motivo == "" ? 3 : 4);
    public override void Desenhar(Ctx c, RectangleF r) => IAUi.Tile(c, r, this, Grande);
    public override void DesenharPainel(Ctx c, RectangleF r) => IAUi.Card(c, r, this, Dados != null ? null :
        $"Prévia: a conexão com o {Marca.Nome} ainda não existe nesta versão. {Motivo}Os números são de exemplo; o desenho já está pronto para os dados reais.");
}

class IAClaude : IAPrevia
{
    public override string Id => "claude";
    public override string Nome => "Uso do Claude";
    public override string Descricao => "Quanto da sessão do Claude já foi usado e quando ela reseta.";
    public override IAMarca Marca => IAUi.Claude;
    protected override bool Grande => true;
    protected override IALinha[] Exemplo { get; } = [IALinha.Pct("Sessão", 0.41f, IAUi.Em(2.24))];
}

class IAClaudePlano : IAPrevia
{
    public override string Id => "claude_plano";
    public override string Nome => "Plano do Claude";
    public override string Descricao => "Sessão, semana e o modelo mais usado no plano do Claude.";
    public override IAMarca Marca => IAUi.Claude;
    public override float Largura => 244;
    protected override IALinha[] Exemplo { get; } = [IALinha.Pct("Sessão", 0.41f, IAUi.Em(2.24)), IALinha.Pct("Semanal", 0.37f, IAUi.Em(101)), new("Opus", -1, null, Ctx.Compacto(31_000_000), "mais usado")];
}

class IAChatGPT : IAPrevia
{
    public override string Id => "chatgpt";
    public override string Nome => "Uso do ChatGPT";
    public override string Descricao => "Janelas de 5 h e semanal do Codex no plano do ChatGPT.";
    public override IAMarca Marca => IAUi.ChatGPT;
    protected override IALinha[] Exemplo { get; } = [IALinha.Pct("Sessão", 0.34f, IAUi.Em(2.5)), IALinha.Pct("Semanal", 0.21f, IAUi.Em(79))];
}

class IAGemini : IAPrevia
{
    public override string Id => "gemini";
    public override string Nome => "Uso do Gemini";
    public override string Descricao => "Cota diária dos modelos Pro e Flash do Gemini.";
    public override IAMarca Marca => IAUi.Gemini;
    protected override IALinha[] Exemplo { get; } = [IALinha.Pct("Pro", 0.18f, IAUi.Em(13.9)), IALinha.Pct("Flash", 0.06f, IAUi.Em(13.9))];
}

class IAGrok : IAPrevia
{
    public override string Id => "grok";
    public override string Nome => "Uso do Grok";
    public override string Descricao => "Créditos do Grok usados no período e quando renovam.";
    public override IAMarca Marca => IAUi.Grok;
    protected override IALinha[] Exemplo { get; } = [IALinha.Pct("Créditos", 0.28f, IAUi.Em(98))];
}

class IAGlm : IAPrevia
{
    public override string Id => "glm";
    public override string Nome => "Uso do GLM";
    public override string Descricao => "Limites do GLM Coding Plan (Z.ai): sessão, semana e MCP.";
    public override IAMarca Marca => IAUi.Glm;
    public override float Largura => 244;
    protected override string Motivo => "O Z.ai não publica uma API oficial para ler os limites do Coding Plan. ";
    protected override IALinha[] Exemplo { get; } = [IALinha.Pct("Sessão", 0.41f, IAUi.Em(2.9)), IALinha.Pct("Semanal", 0.12f, IAUi.Em(123)), IALinha.Pct("MCP", 0.09f, IAUi.Em(480))];
}

class IAOpenCode : IAPrevia
{
    public override string Id => "opencode";
    public override string Nome => "Uso do OpenCode";
    public override string Descricao => "Tokens usados no OpenCode nas últimas 5 horas.";
    public override IAMarca Marca => IAUi.OpenCode;
    protected override bool Grande => true;
    protected override IALinha[] Exemplo { get; } = [new("Sessão", -1, null, Ctx.Compacto(182_400), "últ. 5h")];
}

class IAOpenCodePlano : IAPrevia
{
    public override string Id => "opencode_plano";
    public override string Nome => "Plano do OpenCode";
    public override string Descricao => "Tokens da sessão, da semana e do modelo mais usado no OpenCode.";
    public override IAMarca Marca => IAUi.OpenCode;
    public override float Largura => 244;
    protected override IALinha[] Exemplo { get; } = [new("Sessão", -1, null, "0", "últ. 5h"), new("Semanal", -1, null, Ctx.Compacto(248_400), "últ. 7d"), new("Kimi K2", -1, null, Ctx.Compacto(248_400), "mais usado")];
}

class IACursor : IAPrevia
{
    public override string Id => "cursor";
    public override string Nome => "Uso do Cursor";
    public override string Descricao => "Uso do plano do Cursor: modelos Auto e API.";
    public override IAMarca Marca => IAUi.Cursor;
    protected override IALinha[] Exemplo { get; } = [IALinha.Pct("Auto", 0.39f, IAUi.Em(148)), IALinha.Pct("API", 0.12f, IAUi.Em(148))];
}

// ===================== Saldo DeepSeek (real, com a chave de API do dono) =====================
// GET https://api.deepseek.com/user/balance (Bearer). O gasto de hoje e da semana é a soma das quedas do saldo, guardada neste PC.
class IADeepSeek : ContaWidget, IAFonte
{
    public override string Id => "deepseek";
    public override string Nome => "Saldo DeepSeek";
    public override string Categoria => Cat.IA;
    public override string Descricao => "Saldo da API do DeepSeek e quanto foi gasto hoje e em 7 dias.";
    public override float Largura => 190;
    public override string Servico => "deepseek";
    public override (string k, string rotulo, bool segredo)[] Campos => [("chave", "Chave de API (sk-…)", true)];
    public override string ComoConectar => "https://platform.deepseek.com/api_keys";
    public override string Explicacao => "Cole a chave de API do DeepSeek. Ela fica só neste PC.";
    public IAMarca Marca => IAUi.DeepSeek;
    public string Selo => Conectado ? null : "Exemplo";
    static readonly IALinha[] exemplo = [new("Saldo", -1, null, "$18,42"), new("Hoje", -1, null, "$0,36"), new("7 dias", -1, null, "$2,91")];

    double saldo = -1, hoje, semana; string moeda = "", erro; DateTime proxima, lidoEm; volatile bool ocupado, lido;
    public IALinha[] Linhas => !Conectado ? exemplo : [new("Saldo", -1, null, Fmt(saldo)), new("Hoje", -1, null, Fmt(hoje)), new("7 dias", -1, null, Fmt(semana))];
    string Fmt(double v) => saldo < 0 ? "—" : IAUi.Dinheiro(moeda, v);

    public override void Tick()
    {
        if (lido) { lido = false; Registrar(); }
        if (!Conectado || ocupado || DateTime.Now < proxima) return;
        ocupado = true; proxima = DateTime.Now.AddMinutes(5); var chave = Campo("chave");
        Task.Run(async () =>
        {
            try
            {
                using var q = new HttpRequestMessage(HttpMethod.Get, "https://api.deepseek.com/user/balance");
                q.Headers.Authorization = new("Bearer", chave);
                using var resp = await Net.Http.SendAsync(q);
                if (!resp.IsSuccessStatusCode) { erro = (int)resp.StatusCode == 401 ? "A DeepSeek recusou a chave (401). Confira e conecte de novo." : $"A DeepSeek respondeu {(int)resp.StatusCode}. Tento de novo em 5 min."; return; }
                using var d = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
                var b = d.RootElement.GetProperty("balance_infos")[0]; var t = b.GetProperty("total_balance");      // valores vêm como texto ("110.00")
                moeda = b.GetProperty("currency").GetString();
                saldo = t.ValueKind == JsonValueKind.String ? double.Parse(t.GetString(), CultureInfo.InvariantCulture) : t.GetDouble();
                erro = null; lidoEm = DateTime.Now; lido = true;
            }
            catch { erro = "Não consegui ler o saldo agora. Tento de novo em 5 min."; }
            finally { ocupado = false; }
        });
    }

    // Na thread da interface: soma as quedas do saldo por dia (recargas não contam) e guarda 7 dias.
    void Registrar()
    {
        string Dia(int n) => DateTime.Today.AddDays(-n).ToString("yyyy-MM-dd");
        var g = Ler("gastos", new Dictionary<string, double>()); double ult = Ler("ultimo", -1.0);
        if (Ler("moeda", "") != moeda) { g.Clear(); ult = -1; }
        if (ult >= 0 && saldo < ult) g[Dia(0)] = g.GetValueOrDefault(Dia(0)) + ult - saldo;
        foreach (var k in g.Keys.Where(k => string.CompareOrdinal(k, Dia(6)) < 0).ToList()) g.Remove(k);
        Por("gastos", g); Por("ultimo", saldo); Por("moeda", moeda);
        hoje = g.GetValueOrDefault(Dia(0)); semana = g.Values.Sum();
    }

    public override void Desconectou() { saldo = -1; erro = null; proxima = default; Por("gastos", new Dictionary<string, double>()); Por("ultimo", -1.0); }
    public override SizeF PainelDados => IAUi.TamCard(3, 3);
    public override void DesenharDados(Ctx c, RectangleF r) => IAUi.Card(c, r, this, erro ?? (saldo < 0 ? "Lendo o saldo…" :
        $"Atualizado às {lidoEm:HH:mm}. Hoje e 7 dias somam as quedas do saldo vistas por este PC desde que foi conectado (recargas não contam)."));
    public override void Desenhar(Ctx c, RectangleF r) => IAUi.Tile(c, r, this, false);
}

// ===================== Limites de IA: dois planos num tile só =====================
class IALimites : Widget
{
    public override string Id => "ia_limites";
    public override string Nome => "Limites de IA";
    public override string Categoria => Cat.IA;
    public override string Descricao => "Dois planos de IA num tile só, com quando cada um reseta.";
    public override float Largura => 236;
    public override SizeF Painel => new(320, 202);
    static readonly string[] ids = ["claude", "chatgpt", "gemini", "grok", "deepseek", "glm", "opencode", "cursor"];
    static IAFonte F(string id) => Widget.Achar(id) as IAFonte;
    IAFonte[] Escolhidos => [F(Ler("a", "claude")) ?? F("claude"), F(Ler("b", "chatgpt")) ?? F("chatgpt")];

    public override void Tick() { foreach (var f in Escolhidos) f.Tick(); }       // o DeepSeek atualiza mesmo fora do dock

    // Duas linhas "ícone pequeno + nome | barra | quando | valor"; ponto laranja = número de exemplo.
    static void Duas(Ctx c, RectangleF a, IAFonte[] fs, float tam, float h)
    {
        float s = h - 3;
        for (int i = 0; i < 2; i++)
        {
            var ic = new RectangleF(a.X, a.Y + (a.Height - 2 * h) / 2 + i * h + 1.5f, s, s); IAUi.Icone(c, ic, fs[i].Marca);
            if (fs[i].Selo != null) c.Circulo(new RectangleF(ic.Right - 3.5f, ic.Y - 1.5f, 5, 5), Ctx.Laranja);
        }
        IAUi.Linhas(c, new RectangleF(a.X + s + 6, a.Y, a.Width - s - 6, a.Height), fs.Select(f => f.Linhas[0] with { Rotulo = f.Marca.Nome }).ToArray(), tam, h);
    }
    public override void Desenhar(Ctx c, RectangleF r) => Duas(c, RectangleF.Inflate(r, -8, 0), Escolhidos, 11.5f, 17);

    public override void DesenharPainel(Ctx c, RectangleF r)
    {
        var fs = Escolhidos;
        c.Texto(Nome, r with { Height = 22 }, 15, null, P.Semi, Al.Ini);
        var b = new RectangleF(r.X, r.Y + 30, r.Width, 66); c.Card(b);
        Duas(c, RectangleF.Inflate(b, -12, 0), fs, 13, 26);
        for (int k = 0; k < 2; k++)
        {
            float y = b.Bottom + 12 + k * 32;
            c.Texto(k == 0 ? "Primeiro" : "Segundo", new RectangleF(r.X, y, 64, 26), 12, c.T.Texto2, h: Al.Ini);
            for (int i = 0; i < ids.Length; i++)
            {
                var q = new RectangleF(r.X + 66 + i * 30, y, 26, 26); var f = F(ids[i]);
                if (f.Id == fs[k].Id) c.Borda(RectangleF.Inflate(q, 2, 2), c.T.Destaque, 9, 2);
                if (c.Botao(q, f.Marca.Nome)) Por(k == 0 ? "a" : "b", f.Id);
                IAUi.Icone(c, RectangleF.Inflate(q, -2, -2), f.Marca);
            }
        }
        c.Paragrafo("Ponto laranja: número de exemplo (o widget do serviço ainda não está conectado).", new RectangleF(r.X, b.Bottom + 80, r.Width, 34), 11.5f);
    }
}
