using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

// Login Google de app para computador: o dono cria o próprio cliente OAuth; o dock abre o navegador e recebe o código
// num HttpListener em 127.0.0.1 (porta livre), com PKCE. Só o refresh token fica guardado, cifrado no Cofre.
static class GoogleLogin
{
    static readonly ConcurrentDictionary<string, (string tk, DateTime ate)> acessos = new();   // tk null = o Google recusou o login guardado
    public static string Estado; public static bool Ocupado;
    public static bool Recusado(string chave) => acessos.TryGetValue(chave, out var a) && a.tk == null;
    public static void Sair(string chave) => acessos.TryRemove(chave, out _);
    static string B64(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public static async void Comecar(string id, string segredo, string escopo, string chave)   // chamado na UI; o resto volta para a UI
    {
        Ocupado = true; Estado = "Termine o login no navegador…";
        try { await Entrar(id, segredo, escopo, chave); Estado = null; }
        catch (Exception e) { Estado = e is TimeoutException ? "O tempo do login acabou. Tente de novo." : "Não deu certo: " + e.Message; }
        Ocupado = false;
    }

    static async Task Entrar(string id, string segredo, string escopo, string chave)
    {
        string verif = B64(RandomNumberGenerator.GetBytes(32)), estado = B64(RandomNumberGenerator.GetBytes(16));
        var t = new TcpListener(IPAddress.Loopback, 0); t.Start(); int porta = ((IPEndPoint)t.LocalEndpoint).Port; t.Stop();
        string redir = $"http://127.0.0.1:{porta}/";
        using var http = new HttpListener(); http.Prefixes.Add(redir); http.Start();
        var q = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["client_id"] = id, ["redirect_uri"] = redir, ["response_type"] = "code", ["scope"] = escopo, ["state"] = estado,
            ["code_challenge"] = B64(SHA256.HashData(Encoding.ASCII.GetBytes(verif))), ["code_challenge_method"] = "S256",
        });
        W.Abrir("https://accounts.google.com/o/oauth2/v2/auth?" + await q.ReadAsStringAsync());
        var ctx = await http.GetContextAsync().WaitAsync(TimeSpan.FromMinutes(5));
        var p = ctx.Request.QueryString; bool ok = p["state"] == estado && p["code"] != null;
        var html = Encoding.UTF8.GetBytes("<meta charset=utf-8><body style=\"font:16px 'Segoe UI';padding:40px\">" + (ok ? "Pronto! Pode fechar esta aba e voltar ao dock." : "Login cancelado."));
        ctx.Response.ContentType = "text/html; charset=utf-8"; ctx.Response.OutputStream.Write(html); ctx.Response.Close();
        if (!ok) throw new Exception(p["error"] ?? "login cancelado");
        var r = await Token(new() { ["client_id"] = id, ["client_secret"] = segredo, ["code"] = p["code"], ["code_verifier"] = verif, ["grant_type"] = "authorization_code", ["redirect_uri"] = redir });
        Cofre.Por(chave, r.GetProperty("refresh_token").GetString()); Guardar(chave, r);
    }

    static async Task<JsonElement> Token(Dictionary<string, string> p)
    {
        using var r = await Net.Http.PostAsync("https://oauth2.googleapis.com/token", new FormUrlEncodedContent(p));
        var j = JsonSerializer.Deserialize<JsonElement>(await r.Content.ReadAsStringAsync());
        if (r.IsSuccessStatusCode) return j;
        var e = j.ValueKind == JsonValueKind.Object && j.TryGetProperty("error", out var x) ? x.GetString() : ((int)r.StatusCode).ToString();
        throw new HttpRequestException(e == "invalid_grant" ? e : $"o Google recusou ({e})");
    }
    static void Guardar(string chave, JsonElement r) => acessos[chave] = (r.GetProperty("access_token").GetString(), DateTime.Now.AddSeconds(r.GetProperty("expires_in").GetInt32() - 60));

    // Access token válido; renova com o refresh token quando expira.
    public static async Task<string> Acesso(string id, string segredo, string rt, string chave)
    {
        if (acessos.TryGetValue(chave, out var a) && a.tk != null && a.ate > DateTime.Now) return a.tk;
        try { Guardar(chave, await Token(new() { ["client_id"] = id, ["client_secret"] = segredo, ["grant_type"] = "refresh_token", ["refresh_token"] = rt })); }
        catch (HttpRequestException e) when (e.Message == "invalid_grant") { acessos[chave] = (null, default); throw new HttpRequestException("O login do Google expirou. Entre de novo."); }
        return acessos[chave].tk;
    }
}

// Base dos widgets do Google: ID e segredo do cliente OAuth do dono + login no navegador (um refresh token por widget, com o escopo dele).
abstract class GoogleW : DevW
{
    public override string Servico => "google";
    public override string Categoria => Cat.Online;
    public override (string k, string rotulo, bool segredo)[] Campos => [("id", "ID do cliente OAuth", false), ("segredo", "Chave secreta do cliente", true)];
    public override string ComoConectar => "https://developers.google.com/workspace/guides/create-credentials";
    public override string Explicacao => "Crie um cliente OAuth \"App para computador\" no Google Cloud e cole o ID e a chave secreta.";
    protected abstract string Escopo { get; }
    protected abstract string Api { get; }
    string Chave => "google.token." + Id;
    protected bool Logado => Cofre.Ler(Chave) != "" && !GoogleLogin.Recusado(Chave);
    protected override bool Pronto => Conectado && Logado;
    protected override void Chaves(Dictionary<string, string> k) => k["rt"] = Cofre.Ler(Chave);
    protected Task<string> Acesso() => GoogleLogin.Acesso(K["id"], K["segredo"], K["rt"], Chave);
    public override void Desconectou() { Cofre.Por(Chave, ""); GoogleLogin.Sair(Chave); base.Desconectou(); }
    public override SizeF PainelDados => Logado ? base.PainelDados : new(320, 186);

    public override void DesenharDados(Ctx c, RectangleF r)
    {
        if (Logado) { base.DesenharDados(c, r); return; }
        c.Texto("Entrar com o Google", r with { Height = 22 }, 16, null, P.Semi, Al.Ini);
        c.Paragrafo($"1. No projeto do Google Cloud, ative a {Api} e adicione o seu e-mail como usuário de teste.\n" +
            "2. Clique abaixo: o navegador abre, você autoriza e o Google devolve o login para este PC (127.0.0.1). Só leitura.\n" +
            "No modo de teste, o Google pede o login de novo a cada 7 dias.", new RectangleF(r.X, r.Y + 26, r.Width, 104), 12);
        var b = new RectangleF(r.X, r.Y + 136, 176, 32);
        c.Ret(b, c.T.Destaque, 9);
        if (c.Botao(b, "Abre o login do Google no navegador", 9) && !GoogleLogin.Ocupado) GoogleLogin.Comecar(Campo("id"), Campo("segredo"), Escopo, Chave);
        c.Icone("", new RectangleF(b.X + 10, b.Y, 18, b.Height), 13, Color.White);
        c.Texto("Entrar com o Google", new RectangleF(b.X + 32, b.Y, b.Width - 38, b.Height), 13, Color.White, P.Semi, Al.Ini);
        c.Paragrafo(GoogleLogin.Estado ?? erro, new RectangleF(b.Right + 10, b.Y, r.Right - b.Right - 10, 36), 11.5f);
    }
}

class GoogleGmail : GoogleW
{
    public override string Id => "gmail";
    public override string Nome => "Gmail";
    public override string Descricao => "Não lidos no tile; o card lista a caixa de entrada, os não lidos e os com estrela, e busca.";
    public override float Largura => 154;
    public override SizeF PainelDados => Pronto ? new(360, 340) : base.PainelDados;
    protected override string Escopo => "https://www.googleapis.com/auth/gmail.readonly";
    protected override string Api => "Gmail API";
    protected override Color Cor => Color.FromArgb(24, 132, 255);
    protected override string Glifo => "";
    protected override string Rotulo => Mostra ? $"não lidos · +{hoje:0} hoje" : "não lidos";
    protected override string RotuloPainel => "não lidos na caixa de entrada";
    protected override (string, string)[] Detalhes => [("Chegaram hoje", Num(hoje))];
    protected override bool ComLinha => false;
    protected override int Minutos => 3;
    double hoje;
    protected override void Exemplo() { N = 12; hoje = 4; }
    const string B = "https://gmail.googleapis.com/gmail/v1/users/me/";
    protected override async Task Buscar()
    {
        var a = "Bearer " + await Acesso();
        N = (await DevHttp.Json(B + "labels/INBOX", a)).GetProperty("messagesUnread").GetDouble();
        var q = "in:inbox after:" + new DateTimeOffset(DateTime.Today).ToUnixTimeSeconds();              // segundos: meia-noite no fuso deste PC
        var l = await DevHttp.Json(B + "messages?maxResults=500&q=" + Uri.EscapeDataString(q), a);
        hoje = l.TryGetProperty("messages", out var m) ? m.GetArrayLength() : 0;
        email ??= (await DevHttp.Json(B + "profile", a)).GetProperty("emailAddress").GetString();         // para abrir na conta certa
    }

    // ---- card: abas, busca e a lista (só busca a lista com o card aberto: ao abrir, ao trocar de aba/busca e a cada minuto) ----
    record GmailMsg(string De, string Assunto, DateTime Quando, string Conversa, bool Lido, bool Estrela);
    static readonly string[] abas = ["Entrada", "Não lidos", "Com estrela"], filtros = ["in:inbox", "in:inbox is:unread", "is:starred"];
    GmailMsg[] lista; string pedido, busca = "", email, erroLista; int aba, ver; long lidoEm;
    public override void Desconectou() { lista = null; pedido = email = null; base.Desconectou(); }

    void Recarregar(string q)
    {
        if (q != pedido) lista = null;
        int v = ++ver; pedido = q; lidoEm = Environment.TickCount64;
        Task.Run(async () =>
        {
            try
            {
                var a = "Bearer " + await Acesso();
                var l = await DevHttp.Json(B + "messages?maxResults=7&q=" + Uri.EscapeDataString(q), a);
                GmailMsg[] ms = l.TryGetProperty("messages", out var m) ? await Task.WhenAll(m.EnumerateArray().Select(x => Msg(x.GetProperty("id").GetString(), a))) : [];
                if (v == ver) { lista = ms; erroLista = null; }
            }
            catch (Exception e) { if (v == ver) erroLista = e is HttpRequestException { InnerException: null } ? e.Message : "Sem conexão com o Gmail"; }
        });
    }
    static async Task<GmailMsg> Msg(string id, string a)                    // só remetente, assunto, data e marcadores
    {
        var j = await DevHttp.Json(B + "messages/" + id + "?format=metadata&metadataHeaders=From&metadataHeaders=Subject&fields=threadId,labelIds,internalDate,payload/headers", a);
        var hs = j.GetProperty("payload").GetProperty("headers").EnumerateArray().ToArray();
        string Cab(string n) => hs.Where(h => h.GetProperty("name").GetString().Equals(n, StringComparison.OrdinalIgnoreCase)).Select(h => h.GetProperty("value").GetString()).FirstOrDefault() ?? "";
        var de = Cab("From"); int i = de.IndexOf('<'); de = i > 0 ? de[..i].Trim().Trim('"') : de.Trim('<', '>');   // "Nome" <a@b.com> → Nome
        var lb = j.TryGetProperty("labelIds", out var x) ? x.EnumerateArray().Select(e => e.GetString()).ToArray() : [];
        var t = j.GetProperty("internalDate"); long ms = t.ValueKind == JsonValueKind.String ? long.Parse(t.GetString()) : t.GetInt64();
        return new(de, Cab("Subject"), DateTimeOffset.FromUnixTimeMilliseconds(ms).LocalDateTime, j.GetProperty("threadId").GetString(), !lb.Contains("UNREAD"), lb.Contains("STARRED"));
    }
    static string Hora(DateTime d) => d.Date == DateTime.Today ? d.ToString("HH:mm") : d.Date == DateTime.Today.AddDays(-1) ? "ontem" : d.ToString("dd/MM");
    string Link => "https://mail.google.com/mail/u/" + (email ?? "0") + "/";

    public override void DesenharDados(Ctx c, RectangleF r)
    {
        if (!Pronto) { base.DesenharDados(c, r); return; }
        float w = r.Width / 3; c.Ret(r with { Height = 28 }, Color.FromArgb(22, c.T.Texto), 8);
        for (int i = 0; i < 3; i++)                                          // abas
        {
            var q = new RectangleF(r.X + i * w + 2, r.Y + 2, w - 4, 24);
            if (i == aba) c.Ret(q, Color.FromArgb(48, c.T.Texto), 6); else if (c.Botao(q, null, 6)) aba = i;
            c.Texto(abas[i] + (i == 1 && ok ? " · " + Num(N) : ""), q, 12, i == aba ? c.T.Texto : c.T.Texto2, P.Semi);
        }
        var sb = new RectangleF(r.X, r.Y + 36, r.Width, 30); var lx = new RectangleF(sb.Right - 28, sb.Y + 3, 24, 24);
        bool limpar = busca != "" && c.Clicou(lx);
        var t = c.Entrada(sb, Id + ".busca", "Buscar no Gmail e Enter", out bool enter, busca);
        if (enter) busca = t.Trim();
        if (limpar) busca = "";
        if (busca != "") { if (c.Sobre(lx)) c.Dica = "Limpar a busca"; c.Icone("", lx, 10, c.T.Texto2); }

        var f = filtros[aba] + (busca == "" ? "" : " " + busca);
        if (K.ContainsKey("rt") && (f != pedido || Environment.TickCount64 - lidoEm > 60000)) Recarregar(f);
        float y = r.Y + 74; var l = lista;
        if (l == null || l.Length == 0)
            c.Texto(erroLista ?? (l == null ? "Carregando…" : busca != "" ? "Nada encontrado" : "Nada por aqui"), new RectangleF(r.X, y, r.Width, 60), 12.5f, erroLista != null ? Ctx.Vermelho : c.T.Texto2);
        foreach (var m in l ?? [])
        {
            if (c.Botao(new RectangleF(r.X - 6, y, r.Width + 12, 38), "Abrir no navegador", 8)) W.Abrir(Link + "#all/" + m.Conversa);
            if (!m.Lido) c.Circulo(new RectangleF(r.X, y + 9, 6, 6), Ctx.Azul);
            var h = Hora(m.Quando); float hw = c.Medir(h, 11).Width + 4;
            c.Texto(m.De, new RectangleF(r.X + 12, y + 3, r.Width - 18 - hw, 17), 12.5f, null, m.Lido ? P.Normal : P.Semi, Al.Ini);
            c.Texto(h, new RectangleF(r.Right - hw, y + 3, hw, 17), 11, c.T.Texto2, h: Al.Fim);
            c.Texto(m.Assunto == "" ? "(sem assunto)" : m.Assunto, new RectangleF(r.X + 12, y + 20, r.Width - (m.Estrela ? 30 : 12), 16), 11.5f, c.T.Texto2, h: Al.Ini);
            if (m.Estrela) c.Icone("", new RectangleF(r.Right - 14, y + 20, 14, 16), 10, Ctx.Amarelo);
            y += 38;
        }
        var ab = new RectangleF(r.X - 4, r.Bottom + 4, erro != null ? r.Width - 106 : 100, 22);   // rodapé, ao lado do "Desconectar"
        if (erro == null && c.Botao(ab, null, 6)) W.Abrir(Link);
        c.Texto(erro ?? "Abrir o Gmail", ab with { X = ab.X + 4, Width = ab.Width - 4 }, 11.5f, erro != null ? Ctx.Vermelho : c.T.Destaque, P.Semi, Al.Ini);
    }
}
