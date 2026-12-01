using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.Json;

// ===================== Colegas na rede (notas com colegas, fase 1) =====================
// A cada 5 s avisa "estou aqui" no endereço de cada rede (UDP 47800), o mesmo que a Ilha faz no Mac.
// Online = quem avisou nos últimos 15 s. O aviso leva só o id e o nome. Não depende de janela nem da configuração.
static class Colegas
{
    public record Colega(string Id, string Nome, string Ip, DateTime Visto);
    const int Porta = 47800, Maximo = 200;
    static readonly Dictionary<string, Colega> vistos = new();
    static UdpClient udp;
    static string meuId;
    static Func<string> meuNome;
    public static Action Mudou;                                                  // chamado fora da thread da janela

    public static List<Colega> Online { get { lock (vistos) return vistos.Values.OrderBy(c => c.Nome, StringComparer.CurrentCultureIgnoreCase).ToList(); } }

    public static void Iniciar(string id, Func<string> nome)
    {
        meuId = id; meuNome = nome;
        try
        {
            udp = new UdpClient { EnableBroadcast = true };
            udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            udp.Client.Bind(new IPEndPoint(IPAddress.Any, Porta));
        }
        catch { udp = null; return; }                                            // porta ocupada: fica sem colegas
        _ = Task.Run(Ouvir);
        _ = Task.Run(async () =>
        {
            while (true)
            {
                try { Avisar(null); Limpar(); Mudou?.Invoke(); } catch { }
                await Task.Delay(5000);
            }
        });
    }

    // Qualquer PC da rede pode mandar: pacote grande é ignorado, e o nome é cortado e sem caracteres de controle.
    static async Task Ouvir()
    {
        while (true)
            try
            {
                var p = await udp.ReceiveAsync();
                if (p.Buffer.Length > 2048) continue;
                var r = JsonDocument.Parse(p.Buffer).RootElement;
                if (r.GetProperty("v").GetInt32() != 1 || r.GetProperty("t").GetString() != "oi") continue;
                var id = r.GetProperty("id").GetString(); var nome = Limpo(r.GetProperty("nome").GetString());
                if (string.IsNullOrEmpty(id) || id.Length > 64 || id == meuId || nome == "") continue;
                bool novo;
                lock (vistos)
                {
                    novo = !vistos.ContainsKey(id);
                    if (novo && vistos.Count >= Maximo) continue;
                    vistos[id] = new(id, nome, p.RemoteEndPoint.Address.ToString(), DateTime.Now);
                }
                if (novo) { Avisar(p.RemoteEndPoint.Address); Mudou?.Invoke(); }   // responde direto, para os dois se verem na hora
            }
            catch { await Task.Delay(100); }                                     // ex.: o Windows avisa porta fechada no próximo receive
    }

    // Sem destino, avisa no endereço de difusão de cada rede ligada (ex.: 192.168.2.255).
    static void Avisar(IPAddress para)
    {
        var msg = JsonSerializer.SerializeToUtf8Bytes(new { v = 1, t = "oi", id = meuId, nome = Limpo(meuNome()) });
        IEnumerable<IPAddress> destinos = para != null ? [para] : Difusoes();
        foreach (var d in destinos)
            try { udp.Send(msg, msg.Length, new IPEndPoint(d, Porta)); } catch { }
    }

    static IEnumerable<IPAddress> Difusoes() =>
        NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
            .SelectMany(n => n.GetIPProperties().UnicastAddresses)
            .Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork && a.IPv4Mask != null)
            .Select(a =>
            {
                var ip = a.Address.GetAddressBytes(); var m = a.IPv4Mask.GetAddressBytes();
                return new IPAddress(ip.Select((b, i) => (byte)(b | ~m[i])).ToArray());
            })
            .Distinct();

    static void Limpar()
    {
        lock (vistos)
            foreach (var k in vistos.Where(v => DateTime.Now - v.Value.Visto > TimeSpan.FromSeconds(15)).Select(v => v.Key).ToList())
                vistos.Remove(k);
    }

    public static string Limpo(string s) => new string((s ?? "").Where(ch => !char.IsControl(ch)).Take(40).ToArray()).Trim();
}
