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
    bool Logado => Cofre.Ler(Chave) != "" && !GoogleLogin.Recusado(Chave);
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
    public override string Descricao => "Não lidos na caixa de entrada e quantos chegaram hoje.";
    public override float Largura => 154;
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
    protected override async Task Buscar()
    {
        const string b = "https://gmail.googleapis.com/gmail/v1/users/me/"; var a = "Bearer " + await Acesso();
        N = (await DevHttp.Json(b + "labels/INBOX", a)).GetProperty("messagesUnread").GetDouble();
        var q = "in:inbox after:" + new DateTimeOffset(DateTime.Today).ToUnixTimeSeconds();              // segundos: meia-noite no fuso deste PC
        var l = await DevHttp.Json(b + "messages?maxResults=500&q=" + Uri.EscapeDataString(q), a);
        hoje = l.TryGetProperty("messages", out var m) ? m.GetArrayLength() : 0;
    }
}
