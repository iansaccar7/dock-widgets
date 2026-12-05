using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

// ===================== Notas com colegas, fase 2: parear =====================
// Conexão TCP na 47801, troca em três passos, código de 6 dígitos nas duas telas e "confirmo" cifrado com a chave do par.
// O par só fica guardado depois que os dois confirmam. Contrato no docs/notas-compartilhadas-v1.md da Ilha.
record Par(string Id, string Nome, string Chave);   // chave do par em base64; o arquivo todo fica protegido pelo DPAPI

static class Pareamento
{
    public enum Etapa { Nenhuma, Conectando, Codigo, Esperando }
    const int Porta = 47801, MaxLinha = 4096;
    static readonly string Arquivo = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Dock", "pares.dat");
    static readonly object trava = new();
    public static volatile Etapa Atual = Etapa.Nenhuma;
    public static volatile bool OutroConfirmou;
    public static volatile string OutroNome = "", Codigo = "", Resultado = "";
    public static volatile List<Par> Pares = LerPares();     // trocada inteira a cada mudança, nunca alterada no lugar
    public static Action Mudou, Pedido;                       // chamados fora da thread da janela
    static string meuId, outroId = "";
    static Func<string> meuNome;
    static TcpClient con; static StreamWriter escrita; static CancellationTokenSource prazo;
    static bool souA, confirmei;
    static ECDiffieHellman minha; static byte[] meuN, hashA, chave;

    public static void Iniciar(string id, Func<string> nome) { meuId = id; meuNome = nome; _ = Task.Run(Ouvir); }

    static async Task Ouvir()
    {
        TcpListener l;
        while (true)
        {
            l = new TcpListener(IPAddress.Any, Porta);
            try { l.Start(); break; } catch { l.Stop(); await Task.Delay(5000); }   // porta ocupada: tenta de novo
        }
        while (true)
            try { var c = await l.AcceptTcpClientAsync(); _ = Task.Run(() => Chegou(c)); }
            catch { await Task.Delay(500); }
    }

    // Alguém abriu uma conexão: a primeira linha diz se é pareamento (este PC é o B) ou nota.
    static async Task Chegou(TcpClient c)
    {
        using (c)
        {
            var r = new StreamReader(c.GetStream(), Encoding.UTF8); var w = Escritor(c);
            string linha, t;
            try
            {
                using var espera = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                linha = await LerLinha(r, 256 * 1024, espera.Token);   // a nota vem inteira nesta linha
                t = JsonDocument.Parse(linha).RootElement.GetProperty("t").GetString();
            }
            catch { return; }
            if (t == "parear1") await Sessao(c, null, r, w, linha);
            else try { await NotasColegas.Chegou(r, w, linha); } catch { }
        }
    }

    public static StreamWriter Escritor(TcpClient c) => new(c.GetStream(), new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" };

    // Quem toca em Parear é o A.
    public static void Parear(Colegas.Colega k)
    {
        lock (trava) { if (Atual != Etapa.Nenhuma || con != null) return; Comecar(true, k.Id, k.Nome); Atual = Etapa.Conectando; }
        Mudou?.Invoke();
        _ = Task.Run(async () =>
        {
            var c = new TcpClient();
            try { await c.ConnectAsync(IPAddress.Parse(k.Ip), Porta).WaitAsync(TimeSpan.FromSeconds(5)); }
            catch { c.Dispose(); lock (trava) if (Atual == Etapa.Conectando && con == null && outroId == k.Id) Fim($"Não deu para conectar com {k.Nome}."); return; }
            await Sessao(c, k.Id);
        });
    }

    public static void Confirmar()
    {
        lock (trava)
        {
            if (Atual != Etapa.Codigo || con == null) return;
            Mandar(new { v = 1, t = "confirmo", c = B64(CriptoNotas.Selar("confirmo"u8.ToArray(), chave, meuId, outroId)) });
            confirmei = true; Atual = Etapa.Esperando;
            Concluir();
        }
        Mudou?.Invoke();
    }

    public static void Cancelar(string motivo = "Pareamento cancelado.")
    {
        lock (trava) { if (Atual == Etapa.Nenhuma && con == null) return; Mandar(new { v = 1, t = "cancelo" }); Fim(motivo); }
    }

    public static void Remover(string id) { lock (trava) { Pares = [.. Pares.Where(p => p.Id != id)]; GravarPares(); } Mudou?.Invoke(); }

    // A: esperado = id de quem foi chamado. B (esperado nulo): alguém pediu para parear com este PC, e a primeira linha já foi lida.
    static async Task Sessao(TcpClient c, string esperado, StreamReader r = null, StreamWriter w = null, string primeira = null)
    {
        using (c)
        {
            r ??= new StreamReader(c.GetStream(), Encoding.UTF8);
            w ??= Escritor(c);
            CancellationToken fimPrazo;
            lock (trava)
            {
                bool livre = esperado != null ? Atual == Etapa.Conectando && con == null && outroId == esperado : Atual == Etapa.Nenhuma && con == null;
                if (!livre) { if (esperado == null) try { w.WriteLine(JsonSerializer.Serialize(new { v = 1, t = "cancelo" })); } catch { } return; }
                if (esperado == null) Comecar(false, "", "");
                con = c; escrita = w; fimPrazo = prazo.Token;
                if (esperado != null) Mandar(new { v = 1, t = "parear1", id = meuId, nome = meuNome(), h = B64(CriptoNotas.Compromisso(CriptoNotas.Publica(minha), meuN)) });
            }
            try
            {
                for (var linha = primeira ?? await LerLinha(r, MaxLinha, fimPrazo); linha != null; linha = await LerLinha(r, MaxLinha, fimPrazo))
                {
                    Tratar(c, linha);
                    if (con != c) return;
                }
            }
            catch (OperationCanceledException) { lock (trava) if (con == c) { Mandar(new { v = 1, t = "cancelo" }); Fim("O tempo para parear acabou."); } return; }
            catch { }
            lock (trava) if (con == c) Fim($"A conexão com {OutroNome} caiu.");
        }
    }

    public static async Task<string> LerLinha(StreamReader r, int limite, CancellationToken ct)
    {
        var sb = new StringBuilder(); var ch = new char[1];
        while (await r.ReadAsync(ch.AsMemory(), ct) == 1)
        {
            if (ch[0] == '\n') return sb.ToString();
            if (sb.Length >= limite) throw new InvalidDataException();
            sb.Append(ch[0]);
        }
        return null;
    }

    static void Tratar(TcpClient c, string linha)
    {
        bool abrir = false;
        lock (trava)
        {
            if (con != c) return;
            try
            {
                var j = JsonDocument.Parse(linha).RootElement;
                if (j.GetProperty("v").GetInt32() != 1) throw new InvalidDataException();
                string Txt(string k) => j.GetProperty(k).GetString();
                byte[] Dados(string k) => Convert.FromBase64String(Txt(k));
                var t = Txt("t");
                if (t == "cancelo") Fim($"{OutroNome} cancelou o pareamento.");
                else if (t == "parear1" && !souA && Atual == Etapa.Nenhuma)
                {
                    var id = Txt("id"); var h = Dados("h");
                    if (string.IsNullOrEmpty(id) || id.Length > 64 || id == meuId || h.Length != 32) throw new InvalidDataException();
                    outroId = id; hashA = h; Atual = Etapa.Conectando;
                    OutroNome = Colegas.Limpo(Txt("nome")); if (OutroNome == "") OutroNome = "Sem nome";
                    Mandar(new { v = 1, t = "parear2", id = meuId, nome = meuNome(), k = B64(CriptoNotas.Publica(minha)), n = B64(meuN) });
                }
                else if (t == "parear2" && souA && Atual == Etapa.Conectando)
                {
                    var k = Dados("k"); var n = Dados("n");
                    if (Txt("id") != outroId || n.Length != 16) throw new InvalidDataException();
                    var pub = CriptoNotas.Publica(minha);
                    Mandar(new { v = 1, t = "parear3", k = B64(pub), n = B64(meuN) });
                    MostrarCodigo(pub, k, meuN, n, k);
                }
                else if (t == "parear3" && !souA && Atual == Etapa.Conectando)
                {
                    var k = Dados("k"); var n = Dados("n");
                    if (n.Length != 16 || !CriptoNotas.Compromisso(k, n).AsSpan().SequenceEqual(hashA)) { Fim($"O código de {OutroNome} não confere. Tente parear de novo."); return; }
                    MostrarCodigo(k, CriptoNotas.Publica(minha), n, meuN, k);
                    abrir = true;
                }
                else if (t == "confirmo" && Atual is Etapa.Codigo or Etapa.Esperando)
                {
                    byte[] texto = null;
                    try { texto = CriptoNotas.Abrir(Dados("c"), chave, outroId, meuId); } catch { }
                    if (texto == null || Encoding.UTF8.GetString(texto) != "confirmo") { Fim("Os dois lados não chegaram à mesma chave. Tente parear de novo."); return; }
                    OutroConfirmou = true;
                    Concluir();
                }
                else throw new InvalidDataException();
            }
            catch { Fim(outroId == "" ? "" : $"Resposta inesperada de {OutroNome}."); return; }
        }
        Mudou?.Invoke();
        if (abrir) Pedido?.Invoke();
    }

    static void MostrarCodigo(byte[] pubA, byte[] pubB, byte[] nA, byte[] nB, byte[] outra)
    {
        var (idA, idB) = souA ? (meuId, outroId) : (outroId, meuId);
        chave = CriptoNotas.Chave(minha, outra, nA, nB);
        var cod = CriptoNotas.Codigo(idA, idB, pubA, pubB, nA, nB);
        Codigo = $"{cod[..3]} {cod[3..]}"; Atual = Etapa.Codigo;
    }

    // Só guarda depois de mandar o próprio "confirmo" e receber o do outro.
    static void Concluir()
    {
        if (!confirmei || !OutroConfirmou) return;
        Pares = [.. Pares.Where(p => p.Id != outroId), new Par(outroId, OutroNome, B64(chave))];
        GravarPares();
        Fim($"Pareado com {OutroNome}.");
    }

    static void Comecar(bool a, string id, string nome)
    {
        souA = a; outroId = id; OutroNome = nome; Codigo = ""; Resultado = ""; confirmei = false; OutroConfirmou = false; chave = null; hashA = null;
        minha?.Dispose(); minha = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256); meuN = RandomNumberGenerator.GetBytes(16);
        prazo?.Dispose(); prazo = new CancellationTokenSource(TimeSpan.FromMinutes(2));
    }

    static void Mandar(object m) { try { escrita?.WriteLine(JsonSerializer.Serialize(m)); } catch { } }

    // Mensagem vazia: não mostra nada (ex.: uma conexão que não era um pedido de pareamento).
    static void Fim(string msg)
    {
        try { con?.Dispose(); } catch { }
        con = null; escrita = null; chave = null; Atual = Etapa.Nenhuma;
        if (msg != "" && outroId != "") Resultado = msg;
        Mudou?.Invoke();
    }

    static string B64(byte[] b) => Convert.ToBase64String(b);

    static List<Par> LerPares()
    {
        try { return JsonSerializer.Deserialize<List<Par>>(ProtectedData.Unprotect(File.ReadAllBytes(Arquivo), null, DataProtectionScope.CurrentUser)) ?? []; }
        catch { return []; }
    }

    static void GravarPares()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Arquivo));
            File.WriteAllBytes(Arquivo, ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(Pares), null, DataProtectionScope.CurrentUser));
        }
        catch { }
    }
}
