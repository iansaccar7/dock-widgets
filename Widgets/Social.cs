using System.Drawing.Drawing2D;
using System.Globalization;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

// Números de um perfil: seguidores/inscritos, o @ e até 3 números extras para o card.
record SocialDados(double N, string Arroba, (string rot, double v)[] Extra);

static class SocialNet
{
    // Faz a chamada e devolve o JSON; erro da API vira Exception com a mensagem do próprio serviço.
    public static async Task<JsonDocument> Json(HttpRequestMessage q)
    {
        using var r = await Net.Http.SendAsync(q);
        var s = await r.Content.ReadAsStringAsync();
        JsonDocument d = null; try { d = JsonDocument.Parse(s); } catch { }
        if (r.IsSuccessStatusCode && d != null) return d;
        var m = d == null ? null : Msg(d.RootElement); d?.Dispose();
        throw new Exception($"Erro {(int)r.StatusCode}" + (m != null ? ": " + m : ""));
    }
    public static string Msg(JsonElement e)
    {
        if (e.ValueKind == JsonValueKind.Array) return e.GetArrayLength() > 0 ? Msg(e[0]) : null;
        if (e.ValueKind != JsonValueKind.Object) return null;
        foreach (var k in new[] { "detail", "error_description", "message", "title" })
            if (e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String) return v.GetString();
        return e.TryGetProperty("error", out var x) || e.TryGetProperty("errors", out x) ? Msg(x) : null;
    }
    public static double Num(JsonElement e, string k) => !e.TryGetProperty(k, out var v) ? 0
        : v.ValueKind == JsonValueKind.String ? double.Parse(v.GetString(), CultureInfo.InvariantCulture) : v.GetDouble();
}

// Base dos perfis: tile com ícone colorido, número grande e o @; card com números extras.
abstract class SocialW : ContaWidget
{
    public override string Categoria => Cat.Social;
    public override float Largura => 140;
    public override string Explicacao => "Suas chaves ficam só neste PC, cifradas pelo Windows.";
    public override SizeF Painel => Conectado ? base.Painel : base.Painel + new SizeF(0, 66);
    public override SizeF PainelDados => new(320, 152);
    public override string Dica => erro ?? Nome;
    protected abstract Color Cor { get; }
    protected virtual string Glifo => null;
    protected virtual string Letra => null;
    protected abstract SocialDados Exemplo { get; }
    protected abstract string Requisito { get; }          // o que o dono precisa ter (aparece no card)
    protected abstract Task<SocialDados> Buscar();
    protected virtual int Minutos => 15;
    protected virtual bool Pronto => Conectado;
    protected SocialDados dados; protected string erro; DateTime prox, quando; int ocupado;

    public override void Tick()
    {
        if (!Pronto || DateTime.Now < prox || Interlocked.Exchange(ref ocupado, 1) == 1) return;
        Task.Run(async () =>
        {
            try { dados = await Buscar(); erro = null; quando = DateTime.Now; prox = quando.AddMinutes(Minutos); }
            catch (Exception e) { erro = e.Message; prox = DateTime.Now.AddMinutes(5); }
            ocupado = 0;
        });
    }
    public override void Desconectou() { dados = null; erro = null; prox = default; }

    public override void Desenhar(Ctx c, RectangleF r)
    {
        var d = Conectado ? dados : Exemplo;
        c.IconeApp(new RectangleF(r.X + 6, r.Y + 6, 32, 32), Cor, Glifo, Letra);
        var t = new RectangleF(r.X + 45, r.Y + 3, r.Width - 49, 23);
        c.Texto(d != null ? Ctx.Compacto(d.N) : "—", t, 18, null, P.Negrito, Al.Ini);
        c.Texto(d?.Arroba ?? (erro != null ? "erro" : Pronto ? "carregando…" : "entre pelo card"), t with { Y = r.Y + 25, Height = 15 }, 11, c.T.Texto2, h: Al.Ini);
    }

    public override void DesenharPainel(Ctx c, RectangleF r)
    {
        if (Conectado) { base.DesenharPainel(c, r); return; }
        base.DesenharPainel(c, r with { Height = r.Height - 66 });
        c.Paragrafo(Requisito, new RectangleF(r.X, r.Bottom - 62, r.Width, 62), 11.5f);
    }

    public override void DesenharDados(Ctx c, RectangleF r)
    {
        var d = dados;
        c.IconeApp(new RectangleF(r.X, r.Y, 56, 56), Cor, Glifo, Letra);
        c.Texto(d != null ? Ctx.Compacto(d.N) : "—", new RectangleF(r.X + 68, r.Y + 2, r.Width - 68, 32), 28, null, P.Negrito, Al.Ini);
        c.Texto(d?.Arroba ?? Nome, new RectangleF(r.X + 68, r.Y + 36, r.Width - 68, 18), 13, c.T.Texto2, h: Al.Ini);
        var ex = d?.Extra ?? []; float w = (r.Width - 6 * (ex.Length - 1)) / Math.Max(1, ex.Length);
        for (int i = 0; i < ex.Length; i++)
        {
            var b = new RectangleF(r.X + i * (w + 6), r.Y + 68, w, 48); c.Card(b);
            c.Texto(Ctx.Compacto(ex[i].v), b with { Y = b.Y + 6, Height = 20 }, 16, null, P.Semi);
            c.Texto(ex[i].rot, b with { Y = b.Y + 28, Height = 14 }, 11, c.T.Texto2);
        }
        c.Paragrafo(erro ?? (d != null ? $"Atualizado às {quando:HH:mm}" : "Carregando…"), new RectangleF(r.X, r.Y + 124, r.Width, 32), 11.5f, erro != null ? Ctx.Vermelho : c.T.Texto2);
    }
}

// X: GET /2/users/by/username com o Bearer Token do app (API paga por uso).
class SocialX : SocialW
{
    public override string Id => "x_perfil";
    public override string Nome => "Perfil no X";
    public override string Descricao => "Seguidores da sua conta no X.";
    public override string Servico => "x";
    public override (string k, string rotulo, bool segredo)[] Campos => [("usuario", "Seu @ no X", false), ("token", "Bearer Token do seu app", true)];
    public override string ComoConectar => "https://docs.x.com/x-api/getting-started/getting-access";
    protected override Color Cor => Color.FromArgb(16, 16, 18);
    protected override string Letra => "X";
    protected override int Minutos => 60;                // o X cobra a leitura do mesmo perfil só 1× por dia (UTC)
    protected override SocialDados Exemplo => new(2400, "@seuperfil", []);
    protected override string Requisito => "Precisa de uma conta de desenvolvedor no X (console.x.com) com créditos: a API é paga por uso (ler um perfil custa cerca de US$ 0,01 e repetir no mesmo dia não cobra de novo). Copie o Bearer Token do seu app.";
    protected override async Task<SocialDados> Buscar()
    {
        using var q = new HttpRequestMessage(HttpMethod.Get, $"https://api.x.com/2/users/by/username/{Uri.EscapeDataString(Campo("usuario").Trim().TrimStart('@'))}?user.fields=public_metrics");
        q.Headers.Authorization = new("Bearer", Campo("token"));
        using var j = await SocialNet.Json(q);
        if (!j.RootElement.TryGetProperty("data", out var d)) throw new Exception(SocialNet.Msg(j.RootElement) ?? "Perfil não encontrado");
        var m = d.GetProperty("public_metrics");
        return new(SocialNet.Num(m, "followers_count"), "@" + d.GetProperty("username").GetString(),
            [("seguindo", SocialNet.Num(m, "following_count")), ("posts", SocialNet.Num(m, m.TryGetProperty("tweet_count", out _) ? "tweet_count" : "post_count")), ("listas", SocialNet.Num(m, "listed_count"))]);
    }
}

// TikTok: Display API (user/info) com Login Kit para Desktop (PKCE, redirect em 127.0.0.1) usando o app do próprio dono.
class SocialTikTok : SocialW
{
    const string Redir = "http://127.0.0.1:53917/callback/";
    public override string Id => "tiktok";
    public override string Nome => "TikTok";
    public override string Descricao => "Seguidores do seu perfil no TikTok.";
    public override string Servico => "tiktok";
    public override (string k, string rotulo, bool segredo)[] Campos => [("client_key", "Client key do seu app", false), ("client_secret", "Client secret do seu app", true)];
    public override string ComoConectar => "https://developers.tiktok.com/doc/login-kit-desktop";
    protected override Color Cor => Color.FromArgb(16, 16, 18);
    protected override string Glifo => "";
    protected override SocialDados Exemplo => new(8900, "@seunome", []);
    protected override string Requisito => "Precisa de um app seu no TikTok for Developers com Login Kit para Desktop e os escopos user.info.basic, user.info.profile e user.info.stats (em sandbox, com a sua conta como usuário de teste). Registre o redirect " + Redir;
    protected override bool Pronto => Conectado && Campo("refresh") != "";
    string acesso, aviso; DateTime expira; int entrando;

    public override void Desconectou() { base.Desconectou(); Cofre.Por("tiktok.refresh", ""); acesso = null; }

    async Task Token(Dictionary<string, string> f)
    {
        f["client_key"] = Campo("client_key"); f["client_secret"] = Campo("client_secret");
        using var q = new HttpRequestMessage(HttpMethod.Post, "https://open.tiktokapis.com/v2/oauth/token/") { Content = new FormUrlEncodedContent(f) };
        using var j = await SocialNet.Json(q); var e = j.RootElement;
        if (!e.TryGetProperty("access_token", out var a)) throw new Exception(SocialNet.Msg(e) ?? "O TikTok recusou o login");
        acesso = a.GetString(); expira = DateTime.Now.AddSeconds(SocialNet.Num(e, "expires_in") - 120);
        Cofre.Por("tiktok.refresh", e.GetProperty("refresh_token").GetString());     // o refresh token muda a cada uso
    }

    protected override async Task<SocialDados> Buscar()
    {
        if (acesso == null || DateTime.Now > expira)
            try { await Token(new() { ["grant_type"] = "refresh_token", ["refresh_token"] = Campo("refresh") }); }
            catch (Exception e) when (e.GetType() == typeof(Exception)) { Cofre.Por("tiktok.refresh", ""); throw; }   // recusado: pede para entrar de novo
        using var q = new HttpRequestMessage(HttpMethod.Get, "https://open.tiktokapis.com/v2/user/info/?fields=username,display_name,follower_count,following_count,likes_count,video_count");
        q.Headers.Authorization = new("Bearer", acesso);
        using var j = await SocialNet.Json(q); var u = j.RootElement.GetProperty("data").GetProperty("user");
        return new(SocialNet.Num(u, "follower_count"), u.TryGetProperty("username", out var n) ? "@" + n.GetString() : u.GetProperty("display_name").GetString(),
            [("seguindo", SocialNet.Num(u, "following_count")), ("curtidas", SocialNet.Num(u, "likes_count")), ("vídeos", SocialNet.Num(u, "video_count"))]);
    }

    // Abre o navegador para o dono autorizar o app dele e recebe o código em 127.0.0.1.
    async Task Entrar()
    {
        try
        {
            var ver = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48)).Replace('+', '-').Replace('/', '_').TrimEnd('=');
            var st = Guid.NewGuid().ToString("N");
            using var l = new HttpListener(); l.Prefixes.Add(Redir); l.Start();
            aviso = "Autorize no navegador que abriu…";
            W.Abrir("https://www.tiktok.com/v2/auth/authorize/?client_key=" + Uri.EscapeDataString(Campo("client_key")) + "&response_type=code&scope=user.info.basic,user.info.profile,user.info.stats&redirect_uri="
                + Uri.EscapeDataString(Redir) + "&state=" + st + "&code_challenge=" + Convert.ToHexStringLower(SHA256.HashData(Encoding.ASCII.GetBytes(ver))) + "&code_challenge_method=S256");
            var x = await l.GetContextAsync().WaitAsync(TimeSpan.FromMinutes(5));
            var (code, s) = (x.Request.QueryString["code"], x.Request.QueryString["state"]);
            x.Response.ContentType = "text/html; charset=utf-8";
            x.Response.OutputStream.Write(Encoding.UTF8.GetBytes("<body style='font:16px Segoe UI;padding:40px'>" + (code != null ? "Pronto! Pode fechar esta aba e voltar ao Dock." : "Login cancelado.")));
            x.Response.Close();
            if (code == null || s != st) throw new Exception(x.Request.QueryString["error_description"] ?? "Login cancelado");
            await Token(new() { ["code"] = code, ["grant_type"] = "authorization_code", ["redirect_uri"] = Redir, ["code_verifier"] = ver });
            aviso = erro = null;
        }
        catch (Exception e) { aviso = e is TimeoutException ? "O tempo para entrar acabou" : e.Message; }
        entrando = 0;
    }

    public override void DesenharDados(Ctx c, RectangleF r)
    {
        if (Pronto) { base.DesenharDados(c, r); return; }
        c.IconeApp(new RectangleF(r.X, r.Y, 56, 56), Cor, Glifo);
        c.Texto("Falta entrar no TikTok", new RectangleF(r.X + 68, r.Y + 2, r.Width - 68, 22), 16, null, P.Semi, Al.Ini);
        c.Paragrafo("Abre o navegador para você autorizar o seu app. O redirect " + Redir + " precisa estar no Login Kit.", new RectangleF(r.X + 68, r.Y + 26, r.Width - 68, 48), 11.5f);
        var b = new RectangleF(r.X, r.Y + 82, 180, 32);
        c.Ret(b, c.T.Destaque, 9);
        if (c.Botao(b, null, 9) && Interlocked.Exchange(ref entrando, 1) == 0) Task.Run(Entrar);
        c.Texto(entrando == 1 ? "Aguardando…" : "Entrar com o TikTok", b, 13, Color.White, P.Semi);
        c.Paragrafo(aviso ?? erro, new RectangleF(r.X, r.Y + 122, r.Width, 32), 11.5f, aviso == null && erro != null ? Ctx.Vermelho : c.T.Texto2);
    }
}

// YouTube: Data API v3 channels.list (1 unidade de cota) com a chave de API do dono.
class SocialYouTube : SocialW
{
    public override string Id => "youtube";
    public override string Nome => "YouTube";
    public override string Descricao => "Inscritos do seu canal no YouTube.";
    public override string Servico => "youtube";
    public override (string k, string rotulo, bool segredo)[] Campos => [("canal", "@ ou ID do canal (UC…)", false), ("chave", "Chave de API (YouTube Data API v3)", true)];
    public override string ComoConectar => "https://developers.google.com/youtube/v3/getting-started";
    protected override Color Cor => Color.FromArgb(235, 30, 30);
    protected override string Glifo => "";
    protected override SocialDados Exemplo => new(12400, "@seucanal", []);
    protected override string Requisito => "Crie um projeto no Google Cloud, ative a YouTube Data API v3 e gere uma chave de API (grátis: 10 mil unidades por dia e cada leitura gasta 1). O YouTube arredonda os inscritos para 3 dígitos.";
    protected override async Task<SocialDados> Buscar()
    {
        var c = Campo("canal").Trim().TrimEnd('/'); c = c[(c.LastIndexOf('/') + 1)..];           // aceita o link do canal também
        using var q = new HttpRequestMessage(HttpMethod.Get, "https://www.googleapis.com/youtube/v3/channels?part=snippet,statistics&" + (c.StartsWith("UC") && c.Length == 24 ? "id=" : "forHandle=") + Uri.EscapeDataString(c));
        q.Headers.Add("x-goog-api-key", Campo("chave"));
        using var j = await SocialNet.Json(q);
        if (!j.RootElement.TryGetProperty("items", out var it) || it.GetArrayLength() == 0) throw new Exception("Canal não encontrado");
        var (s, sn) = (it[0].GetProperty("statistics"), it[0].GetProperty("snippet"));
        return new(SocialNet.Num(s, "subscriberCount"), sn.TryGetProperty("customUrl", out var u) ? u.GetString() : sn.GetProperty("title").GetString(),
            [("visualizações", SocialNet.Num(s, "viewCount")), ("vídeos", SocialNet.Num(s, "videoCount"))]);
    }
}

// Instagram: API do Instagram com login do Instagram (conta profissional); token de 60 dias renovado toda semana.
class SocialInstagram : SocialW
{
    public override string Id => "instagram";
    public override string Nome => "Instagram";
    public override string Descricao => "Seguidores da sua conta profissional no Instagram.";
    public override string Servico => "instagram";
    public override (string k, string rotulo, bool segredo)[] Campos => [("token", "Token de acesso do Instagram", true)];
    public override string ComoConectar => "https://developers.facebook.com/docs/instagram-platform/instagram-api-with-instagram-login/get-started";
    protected override Color Cor => Color.FromArgb(214, 41, 118);
    protected override string Glifo => "";
    protected override SocialDados Exemplo => new(21700, "@seuestudio", []);
    protected override string Requisito => "Precisa de conta profissional (Empresa ou Criador de conteúdo) e de um app do tipo Empresa na Meta com a API do Instagram (login do Instagram). Gere o token no painel do app: vale 60 dias e o widget renova sozinho.";
    public override void Desconectou() { base.Desconectou(); Por("renovado", 0L); }
    static string Url(string s) => s + Uri.EscapeDataString(Cofre.Ler("instagram.token"));
    protected override async Task<SocialDados> Buscar()
    {
        long agora = DateTimeOffset.UtcNow.ToUnixTimeSeconds(), ult = Ler("renovado", 0L);
        if (ult == 0) Por("renovado", agora);
        else if (agora - ult > 7 * 86400)
            try
            {
                using var r = await SocialNet.Json(new(HttpMethod.Get, Url("https://graph.instagram.com/refresh_access_token?grant_type=ig_refresh_token&access_token=")));
                Cofre.Por("instagram.token", r.RootElement.GetProperty("access_token").GetString()); Por("renovado", agora);
            }
            catch { }
        using var j = await SocialNet.Json(new(HttpMethod.Get, Url("https://graph.instagram.com/me?fields=username,followers_count,follows_count,media_count&access_token=")));
        var e = j.RootElement;
        return new(SocialNet.Num(e, "followers_count"), "@" + e.GetProperty("username").GetString(),
            [("seguindo", SocialNet.Num(e, "follows_count")), ("publicações", SocialNet.Num(e, "media_count"))]);
    }
}

// ===================== Galeria de papéis de parede (sem conta) =====================
[ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface ISocialMiniatura { [PreserveSig] int GetImage(Size tam, int flags, out nint hbmp); }   // IShellItemImageFactory

class SocialImg { public string Nome, Arq, Url; public Bitmap Mini; }

class SocialPapeis : Widget
{
    [DllImport("shell32", CharSet = CharSet.Unicode, PreserveSig = false)] static extern void SHCreateItemFromParsingName(string p, nint bc, [MarshalAs(UnmanagedType.LPStruct)] Guid iid, out ISocialMiniatura i);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern bool SystemParametersInfo(int a, int p, StringBuilder s, int f);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern bool SystemParametersInfo(int a, int p, string s, int f);
    [DllImport("ole32")] static extern int CoInitializeEx(nint r, int m);

    public override string Id => "papeis_de_parede";
    public override string Nome => "Galeria de papéis de parede";
    public override string Categoria => Cat.Online;
    public override string Descricao => "Imagens do dia do Bing e da sua pasta Imagens: um clique vira papel de parede, ou troca sozinho todo dia ou toda semana.";
    public override float Largura => 44;
    public override SizeF Painel => new(360, 354);
    SocialImg[] bing = [], minhas = []; Bitmap atual, sugerida; string atualArq, status; int pag, ocupado; DateTime prox;
    int Dias => Ler("auto", 0);                                                // troca sozinho: 0 nunca, 1 todo dia, 7 toda semana
    int Fonte => Ler("fonte", 0);                                              // 0 todas, 1 só Bing, 2 só suas imagens

    public override void Tick()
    {
        if (Dias > 0 && ocupado == 0 && DateTime.Today >= new DateTime(Ler("ultima", 0L)).Date.AddDays(Dias)) Trocar();   // só quando chega a hora
        if (DateTime.Now < prox || Interlocked.Exchange(ref ocupado, 1) == 1) return;
        prox = DateTime.Now.AddMinutes(30);
        Task.Run(async () => { try { await Carregar(); } catch { } ocupado = 0; });
    }

    async Task Carregar()
    {
        CoInitializeEx(0, 0);                                                    // o shell precisa de COM fora da thread da interface
        var sb = new StringBuilder(260); SystemParametersInfo(0x73, 260, sb, 0);   // SPI_GETDESKWALLPAPER
        var arq = atualArq = sb.ToString();
        if (!File.Exists(arq))                                                   // o original sumiu: usa a cópia que o Windows guarda
        {
            var t = Environment.ExpandEnvironmentVariables(@"%AppData%\Microsoft\Windows\Themes\TranscodedWallpaper");
            arq = Path.Combine(Directory.CreateDirectory(Cfg.Arquivo("papeis")).FullName, "atual.jpg");
            if (File.Exists(t) && File.GetLastWriteTimeUtc(t) != File.GetLastWriteTimeUtc(arq)) File.Copy(t, arq, true);
        }
        atual = Mini(arq, 80, 80) ?? atual;
        try
        {
            using var j = JsonDocument.Parse(await Net.Http.GetStringAsync("https://www.bing.com/HPImageArchive.aspx?format=js&idx=0&n=8&mkt=pt-BR"));
            var velhas = bing.ToDictionary(i => i.Url); var l = new List<SocialImg>();
            foreach (var e in j.RootElement.GetProperty("images").EnumerateArray())
            {
                var url = "https://www.bing.com" + e.GetProperty("urlbase").GetString();
                l.Add(velhas.GetValueOrDefault(url) ?? new SocialImg
                {
                    Nome = e.GetProperty("title").GetString() + " — " + e.GetProperty("copyright").GetString(), Url = url,
                    Arq = Path.Combine(Cfg.Arquivo("papeis"), url[(url.IndexOf("id=") + 3)..] + ".jpg"), Mini = await Baixar(url + "_400x240.jpg"),
                });
            }
            bing = l.ToArray();
            if (bing.Length > 0 && bing[0].Mini != null) sugerida ??= Reduzir(bing[0].Mini, 80, 80);
        }
        catch { prox = DateTime.Now.AddMinutes(2); }
        try
        {
            string[] ext = [".jpg", ".jpeg", ".png", ".bmp"]; var velhas = minhas.ToDictionary(i => i.Arq);
            minhas = new DirectoryInfo(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures))
                .EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 2 })
                .Where(f => ext.Contains(f.Extension.ToLowerInvariant())).OrderByDescending(f => f.LastWriteTime).Take(24)
                .Select(f => velhas.GetValueOrDefault(f.FullName) ?? new SocialImg { Nome = f.Name, Arq = f.FullName, Mini = Mini(f.FullName, 128, 80) }).ToArray();
        }
        catch { }
    }

    // Miniatura pelo cache de miniaturas do Windows (não decodifica a foto inteira).
    static Bitmap Mini(string arq, int w, int h)
    {
        if (!File.Exists(arq)) return null;
        ISocialMiniatura f = null;
        try
        {
            SHCreateItemFromParsingName(arq, 0, typeof(ISocialMiniatura).GUID, out f);
            if (f.GetImage(new Size(w * 2, h * 2), 0x8, out var hb) != 0) return null;  // SIIGBF_THUMBNAILONLY
            using var o = Image.FromHbitmap(hb); W.DeleteObject(hb);
            return Reduzir(o, w, h);
        }
        catch { return null; }
        finally { if (f != null) Marshal.ReleaseComObject(f); }
    }
    static async Task<Bitmap> Baixar(string url)
    {
        try { using var s = new MemoryStream(await Net.Http.GetByteArrayAsync(url)); using var o = Image.FromStream(s); return Reduzir(o, 128, 80); } catch { return null; }
    }
    static Bitmap Reduzir(Image o, int w, int h)                                 // recorta para preencher w×h
    {
        var b = new Bitmap(w, h); using var g = Graphics.FromImage(b);
        g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        float s = Math.Max((float)w / o.Width, (float)h / o.Height);
        g.DrawImage(o, (w - o.Width * s) / 2, (h - o.Height * s) / 2, o.Width * s, o.Height * s);
        return b;
    }

    // Sorteia outra imagem da fonte escolhida (no Bing, a do dia primeiro); espera as listas carregarem.
    void Trocar()
    {
        var l = (Fonte switch { 1 => bing, 2 => minhas, _ => [.. bing, .. minhas] }).Where(i => !string.Equals(i.Arq, atualArq, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (l.Length == 0) return;
        Por("ultima", DateTime.Now.Ticks);
        Definir(Fonte == 1 && l.Contains(bing[0]) ? bing[0] : l[Random.Shared.Next(l.Length)]);
    }

    void Definir(SocialImg i)
    {
        status = "Aplicando…";
        Task.Run(async () =>
        {
            try
            {
                if (i.Url != null && !File.Exists(i.Arq))                         // do Bing: baixa em 4K para %AppData%\Dock\papeis
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(i.Arq));
                    using (var s = await Net.Http.GetStreamAsync(i.Url + "_UHD.jpg")) using (var f = File.Create(i.Arq + ".tmp")) await s.CopyToAsync(f);
                    File.Move(i.Arq + ".tmp", i.Arq, true);
                }
                status = SystemParametersInfo(0x14, 0, i.Arq, 3) ? "Papel de parede definido" : "O Windows recusou a imagem";   // SPI_SETDESKWALLPAPER
                prox = default;                                                   // atualiza a miniatura do tile
            }
            catch { status = "Não deu para baixar a imagem"; }
        });
    }

    public override void Desenhar(Ctx c, RectangleF r)
    {
        var q = RectangleF.Inflate(r, -3, -3); var m = atual ?? sugerida;
        if (m == null) { c.IconeApp(q, Ctx.Azul, ""); return; }
        c.Imagem(m, q, 9); c.Borda(q, Color.FromArgb(50, 255, 255, 255), 9);
    }

    public override void DesenharPainel(Ctx c, RectangleF r)
    {
        c.Texto("Papéis de parede", r with { Height = 22 }, 15, null, P.Semi, Al.Ini);
        var cfg = new RectangleF(r.Right - 28, r.Y - 2, 28, 26);
        if (c.Botao(cfg, "Configurações do plano de fundo", 7)) W.Abrir("ms-settings:personalization-background");
        c.Icone("", cfg, 14, c.T.Texto2);
        string dica = null;
        Grade(c, bing, 0, new RectangleF(r.X, r.Y + 28, r.Width, 134), "Imagem do dia · Bing", "Sem conexão com o Bing", ref dica);
        var g = new RectangleF(r.X, r.Y + 168, r.Width, 134); int n = Math.Max(1, (minhas.Length + 7) / 8);
        pag = Math.Clamp(pag - Math.Sign(c.Roda(g)), 0, n - 1);
        if (n > 1)
        {
            var a = new RectangleF(r.Right - 66, g.Y - 3, 20, 20); var p = new RectangleF(r.Right - 20, g.Y - 3, 20, 20);
            if (c.Botao(a, null, 6)) pag = Math.Max(0, pag - 1);
            if (c.Botao(p, null, 6)) pag = Math.Min(n - 1, pag + 1);
            c.Icone("", a, 10, c.T.Texto2); c.Icone("", p, 10, c.T.Texto2);
            c.Texto($"{pag + 1}/{n}", new RectangleF(a.Right, a.Y, p.X - a.Right, 20), 11, c.T.Texto2);
        }
        Grade(c, minhas, pag * 8, g, "Suas imagens", "Nenhuma imagem na pasta Imagens", ref dica);

        float x = r.X, y = g.Bottom + 6;                                         // troca sozinho: nunca / todo dia / toda semana, de onde
        c.Icone("", new RectangleF(x, y, 18, 26), 12, c.T.Texto2); x += 22;
        if (c.Sobre(new RectangleF(r.X, y, 18, 26))) dica = "Trocar o papel de parede sozinho";
        foreach (var (s, d) in new[] { ("Nunca", 0), ("Todo dia", 1), ("Toda semana", 7) })
        {
            var q = new RectangleF(x, y, c.Medir(s, 11.5f, P.Semi).Width + 18, 26); x = q.Right + 4; bool sel = Dias == d;
            c.Ret(q, sel ? c.T.Destaque : Color.FromArgb(22, c.T.Texto), 13);
            if (!sel && c.Botao(q, null, 13)) { Por("auto", d); Por("ultima", DateTime.Now.Ticks); }   // a primeira troca é no próximo dia/semana
            c.Texto(s, q, 11.5f, sel ? c.SobreDestaque : c.T.Texto, P.Semi);
        }
        var f = new RectangleF(x + 4, y, r.Right - x - 4, 26); c.Ret(f, Color.FromArgb(22, c.T.Texto), 13);
        if (c.Botao(f, null, 13)) Por("fonte", (Fonte + 1) % 3);
        if (c.Sobre(f)) dica = "De onde vêm as imagens (clique para trocar)";
        c.Texto(Fonte switch { 1 => "Só do Bing", 2 => "Só suas imagens", _ => "Todas as fontes" }, f, 11.5f, Dias == 0 ? c.T.Texto2 : c.T.Texto, P.Semi);
        c.Texto(dica ?? status ?? "Clique numa imagem para usar como papel de parede", new RectangleF(r.X, r.Bottom - 16, r.Width, 16), 11.5f, c.T.Texto2, h: Al.Ini);
    }

    void Grade(Ctx c, SocialImg[] l, int ini, RectangleF r, string titulo, string vazio, ref string dica)
    {
        c.Texto(titulo, r with { Height = 16 }, 11.5f, c.T.Texto2, P.Semi, Al.Ini);
        if (l.Length == 0) { c.Texto(vazio, new RectangleF(r.X, r.Y + 20, r.Width, r.Height - 20), 12, c.T.Texto2); return; }
        float w = (r.Width - 18) / 4, h = w / 1.6f;
        for (int i = 0; i < 8 && ini + i < l.Length; i++)
        {
            var it = l[ini + i]; var q = new RectangleF(r.X + i % 4 * (w + 6), r.Y + 20 + i / 4 * (h + 6), w, h);
            if (it.Mini != null) c.Imagem(it.Mini, q, 7); else c.Ret(q, Color.FromArgb(30, c.T.Texto), 7);
            if (string.Equals(it.Arq, atualArq, StringComparison.OrdinalIgnoreCase)) c.Borda(q, c.T.Destaque, 7, 2);
            if (c.Sobre(q)) { c.Borda(q, Color.FromArgb(220, 255, 255, 255), 7, 1.5f); dica = it.Nome; }
            if (c.Clicou(q)) Definir(it);
        }
    }
}
