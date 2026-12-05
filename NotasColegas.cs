using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

// ===================== Notas com colegas, v2 (fase 4): fila gravada e ntfy.sh =====================
// Mensagens de mão única, guardadas em %AppData%\Dock\notas-fila.json até chegarem. Pela rede quando o outro está nela;
// senão pelo ntfy.sh, cifradas com a chave do par. Contrato no docs/notas-compartilhadas-v1.md da Ilha, seção "v2".
static class NotasColegas
{
    public record Pedido(string Id, string De, string Titulo, DateTime Expira, bool Aceito = false);
    record Envio(string Para, string Titulo, string Texto, DateTime Expira);
    class Carta { public string Chave, Para, T, Id, Linha; public DateTime Expira; public DateTime? Ntfy, Rede; public bool Repetida; }
    class Fila
    {
        public Dictionary<string, Envio> Envios = new();
        public List<Pedido> Pedidos = new();
        public List<Carta> Saida = new();
        public Dictionary<string, DateTime> Vistas = new();                       // de|t|id|i → expira
        public Dictionary<string, Dictionary<string, string>> Partes = new();      // id → "n" e as partes que já chegaram
        public string Cursor;                                                      // último id lido no ntfy.sh
        public DateTime? NtfyParadoAte;
    }

    public static List<Pedido> Pedidos { get { lock (trava) return [.. fila.Pedidos]; } }
    public static volatile string Aviso = "";
    public static Action Mudou, MostrarJanela;              // chamados fora da thread da janela
    public static Action<string> Receber;                   // nota recebida: entra no widget Notas
    public static bool UsarNtfy => Cfg.Ler("notas.ntfy", true);

    static readonly object trava = new();
    static readonly JsonSerializerOptions opcoes = new() { IncludeFields = true };
    // Acento e símbolo sem \uXXXX e "+" do base64 sem \u002B: a mensagem fica menor e a nota cabe em menos partes.
    static readonly JsonSerializerOptions json = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    static readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(20) };
    static readonly HashSet<string> andando = new();
    static Fila fila = new();
    static string meuId;
    static bool lendo;
    static System.Threading.Timer timerEntregar, timerLer;
    const int MaxLinha = 256 * 1024, LimiteNtfy = 20_000, TamanhoParte = 2600;

    public static void Iniciar(string id)
    {
        meuId = id;
        try { fila = JsonSerializer.Deserialize<Fila>(File.ReadAllText(Cfg.Arquivo("notas-fila.json")), opcoes) ?? new(); } catch { fila = new(); }
        timerEntregar = new System.Threading.Timer(_ => Entregar(), null, TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(20));
        timerLer = new System.Threading.Timer(_ => _ = LerNtfy(), null, TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(30));
    }

    static void Gravar() { try { File.WriteAllText(Cfg.Arquivo("notas-fila.json"), JsonSerializer.Serialize(fila, opcoes)); } catch { } }

    public static string Nome(string id) =>
        Colegas.Online.FirstOrDefault(k => k.Id == id)?.Nome ?? Pareamento.Pares.FirstOrDefault(p => p.Id == id)?.Nome ?? "Alguém";

    static string Ip(string id) => Colegas.Online.FirstOrDefault(k => k.Id == id)?.Ip;
    static Par ParDe(string id) => Pareamento.Pares.FirstOrDefault(p => p.Id == id);

    // ---- quem manda ----
    public static void Enviar(string texto, string titulo, Par par)
    {
        string quem = Nome(par.Id), id = Guid.NewGuid().ToString("N")[..16];
        titulo = new string((titulo ?? "").Trim().Where(ch => !char.IsControl(ch)).Take(60).ToArray());
        var expira = DateTime.UtcNow.AddDays(1);
        if (string.IsNullOrWhiteSpace(texto)) { Avisar("Escreva a nota antes de enviar."); return; }
        if (Encoding.UTF8.GetByteCount(JsonSerializer.Serialize(texto, json)) > 150_000) { Avisar("A nota é grande demais para enviar."); return; }
        lock (trava) { fila.Envios[id] = new(par.Id, titulo, texto, expira); Gravar(); }
        Postar("pedido", id, expira, new() { ["titulo"] = titulo }, par);
        Avisar(Ip(par.Id) != null || !UsarNtfy ? $"Pedido enviado para {quem}. A nota vai quando {quem} aceitar."
                                               : $"{quem} não está na rede: o pedido vai pela internet. A nota vai quando {quem} aceitar.");
    }

    // ---- quem recebe ----
    public static void Responder(Pedido p, bool aceitar)
    {
        var par = ParDe(p.De);
        if (par == null || p.Expira <= DateTime.UtcNow)
        {
            lock (trava) { fila.Pedidos.RemoveAll(x => x.Id == p.Id); Gravar(); }
            Avisar($"A nota de {Nome(p.De)} expirou antes de chegar."); return;
        }
        Postar(aceitar ? "aceito" : "recusado", p.Id, p.Expira, new(), par);
        lock (trava)
        {
            var i = fila.Pedidos.FindIndex(x => x.Id == p.Id);
            if (aceitar && i >= 0) fila.Pedidos[i] = fila.Pedidos[i] with { Aceito = true }; else fila.Pedidos.RemoveAll(x => x.Id == p.Id);
            Gravar();
        }
        Avisar(aceitar ? $"Aceita. A nota chega quando {Nome(p.De)} mandar." : "");
    }

    // Primeira linha de uma conexão da rede que não é pareamento.
    public static async Task Chegou(StreamReader r, StreamWriter w, string linha)
    {
        int v = 0;
        try { v = JsonDocument.Parse(linha).RootElement.GetProperty("v").GetInt32(); } catch { }
        if (v != 2) { await Mandar(w, new { v = 2, t = "velho" }); return; }
        await Mandar(w, new { v = 2, t = ReceberLinha(linha) ? "ok" : "recusada" });
    }

    // Trata uma mensagem, venha da rede ou do ntfy. True se é válida (nova ou repetida).
    static bool ReceberLinha(string linha)
    {
        if (Abrir(linha) is not { } a) return false;
        var corpo = a.corpo; var par = a.par;
        string t = Str(corpo, "t"), id = Str(corpo, "id"), quem = Nome(par.Id);
        if (!DateTime.TryParse(Str(corpo, "expira"), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var expira)
            || expira <= DateTime.UtcNow) return false;
        int? i = corpo.TryGetProperty("i", out var vi) && vi.ValueKind == JsonValueKind.Number ? vi.GetInt32() : null;
        var chave = string.Join("|", par.Id, t, id, i?.ToString() ?? "");
        lock (trava)
        {
            if (fila.Vistas.ContainsKey(chave)) return true;
            fila.Vistas[chave] = expira;
            switch (t)
            {
                case "pedido":
                    if (fila.Pedidos.Any(p => p.Id == id)) break;
                    var titulo = new string(Str(corpo, "titulo").Where(ch => !char.IsControl(ch)).Take(60).ToArray());
                    fila.Pedidos.Add(new Pedido(id, par.Id, titulo, expira));
                    Notificar($"{quem} quer te enviar uma nota", titulo);
                    break;
                case "aceito":
                    if (!fila.Envios.TryGetValue(id, out var e) || e.Para != par.Id) break;
                    Tirar(par.Id, "pedido", id);
                    Postar("nota", id, e.Expira, new() { ["texto"] = e.Texto, ["criada"] = Iso(DateTime.UtcNow) }, par);
                    break;
                case "recusado":
                    if (!fila.Envios.TryGetValue(id, out var r) || r.Para != par.Id) break;
                    fila.Envios.Remove(id); Tirar(par.Id, "pedido", id);
                    Notificar($"{quem} recusou a sua nota", r.Titulo);
                    break;
                case "nota":
                    if (!corpo.TryGetProperty("texto", out var tx) || tx.ValueKind != JsonValueKind.String) return false;
                    GuardarNota(id, tx.GetString(), par);
                    break;
                case "parte":
                    if (i is not int k || !corpo.TryGetProperty("n", out var vn) || vn.ValueKind != JsonValueKind.Number) return false;
                    int n = vn.GetInt32(); var texto = Str(corpo, "texto");
                    if (n <= 0 || n > 64 || k < 0 || k >= n) return false;
                    if (!fila.Partes.TryGetValue(id, out var p)) fila.Partes[id] = p = new() { ["n"] = n.ToString() };
                    p[k.ToString()] = texto;
                    if (Enumerable.Range(0, n).All(x => p.ContainsKey(x.ToString())))
                    {
                        fila.Partes.Remove(id);
                        GuardarNota(id, string.Concat(Enumerable.Range(0, n).Select(x => p[x.ToString()])), par);
                    }
                    break;
                case "recebida":
                    if (!fila.Envios.TryGetValue(id, out var ok) || ok.Para != par.Id) break;
                    fila.Envios.Remove(id); Tirar(par.Id, "nota", id);
                    Notificar($"{quem} aceitou a sua nota", ok.Titulo);
                    break;
                default:
                    return false;
            }
            Gravar();
        }
        Mudou?.Invoke();
        return true;
    }

    static void GuardarNota(string id, string texto, Par par)
    {
        var p = fila.Pedidos.FirstOrDefault(x => x.Id == id && x.De == par.Id);
        if (p == null) return;
        fila.Pedidos.RemoveAll(x => x.Id == id);
        Tirar(par.Id, "aceito", id);
        Receber?.Invoke(texto);
        Postar("recebida", id, p.Expira, new(), par);
        Notificar($"Nota de {Nome(par.Id)} recebida", p.Titulo);
    }

    // ---- fila de saída ----
    static void Postar(string t, string id, DateTime expira, Dictionary<string, object> campos, Par par)
    {
        campos["t"] = t; campos["id"] = id; campos["expira"] = Iso(expira);
        var linha = JsonSerializer.Serialize(Selar(campos, par), json);
        var chave = $"{par.Id}|{t}|{id}";
        lock (trava)
        {
            fila.Saida.RemoveAll(c => c.Chave == chave);
            fila.Saida.Add(new Carta { Chave = chave, Para = par.Id, T = t, Id = id, Linha = linha, Expira = expira });
            Gravar();
        }
        Task.Run(Entregar);
    }

    static void Tirar(string para, string t, string id) { lock (trava) fila.Saida.RemoveAll(c => c.Chave == $"{para}|{t}|{id}"); }

    // Vence o que passou do prazo e tenta mandar o resto: pela rede se o outro estiver nela; se não, pelo ntfy.sh.
    static void Entregar()
    {
        var agora = DateTime.UtcNow; List<Carta> cartas;
        lock (trava)
        {
            foreach (var (id, e) in fila.Envios.Where(x => x.Value.Expira <= agora).ToList())
            { fila.Envios.Remove(id); Notificar($"Sua nota para {Nome(e.Para)} expirou", e.Titulo); }
            fila.Pedidos.RemoveAll(p => p.Expira <= agora);
            fila.Saida.RemoveAll(c => c.Expira <= agora);
            foreach (var k in fila.Vistas.Where(x => x.Value <= agora).Select(x => x.Key).ToList()) fila.Vistas.Remove(k);
            foreach (var k in fila.Partes.Keys.Where(id => !fila.Pedidos.Any(p => p.Id == id)).ToList()) fila.Partes.Remove(k);
            Gravar();
            cartas = fila.Saida.Where(c => !andando.Contains(c.Chave)).ToList();
        }
        foreach (var c in cartas)
        {
            var ip = Ip(c.Para);
            if (ip != null && (c.Rede == null || (agora - c.Rede.Value).TotalSeconds > 20)) _ = PelaRede(c, ip);
            else if (ip == null) _ = Publicar(c);
        }
    }

    static async Task PelaRede(Carta c, string ip)
    {
        lock (trava) { if (!andando.Add(c.Chave)) return; c.Rede = DateTime.UtcNow; }
        string t = null;
        try
        {
            using var cli = new TcpClient();
            using var prazo = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            await cli.ConnectAsync(IPAddress.Parse(ip), 47801, prazo.Token);
            var r = new StreamReader(cli.GetStream(), Encoding.UTF8); var w = Pareamento.Escritor(cli);
            await w.WriteLineAsync(c.Linha);
            t = Tipo(await Pareamento.LerLinha(r, 4096, prazo.Token));
        }
        catch { }
        lock (trava) andando.Remove(c.Chave);
        if (t is "ok" or "recusada") { lock (trava) { fila.Saida.RemoveAll(x => x.Chave == c.Chave); Gravar(); } }
        else if (t == "velho") Avisar($"{Nome(c.Para)} precisa atualizar o app para receber notas.");
        else await Publicar(c);   // a rede falhou: vai pela internet
    }

    // Publica no ntfy.sh. O texto vai em partes de até 2600 bytes já escritos em JSON; acima de 20 KB, só pela rede.
    static async Task Publicar(Carta c)
    {
        var agora = DateTime.UtcNow; var par = ParDe(c.Para); var linhas = new List<string> { c.Linha };
        lock (trava)
        {
            if (!UsarNtfy || par == null || andando.Contains(c.Chave) || (fila.NtfyParadoAte is { } ate && agora <= ate)) return;
            if (c.Ntfy is { } quando && (!(c.T is "pedido" or "aceito") || c.Repetida || (agora - quando).TotalHours <= 12)) return;
            if (c.T == "nota")
            {
                if (!fila.Envios.TryGetValue(c.Id, out var e)) return;
                if (Encoding.UTF8.GetByteCount(e.Texto) > LimiteNtfy) { Avisar($"A nota é grande para ir pela internet: vai quando {Nome(c.Para)} estiver na rede."); return; }
                var partes = Partir(e.Texto);
                linhas = partes.Select((p, i) => JsonSerializer.Serialize(Selar(new()
                { ["t"] = "parte", ["id"] = c.Id, ["expira"] = Iso(e.Expira), ["i"] = i, ["n"] = partes.Count, ["texto"] = p }, par), json)).ToList();
            }
            if (linhas.Any(l => Encoding.UTF8.GetByteCount(l) > 4000))
            { Avisar($"Não deu para mandar pela internet: a nota vai quando {Nome(c.Para)} estiver na rede."); return; }
            andando.Add(c.Chave);
        }
        bool ok = true; var topico = Topico(Convert.FromBase64String(par.Chave), c.Para);
        foreach (var l in linhas)
        {
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Post, $"https://ntfy.sh/{topico}") { Content = new StringContent(l, Encoding.UTF8) };
                req.Headers.Add("X-Firebase", "no");   // não repassa para o Firebase do Google
                using var resp = await http.SendAsync(req);
                if ((int)resp.StatusCode == 429) lock (trava) fila.NtfyParadoAte = DateTime.UtcNow.Date.AddDays(1);
                if (!resp.IsSuccessStatusCode) { ok = false; break; }
            }
            catch { ok = false; break; }
        }
        lock (trava)
        {
            andando.Remove(c.Chave);
            if (ok)
            {
                if (c.T is "recusado" or "recebida") fila.Saida.RemoveAll(x => x.Chave == c.Chave);
                else { if (c.Ntfy != null) c.Repetida = true; c.Ntfy = DateTime.UtcNow; }
            }
            Gravar();
        }
    }

    // Lê, nos tópicos com o meu id, o que chegou desde a última leitura.
    static async Task LerNtfy()
    {
        var pares = Pareamento.Pares; string cursor;
        lock (trava) { if (!UsarNtfy || lendo || pares.Count == 0) return; lendo = true; cursor = fila.Cursor ?? "12h"; }
        try
        {
            var topicos = string.Join(",", pares.Select(p => Topico(Convert.FromBase64String(p.Chave), meuId)));
            var texto = await http.GetStringAsync($"https://ntfy.sh/{topicos}/json?poll=1&since={cursor}");
            foreach (var l in texto.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                try
                {
                    var j = JsonDocument.Parse(l).RootElement;
                    if (Str(j, "event") != "message") continue;
                    lock (trava) { fila.Cursor = Str(j, "id"); Gravar(); }
                    ReceberLinha(Str(j, "message"));
                }
                catch { }
            }
        }
        catch { }
        finally { lock (trava) lendo = false; }
    }

    // Tópico de quem recebe, que só quem tem a chave do par sabe calcular.
    public static string Topico(byte[] chave, string destino) =>
        "ilha-" + Convert.ToHexStringLower(HMACSHA256.HashData(chave, Encoding.UTF8.GetBytes("ntfy|" + destino)))[..40];

    // Partes de até 2600 bytes, contados como ficam no JSON (aspas e quebra de linha ocupam 2, emoji 12), sem cortar um caractere.
    public static List<string> Partir(string s)
    {
        var partes = new List<string>(); var atual = new StringBuilder(); int bytes = 0;
        foreach (var r in s.EnumerateRunes())
        {
            int b = Encoding.UTF8.GetByteCount(JsonSerializer.Serialize(r.ToString(), json)) - 2;
            if (bytes + b > TamanhoParte) { partes.Add(atual.ToString()); atual.Clear(); bytes = 0; }
            atual.Append(r.ToString()); bytes += b;
        }
        if (atual.Length > 0 || partes.Count == 0) partes.Add(atual.ToString());
        return partes;
    }

    // ---- mensagens ----
    // Por fora só o tipo, quem manda e para quem; o tipo, o id e o prazo vão também dentro do cifrado.
    static object Selar(Dictionary<string, object> corpo, Par par)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(corpo, json);
        var c = CriptoNotas.Selar(bytes, Convert.FromBase64String(par.Chave), meuId, par.Id);
        return new { v = 2, t = (string)corpo["t"], de = meuId, para = par.Id, c = Convert.ToBase64String(c) };
    }

    // Só aceita mensagem para este PC, de alguém pareado, que abra com a chave dele e com o mesmo tipo por dentro e por fora.
    static (Par par, JsonElement corpo)? Abrir(string linha)
    {
        try
        {
            var j = JsonDocument.Parse(linha).RootElement;
            string t = Str(j, "t"), de = Str(j, "de");
            var par = ParDe(de);
            if (j.GetProperty("v").GetInt32() != 2 || Str(j, "para") != meuId || par == null) return null;
            var corpo = JsonDocument.Parse(CriptoNotas.Abrir(Convert.FromBase64String(Str(j, "c")), Convert.FromBase64String(par.Chave), de, meuId)).RootElement;
            var id = Str(corpo, "id");
            return Str(corpo, "t") == t && id != "" && id.Length <= 64 ? (par, corpo) : null;
        }
        catch { return null; }
    }

    static string Str(JsonElement j, string k) => j.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : "";
    static string Tipo(string linha) { try { return Str(JsonDocument.Parse(linha).RootElement, "t"); } catch { return null; } }
    static Task Mandar(StreamWriter w, object m) => w.WriteLineAsync(JsonSerializer.Serialize(m));
    static string Iso(DateTime utc) => utc.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);   // 2026-12-01T18:00:00Z

    static void Avisar(string s) { Aviso = s; Mudou?.Invoke(); }
    static void Notificar(string titulo, string texto) { Aviso = texto == "" ? titulo + "." : $"{titulo}: {texto}"; Mudou?.Invoke(); MostrarJanela?.Invoke(); }
}
