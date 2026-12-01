using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

// ===================== Notas com colegas, fase 3: pedido, aceite e aviso para quem mandou =====================
// O texto só vai depois do aceite. Pedidos recebidos e envios ficam só na memória: a fila gravada e o prazo são a fase 4.
// Contrato no docs/notas-compartilhadas-v1.md da Ilha.
static class NotasColegas
{
    public record Pedido(string Id, string De, string Titulo);
    record Envio(string Para, string Titulo, string Texto, DateTime Expira);
    public static volatile List<Pedido> Pedidos = [];      // trocada inteira a cada mudança
    public static volatile string Aviso = "";
    public static Action Mudou, MostrarJanela;              // chamados fora da thread da janela
    public static Action<string> Receber;                   // nota aceita: entra no widget Notas
    static readonly Dictionary<string, Envio> envios = new();
    static string meuId;
    const int MaxNota = 256 * 1024;

    public static void Iniciar(string id) => meuId = id;

    public static string Nome(string id) =>
        Colegas.Online.FirstOrDefault(k => k.Id == id)?.Nome ?? Pareamento.Pares.FirstOrDefault(p => p.Id == id)?.Nome ?? "Alguém";

    static string Ip(string id) => Colegas.Online.FirstOrDefault(k => k.Id == id)?.Ip;

    // ---- quem manda ----
    public static void Enviar(string texto, string titulo, Par par)
    {
        string quem = Nome(par.Id), id = Guid.NewGuid().ToString("N")[..16], ip = Ip(par.Id);
        titulo = new string((titulo ?? "").Trim().Where(ch => !char.IsControl(ch)).Take(60).ToArray());
        var expira = DateTime.UtcNow.AddDays(1);
        if (string.IsNullOrWhiteSpace(texto)) { Avisar("Escreva a nota antes de enviar."); return; }
        if (Encoding.UTF8.GetByteCount(texto) > 150_000) { Avisar("A nota é grande demais para enviar."); return; }
        if (ip == null) { Avisar($"{quem} não está na rede agora."); return; }
        lock (envios) envios[id] = new(par.Id, titulo, texto, expira);
        _ = Task.Run(() => Conversar(ip, Selar(new { t = "pedido", id, titulo, expira = Iso(expira) }, par), (linha, r, w) =>
        {
            if (Tipo(linha) == "ok") Avisar($"Pedido enviado para {quem}. A nota vai quando {quem} aceitar.");
            else { lock (envios) envios.Remove(id); Avisar($"Não deu para enviar para {quem}."); }
            return Task.CompletedTask;
        }));
    }

    // ---- quem recebe ----
    public static void Responder(Pedido p, bool aceitar)
    {
        string quem = Nome(p.De), ip = Ip(p.De); var par = Pareamento.Pares.FirstOrDefault(x => x.Id == p.De);
        if (par == null) { Tirar(p.Id); return; }
        if (ip == null) { Avisar($"{quem} não está na rede agora. O pedido continua aqui."); return; }
        _ = Task.Run(() => Conversar(ip, Selar(new { t = aceitar ? "aceito" : "recusado", id = p.Id }, par), async (linha, r, w) =>
        {
            var t = Tipo(linha); var a = t == "nota" ? Abrir(linha) : null;
            if (aceitar && a is { } n && n.par.Id == p.De && Str(n.corpo, "id") == p.Id && n.corpo.TryGetProperty("texto", out var texto))
            {
                await Mandar(w, new { v = 1, t = "ok" });
                Tirar(p.Id); Receber?.Invoke(texto.GetString()); Avisar($"Nota de {quem} recebida.");
            }
            else if (!aceitar && t == "ok") { Tirar(p.Id); Avisar(""); }
            else if (t == "expirou") { Tirar(p.Id); Avisar($"A nota de {quem} expirou antes de chegar."); }
            else Avisar($"Não deu para falar com {quem}. Tente de novo.");
        }));
    }

    // Primeira linha de uma conexão que não é pareamento.
    public static async Task Chegou(StreamReader r, StreamWriter w, string linha)
    {
        if (Abrir(linha) is not { } a) return;
        string id = Str(a.corpo, "id"), quem = Nome(a.par.Id); Envio e = null;
        switch (Tipo(linha))
        {
            case "pedido":
                if (!Pedidos.Any(p => p.Id == id))
                {
                    var titulo = new string(Str(a.corpo, "titulo").Where(ch => !char.IsControl(ch)).Take(60).ToArray());
                    lock (envios) Pedidos = [.. Pedidos, new Pedido(id, a.par.Id, titulo)];
                    Notificar($"{quem} quer te enviar uma nota", titulo);
                }
                await Mandar(w, new { v = 1, t = "ok" });
                break;
            case "aceito":
                lock (envios) envios.TryGetValue(id, out e);
                if (e == null || e.Para != a.par.Id) { await Mandar(w, new { v = 1, t = "expirou" }); break; }
                if (e.Expira < DateTime.UtcNow)
                {
                    lock (envios) envios.Remove(id);
                    Notificar($"Sua nota para {quem} expirou", e.Titulo);
                    await Mandar(w, new { v = 1, t = "expirou" }); break;
                }
                await Mandar(w, Selar(new { t = "nota", id, texto = e.Texto, criada = Iso(DateTime.UtcNow) }, a.par));
                using (var prazo = new CancellationTokenSource(TimeSpan.FromSeconds(15)))   // só tira dos envios quando o outro guardou
                    if (Tipo(await Pareamento.LerLinha(r, 4096, prazo.Token)) == "ok")
                    {
                        lock (envios) envios.Remove(id);
                        Notificar($"{quem} aceitou a sua nota", e.Titulo);
                    }
                break;
            case "recusado":
                bool tinha;
                lock (envios) tinha = envios.TryGetValue(id, out e) && e.Para == a.par.Id && envios.Remove(id);
                if (tinha) Notificar($"{quem} recusou a sua nota", e.Titulo);
                await Mandar(w, new { v = 1, t = "ok" });
                break;
        }
    }

    // ---- mensagens ----
    // Conexão curta: manda uma linha, espera a resposta (até 15 s) e entrega as pontas para continuar a conversa.
    static async Task Conversar(string ip, object msg, Func<string, StreamReader, StreamWriter, Task> resposta)
    {
        string linha = null; StreamReader r = null; StreamWriter w = null;
        using var c = new TcpClient();
        try
        {
            using var prazo = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            await c.ConnectAsync(IPAddress.Parse(ip), 47801, prazo.Token);
            r = new StreamReader(c.GetStream(), Encoding.UTF8); w = Pareamento.Escritor(c);
            await Mandar(w, msg);
            linha = await Pareamento.LerLinha(r, MaxNota, prazo.Token);
        }
        catch { }
        try { await resposta(linha, r, w); } catch { }
    }

    // Por fora só o tipo, quem manda e para quem; o tipo e o id da nota vão também dentro do cifrado.
    static object Selar(object corpo, Par par)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(corpo);
        var t = JsonDocument.Parse(bytes).RootElement.GetProperty("t").GetString();
        var c = CriptoNotas.Selar(bytes, Convert.FromBase64String(par.Chave), meuId, par.Id);
        return new { v = 1, t, de = meuId, para = par.Id, c = Convert.ToBase64String(c) };
    }

    // Só aceita mensagem para este PC, de alguém pareado, que abra com a chave dele e com o mesmo tipo por dentro e por fora.
    static (Par par, JsonElement corpo)? Abrir(string linha)
    {
        try
        {
            var j = JsonDocument.Parse(linha).RootElement;
            string t = Str(j, "t"), de = Str(j, "de");
            var par = Pareamento.Pares.FirstOrDefault(p => p.Id == de);
            if (j.GetProperty("v").GetInt32() != 1 || Str(j, "para") != meuId || par == null) return null;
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

    static void Tirar(string id) { lock (envios) Pedidos = [.. Pedidos.Where(p => p.Id != id)]; Mudou?.Invoke(); }
    static void Avisar(string s) { Aviso = s; Mudou?.Invoke(); }
    static void Notificar(string titulo, string texto) { Aviso = texto == "" ? titulo + "." : $"{titulo}: {texto}"; Mudou?.Invoke(); MostrarJanela?.Invoke(); }
}
