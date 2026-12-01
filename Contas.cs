using System.Runtime.InteropServices;
using System.Text;

// Chaves e logins ficam só neste PC, cifrados pelo Windows (DPAPI: só o seu usuário do Windows consegue abrir).
static class Cofre
{
    [StructLayout(LayoutKind.Sequential)] struct BLOB { public int n; public nint p; }
    [DllImport("crypt32", CharSet = CharSet.Unicode)] static extern bool CryptProtectData(ref BLOB i, string d, nint e, nint r, nint pr, int f, out BLOB o);
    [DllImport("crypt32", CharSet = CharSet.Unicode)] static extern bool CryptUnprotectData(ref BLOB i, nint d, nint e, nint r, nint pr, int f, out BLOB o);
    [DllImport("kernel32")] static extern nint LocalFree(nint p);

    static byte[] Rodar(byte[] dados, bool cifrar)
    {
        var h = GCHandle.Alloc(dados, GCHandleType.Pinned);
        try
        {
            var i = new BLOB { n = dados.Length, p = h.AddrOfPinnedObject() }; BLOB o;
            bool ok = cifrar ? CryptProtectData(ref i, null, 0, 0, 0, 1, out o) : CryptUnprotectData(ref i, 0, 0, 0, 0, 1, out o);
            if (!ok) return null;
            var r = new byte[o.n]; Marshal.Copy(o.p, r, 0, o.n); LocalFree(o.p); return r;
        }
        finally { h.Free(); }
    }
    public static string Ler(string k)
    {
        var s = Cfg.Ler("cofre." + k, ""); if (s == "") return "";
        try { var b = Rodar(Convert.FromBase64String(s), false); return b == null ? "" : Encoding.UTF8.GetString(b); } catch { return ""; }
    }
    public static void Por(string k, string v) => Cfg.Por("cofre." + k, string.IsNullOrEmpty(v) ? "" : Convert.ToBase64String(Rodar(Encoding.UTF8.GetBytes(v), true)));
}

// Widget que lê uma conta online. Até conectar, mostra números de exemplo; o card explica o que precisa e onde criar a chave.
// Widgets do mesmo serviço (ex.: Stripe e Gráfico do Stripe) compartilham a mesma chave pelo nome do Servico.
abstract class ContaWidget : Widget
{
    public abstract string Servico { get; }                                     // ex.: "stripe"
    public abstract (string k, string rotulo, bool segredo)[] Campos { get; }    // o que a conta precisa
    public abstract string ComoConectar { get; }                                // página oficial que ensina a criar a chave
    public virtual string Explicacao => "Cole uma chave só de leitura criada no painel do serviço. Ela fica só neste PC.";
    public bool Conectado => Campos.All(f => Campo(f.k) != "");
    public string Campo(string k) => Cofre.Ler(Servico + "." + k);
    public virtual SizeF PainelDados => new(340, 200);
    public override SizeF Painel => Conectado ? new(PainelDados.Width, PainelDados.Height + 26) : new(340, 112 + Campos.Length * 42);
    public virtual void DesenharDados(Ctx c, RectangleF r) => c.Texto("Conectado", r, 14, c.T.Texto2);
    public virtual void Desconectou() { }                                       // limpe os dados em cache

    public override void DesenharPainel(Ctx c, RectangleF r)
    {
        if (Conectado)
        {
            DesenharDados(c, r with { Height = r.Height - 26 });
            var d = new RectangleF(r.Right - 100, r.Bottom - 20, 100, 20);
            if (c.Botao(d, "Apaga a chave deste PC", 6)) { foreach (var f in Campos) Cofre.Por(Servico + "." + f.k, ""); Desconectou(); }
            c.Texto("Desconectar", d, 12, c.T.Texto2, h: Al.Fim);
            return;
        }
        c.Texto("Conectar " + Nome, r with { Height = 22 }, 16, null, P.Semi, Al.Ini);
        c.Paragrafo(Explicacao + " Até lá, o tile mostra um exemplo.", new RectangleF(r.X, r.Y + 26, r.Width, 36), 12);
        float y = r.Y + 66;
        foreach (var (k, rotulo, segredo) in Campos)
        {
            var salvo = Campo(k);
            var v = c.Entrada(new RectangleF(r.X, y, r.Width, 34), Servico + "." + k, rotulo + " e Enter", out bool ok, salvo, false, segredo);
            if (ok) Cofre.Por(Servico + "." + k, v.Trim());
            y += 42;
        }
        var q = new RectangleF(r.X, y, 150, 30);
        if (c.Botao(q, ComoConectar, 8)) W.Abrir(ComoConectar);
        c.Icone("", q with { Width = 24 }, 13, c.T.Destaque);
        c.Texto("Como conectar", new RectangleF(q.X + 26, q.Y, q.Width - 26, q.Height), 13, c.T.Destaque, P.Semi, Al.Ini);
    }
}
