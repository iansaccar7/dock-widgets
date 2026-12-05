using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

// ===================== Atualização =====================
// As versões saem nas Releases do github.com/iansaccar7/dock-widgets. O arquivo "canal/dock.versao" diz qual é a última:
// 1ª linha, a assinatura (ECDSA P-256, DER em base64) do resto do arquivo; depois, o JSON com app, versão, url, sha256 e tamanho.
// Só vale o que a chave do Mac do Ian assinou, e o zip só é aberto se o sha256 e o tamanho baterem com o assinado.
// Confere 1 min depois de abrir e a cada 6 h; o dock mostra o botão e só atualiza com o clique.
static class Atualizacao
{
    const string ChavePublica = "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAELk3W0PcCNyVSkPo/F5sCcapDJe90GzkDVtpYlxwh2RvJegqjx/AxOAcezB3UgXtBBbXxmHSV+Kr2cl1Zn/Q69Q==";
    public record Versao(string Numero, string Url, string Sha256, long Tamanho);

    public static readonly Version Atual = Normal(typeof(Atualizacao).Assembly.GetName().Version);
    public static string Texto(Version v) => $"{v.Major}.{v.Minor}.{v.Build}";
    public static volatile Versao Nova;                       // achada e ainda não instalada
    public static volatile string Estado = "";               // o que a tela mostra: baixando, erro, "já está na mais nova"
    public static volatile bool Trabalhando;
    public static Action Mudou, Sair;

    static string Base => Cfg.Ler("atualizacao.base", "https://github.com/iansaccar7/dock-widgets/releases/download/canal/");
    static readonly string Pasta = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Dock", "atualizacao");
    static readonly HttpClient http = new() { Timeout = TimeSpan.FromMinutes(5) };
    static System.Threading.Timer timer;

    static Version Normal(Version v) => v == null ? new(0, 0, 0) : new(v.Major, v.Minor, Math.Max(0, v.Build));

    public static void Iniciar()
    {
        var erro = Path.Combine(Pasta, "erro.txt");   // a instalação anterior não conseguiu trocar os arquivos
        try { if (File.Exists(erro)) { Estado = File.ReadAllText(erro); File.Delete(erro); } } catch { }
        timer = new(_ => { Limpar(); _ = Procurar(false); }, null, TimeSpan.FromMinutes(1), TimeSpan.FromHours(6));
    }

    // Apaga o que sobrou de instalações anteriores (o instalador já fechou).
    static void Limpar() { try { foreach (var d in Directory.GetDirectories(Pasta)) try { Directory.Delete(d, true); } catch { } } catch { } }

    public static async Task Procurar(bool manual)
    {
        if (Trabalhando) return;
        if (manual) { Estado = "Procurando…"; Mudou?.Invoke(); }
        try
        {
            Nova = Ler(await http.GetByteArrayAsync(Base + "dock.versao"), "dock", Atual);
            Estado = Nova != null ? $"Versão {Nova.Numero} disponível." : manual ? "Você já está na versão mais nova." : Estado;
        }
        catch { if (manual) Estado = "Não deu para procurar agora. Confira a internet."; }
        Mudou?.Invoke();
    }

    // Confere a assinatura e devolve a versão se ela for mais nova que a instalada.
    internal static Versao Ler(byte[] arquivo, string app, Version atual)
    {
        try
        {
            int n = Array.IndexOf(arquivo, (byte)'\n');
            if (n <= 0) return null;
            var corpo = arquivo[(n + 1)..];
            using var ec = ECDsa.Create();
            ec.ImportSubjectPublicKeyInfo(Convert.FromBase64String(ChavePublica), out _);
            var assinatura = Convert.FromBase64String(Encoding.ASCII.GetString(arquivo, 0, n).Trim());
            if (!ec.VerifyData(corpo, assinatura, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence)) return null;
            var j = JsonDocument.Parse(corpo).RootElement;
            string Str(string k) => j.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : "";
            if (Str("app") != app || !Version.TryParse(Str("versao"), out var nova) || Normal(nova) <= atual) return null;
            if (!j.TryGetProperty("tamanho", out var t) || !t.TryGetInt64(out long tamanho) || tamanho <= 0) return null;
            var url = Str("url"); var sha = Str("sha256");
            if (!url.StartsWith("https://") && !url.StartsWith("http://127.0.0.1")) return null;
            return sha.Length == 64 ? new(Texto(Normal(nova)), url, sha, tamanho) : null;
        }
        catch { return null; }
    }

    // Baixa, confere e abre o Dock.exe novo como instalador; este fecha em seguida.
    public static async Task Atualizar()
    {
        var v = Nova;
        if (v == null || Trabalhando) return;
        Trabalhando = true; Estado = $"Baixando a versão {v.Numero}…"; Mudou?.Invoke();
        try
        {
            var bytes = await http.GetByteArrayAsync(v.Url);
            if (bytes.LongLength != v.Tamanho || Convert.ToHexStringLower(SHA256.HashData(bytes)) != v.Sha256)
                throw new InvalidDataException("O arquivo baixado não confere com a versão publicada. Nada foi trocado.");
            var destino = Path.Combine(Pasta, v.Numero);
            if (Directory.Exists(destino)) Directory.Delete(destino, true);
            using (var z = new ZipArchive(new MemoryStream(bytes))) z.ExtractToDirectory(destino);
            var exe = Path.Combine(destino, "Dock.exe");
            if (!File.Exists(exe)) throw new InvalidDataException("A versão baixada veio sem o Dock.exe. Nada foi trocado.");
            var p = new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = destino };
            foreach (var a in new[] { "--instalar", AppContext.BaseDirectory, Environment.ProcessId.ToString() }) p.ArgumentList.Add(a);
            Process.Start(p);
            Estado = "Atualizando…"; Mudou?.Invoke();
            Sair?.Invoke();
        }
        catch (Exception e)
        {
            Estado = e is InvalidDataException ? e.Message : "Não deu para baixar a versão nova. Tente de novo mais tarde.";
            Trabalhando = false; Mudou?.Invoke();
        }
    }

    // Roda no Dock.exe novo, da pasta da atualização: espera o antigo fechar, copia os arquivos por cima e abre o Dock de novo.
    // Se a cópia falhar no meio, devolve os arquivos antigos. O Dock abre de novo mesmo assim.
    public static void Instalar(string destino, int pid)
    {
        try { using var p = Process.GetProcessById(pid); p.WaitForExit(30_000); } catch { }   // já fechou
        var origem = AppContext.BaseDirectory; var backup = Path.Combine(Pasta, "anterior");
        var guardados = new List<(string guardado, string alvo)>();
        try
        {
            if (Directory.Exists(backup)) Directory.Delete(backup, true);
            foreach (var f in Directory.GetFiles(origem, "*", SearchOption.AllDirectories))
            {
                var rel = Path.GetRelativePath(origem, f); var alvo = Path.Combine(destino, rel);
                Directory.CreateDirectory(Path.GetDirectoryName(alvo));
                if (File.Exists(alvo))
                {
                    var g = Path.Combine(backup, rel); Directory.CreateDirectory(Path.GetDirectoryName(g));
                    Tentar(() => File.Move(alvo, g)); guardados.Add((g, alvo));
                }
                Tentar(() => File.Copy(f, alvo));
            }
        }
        catch (Exception e)
        {
            foreach (var (g, alvo) in guardados) try { File.Copy(g, alvo, true); } catch { }
            try
            {
                Directory.CreateDirectory(Pasta);
                File.WriteAllText(Path.Combine(Pasta, "erro.txt"), e is UnauthorizedAccessException
                    ? $"A atualização não pôde trocar os arquivos em {destino}: sem permissão nessa pasta."
                    : "A atualização não conseguiu trocar os arquivos. Feche outros programas que usam o Dock e tente de novo.");
            }
            catch { }
        }
        try { Process.Start(new ProcessStartInfo(Path.Combine(destino, "Dock.exe")) { UseShellExecute = false, WorkingDirectory = destino }); } catch { }
    }

    // Antivírus e o próprio Windows podem segurar um arquivo por alguns segundos.
    static void Tentar(Action a) { for (int i = 0; ; i++) try { a(); return; } catch (IOException) when (i < 20) { Thread.Sleep(500); } }
}
