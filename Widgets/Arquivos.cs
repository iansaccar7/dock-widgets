using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

// Ícone do Explorer para arquivo, pasta ou atalho (sem a setinha) e foco automático no campo do card.
static class ArquivosIcones
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct Info { public nint Icone; public int Indice; public uint Attr; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Nome; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string Tipo; }
    [DllImport("shell32", CharSet = CharSet.Unicode)] static extern nint SHGetFileInfo(string p, uint a, ref Info i, int n, uint f);
    [DllImport("user32")] static extern bool DestroyIcon(nint h);
    [DllImport("comctl32")] static extern nint ImageList_GetIcon(nint lista, int i, int f);
    [DllImport("ole32")] static extern int CoInitializeEx(nint r, int m);
    [ThreadStatic] static bool com;

    public static Bitmap De(string p)
    {
        if (!com) { CoInitializeEx(0, 0); com = true; }      // fora da thread da interface o shell precisa de COM
        var i = new Info();
        var lista = SHGetFileInfo(p, 0, ref i, Marshal.SizeOf<Info>(), 0x4000);   // SHGFI_SYSICONINDEX: a lista do sistema não tem a setinha
        var h = lista == 0 ? 0 : ImageList_GetIcon(lista, i.Indice, 1);
        if (h == 0) return null;
        using var ic = Icon.FromHandle(h); var b = ic.ToBitmap(); DestroyIcon(h); return b;
    }

    // na primeira vez que um card novo é desenhado: põe o foco no campo; true = o card acabou de abrir
    public static bool Focar(Ctx c, string id, ref int ultimo)
    {
        if (c.J == null || RuntimeHelpers.GetHashCode(c.J) == ultimo) return false;
        ultimo = RuntimeHelpers.GetHashCode(c.J); c.J.Foco = id; c.J.Buffer = ""; return true;
    }
}

class ArquivosRecentes : Widget
{
    public override string Id => "recentes";
    public override string Nome => "Abertos recentemente";
    public override string Categoria => Cat.Apps;
    public override string Descricao => "Os apps e arquivos que você usou por último.";
    public override float Largura => 84;
    public override SizeF Painel => new(300, 324);
    public override string Dica => itens.Count == 0 ? Nome : string.Join("\n", itens.Take(3).Select(i => i.Nome));

    record Item(string Nome, string Lnk, DateTime Quando, Bitmap Ic);
    List<Item> itens = new(); volatile bool ocupado; long ultimo;

    public override void Tick()
    {
        if (ocupado || Environment.TickCount64 - ultimo < 5000) return;
        ocupado = true; ultimo = Environment.TickCount64; var velhos = itens;
        Task.Run(() =>
        {
            try
            {
                itens = new DirectoryInfo(Environment.GetFolderPath(Environment.SpecialFolder.Recent)).EnumerateFiles("*.lnk")
                    .OrderByDescending(f => f.LastWriteTimeUtc).Take(10)
                    .Select(f => new Item(Path.GetFileNameWithoutExtension(f.Name), f.FullName, f.LastWriteTime, velhos.Find(v => v.Lnk == f.FullName)?.Ic ?? ArquivosIcones.De(f.FullName)))
                    .ToList();
            }
            catch { }
            ocupado = false;
        });
    }

    public override void Desenhar(Ctx c, RectangleF r)
    {
        var l = itens;                                                          // relógio + os 2 últimos ícones
        c.Icone("", l.Count == 0 ? r : new RectangleF(r.X + 4, r.Y, 22, r.Height), 13, c.T.Texto2);
        for (int i = 0; i < Math.Min(2, l.Count); i++) c.Imagem(l[i].Ic, new RectangleF(r.X + 29 + i * 27, r.Y + 11, 22, 22), 0);
    }

    public override void DesenharPainel(Ctx c, RectangleF r)
    {
        c.Texto("Abertos recentemente", new RectangleF(r.X + 4, r.Y, r.Width, 18), 12, c.T.Texto2, P.Semi, Al.Ini);
        var l = itens; float y = r.Y + 24;
        if (l.Count == 0) { c.Texto("Nada por aqui ainda", new RectangleF(r.X, y, r.Width, 40), 13, c.T.Texto2); return; }
        foreach (var it in l)
        {
            var q = new RectangleF(r.X, y, r.Width, 30); y += 30;
            if (c.Botao(q, it.Nome)) W.Abrir(it.Lnk);
            c.Imagem(it.Ic, new RectangleF(q.X + 6, q.Y + 5, 20, 20), 0);
            c.Texto(it.Nome, new RectangleF(q.X + 34, q.Y, q.Width - 100, q.Height), 13, null, h: Al.Ini);
            c.Texto(Quando(it.Quando), new RectangleF(q.Right - 66, q.Y, 60, q.Height), 11, c.T.Texto2, h: Al.Fim);
        }
    }

    static string Quando(DateTime t)
    {
        var d = DateTime.Now - t;
        return d.TotalMinutes < 1 ? "agora" : d.TotalHours < 1 ? $"{(int)d.TotalMinutes} min" : t.Date == DateTime.Today ? t.ToString(Cfg.D.H12 ? "h:mm tt" : "HH:mm")
            : t.Date == DateTime.Today.AddDays(-1) ? "ontem" : t.ToString("dd/MM");
    }
}

class ArquivosPesquisa : Widget
{
    public override string Id => "pesquisa";
    public override string Nome => "Pesquisa";
    public override string Categoria => Cat.Apps;
    public override string Descricao => "Pesquise na web ou abra uma pasta digitando o caminho.";
    public override float Largura => 164;
    public override SizeF Painel => new(340, 60);
    int painel;

    public override void Desenhar(Ctx c, RectangleF r)                         // o próprio card é o campo
    {
        c.Icone("", new RectangleF(r.X + 5, r.Y, 22, r.Height), 13.5f, c.T.Texto2);
        c.Texto("Pesquisar ou abrir", new RectangleF(r.X + 29, r.Y, r.Width - 33, r.Height), 13, c.T.Texto2, h: Al.Ini);
    }

    public override void DesenharPainel(Ctx c, RectangleF r)
    {
        ArquivosIcones.Focar(c, "pesquisa", ref painel);
        var t = c.Entrada(new RectangleF(r.X, r.Y, r.Width, 36), "pesquisa", "Pesquisar na web ou abrir pasta…", out bool enter, "", true).Trim();
        if (enter && t != "") W.Abrir(Directory.Exists(t) ? t : "https://www.google.com/search?q=" + Uri.EscapeDataString(t));
        c.Texto("Enter pesquisa no Google · um caminho de pasta abre a pasta", new RectangleF(r.X + 4, r.Y + 42, r.Width, 16), 11, c.T.Texto2, h: Al.Ini);
    }
}

class ArquivosComandos : Widget
{
    public override string Id => "comandos";
    public override string Nome => "Comandos";
    public override string Categoria => Cat.Apps;
    public override string Descricao => "Digite uma palavra para abrir um app ou fazer uma ação (bloquear, desligar…).";
    public override float Largura => 168;
    public override SizeF Painel => new(320, 44 + 7 * 32);
    static readonly Font mono = new("Consolas", 13, GraphicsUnit.Pixel);
    static readonly StringFormat meio = new() { LineAlignment = StringAlignment.Center };

    record Cmd(string Nome, string Lnk, string Glifo, Action Fazer);
    [DllImport("user32")] static extern bool LockWorkStation();
    [DllImport("user32")] static extern bool ExitWindowsEx(uint f, uint r);
    [DllImport("powrprof")] static extern bool SetSuspendState(bool hib, bool forcar, bool semDespertar);
    static readonly Cmd[] acoes =
    [
        new("Bloquear", null, "", () => LockWorkStation()),
        new("Suspender", null, "", () => SetSuspendState(false, false, false)),
        new("Reiniciar", null, "", () => W.Abrir("shutdown", "/r /t 0")),
        new("Desligar", null, "", () => W.Abrir("shutdown", "/s /t 0")),
        new("Sair", null, "", () => ExitWindowsEx(0, 0)),
        new("Configurações", null, "", () => W.Abrir("ms-settings:")),
        new("Explorador", null, "", () => W.Abrir("explorer.exe")),
    ];
    List<Cmd> apps; string consulta = ""; int painel;
    readonly Dictionary<string, Bitmap> icones = new();

    public override void Desenhar(Ctx c, RectangleF r)                         // campo largo: "›" verde + "comando" em fonte monoespaçada
    {
        c.Texto("›", new RectangleF(r.X + 8, r.Y, 10, r.Height - 2), 17, Ctx.Verde, P.Negrito);
        using var b = new SolidBrush(c.T.Texto2); c.G.DrawString("comando", mono, b, new RectangleF(r.X + 21, r.Y, r.Width - 25, r.Height), meio);
    }

    public override void DesenharPainel(Ctx c, RectangleF r)
    {
        if (ArquivosIcones.Focar(c, "comandos", ref painel)) { consulta = ""; icones.Clear(); Task.Run(() => apps = Apps()); }
        consulta = c.Entrada(new RectangleF(r.X, r.Y, r.Width, 36), "comandos", "Abrir app ou ação…", out bool enter, consulta);
        var l = Melhores(consulta.Trim()); float y = r.Y + 44;
        if (enter && l.Count > 0) { Executar(c, l[0]); return; }
        if (l.Count == 0) c.Texto("Nada encontrado", new RectangleF(r.X, y, r.Width, 32), 13, c.T.Texto2);
        foreach (var x in l)
        {
            var q = new RectangleF(r.X, y, r.Width, 32);
            if (x == l[0] && consulta.Trim() != "") c.Ret(q, c.T.Hover, 8);           // o Enter abre este
            if (c.Botao(q)) Executar(c, x);
            var ic = new RectangleF(q.X + 8, q.Y + 6, 20, 20);
            if (x.Lnk == null) c.Icone(x.Glifo, ic, 15); else c.Imagem(icones.TryGetValue(x.Lnk, out var b) ? b : icones[x.Lnk] = ArquivosIcones.De(x.Lnk), ic, 0);
            c.Texto(x.Nome, new RectangleF(q.X + 38, q.Y, q.Width - 80, q.Height), 13, null, h: Al.Ini);
            if (confirmar == x.Nome) c.Texto("Clique de novo", new RectangleF(q.Right - 110, q.Y, 102, q.Height), 11, Ctx.Vermelho, P.Semi, Al.Fim);
            else c.Texto(x.Lnk == null ? "Ação" : "App", new RectangleF(q.Right - 48, q.Y, 40, q.Height), 11, c.T.Texto2, h: Al.Fim);
            y += 32;
        }
    }

    // melhores correspondências: começa com > começa uma palavra > contém; depois o nome mais curto
    List<Cmd> Melhores(string q)
    {
        if (q == "") return acoes.ToList();
        var ci = CultureInfo.CurrentCulture.CompareInfo; const CompareOptions o = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace;
        return acoes.Concat(apps ?? []).Select(x => (x, i: ci.IndexOf(x.Nome, q, o))).Where(t => t.i >= 0)
            .OrderBy(t => t.i == 0 ? 0 : char.IsLetterOrDigit(t.x.Nome[t.i - 1]) ? 2 : 1).ThenBy(t => t.x.Nome.Length)
            .Take(7).Select(t => t.x).ToList();
    }

    string confirmar;                                                                  // reiniciar/desligar/sair pedem um segundo clique
    void Executar(Ctx c, Cmd x)
    {
        if (x.Nome is "Reiniciar" or "Desligar" or "Sair" && confirmar != x.Nome) { confirmar = x.Nome; return; }
        confirmar = null; consulta = ""; c.J?.Fechar(); if (x.Lnk != null) W.Abrir(x.Lnk); else x.Fazer();
    }

    // atalhos .lnk do Menu Iniciar (do usuário e de todos)
    static List<Cmd> Apps()
    {
        var o = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true };
        return new[] { Environment.SpecialFolder.Programs, Environment.SpecialFolder.CommonPrograms }.Select(Environment.GetFolderPath).Where(Directory.Exists)
            .SelectMany(d => Directory.EnumerateFiles(d, "*.lnk", o))
            .Select(f => new Cmd(Path.GetFileNameWithoutExtension(f), f, null, null)).DistinctBy(x => x.Nome, StringComparer.OrdinalIgnoreCase).ToList();
    }
}
