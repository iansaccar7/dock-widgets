using System.Drawing.Drawing2D;
using Microsoft.Win32;

// Base das janelas grandes (seletor de widgets e configurações): centralizadas, com título e botão fechar.
abstract class Janela : Camada
{
    protected override bool UsaTamanhoDoDock => false;
    protected override Point Posicao(Size px) { var s = Screen.PrimaryScreen.WorkingArea; return new(s.Left + (s.Width - px.Width) / 2, s.Top + (s.Height - px.Height) / 2); }
    protected void Moldura(RectangleF r, string titulo)
    {
        c.Ret(r, c.T.Painel, 20); c.Borda(RectangleF.Inflate(r, -0.5f, -0.5f), c.T.Borda, 20);
        c.Texto(titulo, new RectangleF(24, 18, r.Width - 100, 32), 22, null, P.Semi, Al.Ini);
        var x = new RectangleF(r.Right - 52, 18, 32, 32);
        if (c.Botao(x, "Fechar", 16)) Fechar();
        c.Icone("", x, 13);
    }
    protected override void OnFormClosed(FormClosedEventArgs e) { base.OnFormClosed(e); Doca.Atual?.Render(); }

    protected void Rotulo(string s, float y) => c.Texto(s, new RectangleF(24, y, 300, 18), 13.5f, c.T.Texto2, P.Semi, Al.Ini);

    protected bool BotaoTexto(RectangleF q, string s, bool destaque)
    {
        c.Ret(q, destaque ? c.T.Destaque : c.T.Hover, 8);
        c.Texto(s, q, 12.5f, destaque ? Color.White : c.T.Texto);
        return c.Clicou(q);
    }
}

// ===================== Notas com colegas: pedidos recebidos, avisos e envio =====================
class NotasJanela : Janela
{
    static NotasJanela inst; static string enviar, titulo = "";      // enviar: texto da nota escolhida no widget Notas
    public static void Mostrar() => Mostrar(null);
    public static void Mostrar(string nota)
    {
        if (nota != null) { enviar = nota; titulo = ""; }
        if (inst == null || inst.IsDisposed) { inst = new NotasJanela(); inst.Show(); }
        inst.Activate(); inst.Render();
    }
    public static void Atualizar() { try { var j = inst; if (j != null && !j.IsDisposed && j.IsHandleCreated) j.BeginInvoke(j.Render); } catch { } }
    protected override SizeF Tamanho() =>
        new(480, 120 + NotasColegas.Pedidos.Count * 46 + (enviar != null ? 140 + Math.Max(1, Pareamento.Pares.Count) * 34 : 30));

    protected override void Desenhar(RectangleF r)
    {
        Moldura(r, "Notas de colegas");
        float y = 66;
        if (NotasColegas.Aviso != "") { c.Texto(NotasColegas.Aviso, new RectangleF(24, y, r.Width - 48, 20), 12.5f, c.T.Texto2, h: Al.Ini); y += 30; }
        var pedidos = NotasColegas.Pedidos;
        if (pedidos.Count == 0 && enviar == null) c.Texto("Nenhum pedido agora.", new RectangleF(24, y, 300, 20), 13, c.T.Texto2, h: Al.Ini);
        foreach (var p in pedidos)
        {
            var quem = NotasColegas.Nome(p.De);
            c.Texto(p.Titulo == "" ? $"{quem} quer te enviar uma nota" : $"{quem} quer te enviar: {p.Titulo}", new RectangleF(24, y, r.Width - 240, 34), 13, h: Al.Ini);
            if (BotaoTexto(new RectangleF(r.Width - 208, y + 2, 88, 30), "Recusar", false)) NotasColegas.Responder(p, false);
            if (BotaoTexto(new RectangleF(r.Width - 112, y + 2, 88, 30), "Aceitar", true)) NotasColegas.Responder(p, true);
            y += 46;
        }
        if (enviar == null) return;
        Rotulo("Enviar nota", y + 6); y += 32;
        c.Texto(enviar.ReplaceLineEndings(" "), new RectangleF(24, y, r.Width - 48, 20), 12.5f, c.T.Texto2, h: Al.Ini); y += 28;
        titulo = c.Entrada(new RectangleF(24, y, r.Width - 48, 34), "titulo", "Título (opcional)", out _, titulo); y += 46;
        if (Pareamento.Pares.Count == 0) c.Texto("Pareie com alguém nas Configurações para enviar.", new RectangleF(24, y, r.Width - 48, 20), 12.5f, c.T.Texto2, h: Al.Ini);
        foreach (var par in Pareamento.Pares)
        {
            bool naRede = Colegas.Online.Any(k => k.Id == par.Id);
            c.Texto(NotasColegas.Nome(par.Id), new RectangleF(24, y, r.Width - 250, 28), 13, h: Al.Ini);
            c.Texto(naRede ? "Na rede" : "Fora da rede", new RectangleF(r.Width - 234, y, 110, 28), 12, c.T.Texto2, h: Al.Fim);
            if (naRede && BotaoTexto(new RectangleF(r.Width - 112, y, 88, 28), "Enviar", true))
            { NotasColegas.Enviar(enviar, titulo, par); enviar = null; titulo = ""; Foco = null; }
            y += 34;
        }
    }

    protected override void OnFormClosed(FormClosedEventArgs e) { enviar = null; base.OnFormClosed(e); }
}

// ===================== Seletor de widgets (botão direito › Widgets…) =====================
class Seletor : Janela
{
    static Seletor inst;
    public static bool Aberto => inst != null && !inst.IsDisposed;
    public static void Mostrar() { if (!Aberto) { inst = new Seletor(); inst.Show(); } inst.Activate(); Doca.Atual.Render(); }

    string cat = "Todos"; float rolagem;
    const float TW = 226, TH = 112;
    protected override SizeF Tamanho() => new(760, 560);

    protected override void Desenhar(RectangleF r)
    {
        Moldura(r, "Widgets");
        var busca = c.Entrada(new RectangleF(24, 62, r.Width - 48, 36), "busca", "Buscar widgets", out _);
        float x = 24, y = 110;
        foreach (var k in new[] { "Todos" }.Concat(Widget.Todos.Select(w => w.Categoria).Distinct().OrderBy(s => s)))
        {
            float tw = c.Medir(k, 13).Width + 26; if (x + tw > r.Right - 24) { x = 24; y += 34; }
            var q = new RectangleF(x, y, tw, 28); bool sel = k == cat;
            c.Ret(q, sel ? c.T.Destaque : c.T.Hover, 14); c.Texto(k, q, 13, sel ? c.SobreDestaque : c.T.Texto);
            if (c.Clicou(q)) { cat = k; rolagem = 0; }
            x += tw + 6;
        }
        var lista = Widget.Todos.Where(w => (cat == "Todos" || w.Categoria == cat) &&
            (busca == "" || $"{w.Nome} {w.Descricao} {w.Categoria}".Contains(busca, StringComparison.OrdinalIgnoreCase))).ToList();
        var area = new RectangleF(24, y + 42, r.Width - 48, r.Bottom - y - 62);
        int linhas = (lista.Count + 2) / 3;
        rolagem = Math.Clamp(rolagem - c.Roda(area) * 70, 0, Math.Max(0, linhas * (TH + 10) - area.Height));
        var st = c.G.Save(); c.G.SetClip(area);
        for (int i = 0; i < lista.Count; i++)
        {
            var w = lista[i];
            var t = new RectangleF(area.X + i % 3 * (TW + 14), area.Y + i / 3 * (TH + 10) - rolagem, TW, TH);
            if (t.Bottom < area.Y || t.Y > area.Bottom) continue;
            bool on = Cfg.D.Widgets.Contains(w.Id), hov = c.Sobre(t) && c.Sobre(area);
            c.Ret(t, hov ? Color.FromArgb(Math.Min(255, c.T.Card.A + 20), c.T.Card) : c.T.Card, 14);
            if (on) c.Borda(t, c.T.Destaque, 14, 2);
            Mini(w, new RectangleF(t.X + 10, t.Y + 10, t.Width - 20, 50));
            c.Texto(w.Nome, new RectangleF(t.X + 12, t.Y + 66, t.Width - 50, 20), 14, null, P.Semi, Al.Ini);
            c.Texto(w.Descricao, new RectangleF(t.X + 12, t.Y + 88, t.Width - 24, 16), 11.5f, c.T.Texto2, h: Al.Ini);
            c.Icone(on ? "" : "", new RectangleF(t.Right - 36, t.Y + 64, 24, 24), 13, on ? c.T.Destaque : c.T.Texto2);
            if (hov) c.Dica = w.Descricao;
            if (c.Sobre(area) && c.Clicou(t))
            {
                if (on) Cfg.D.Widgets.Remove(w.Id); else Cfg.D.Widgets.Add(w.Id);
                Cfg.Salvar(); Doca.Atual.Render();
            }
        }
        c.G.Restore(st);
        if (lista.Count == 0) c.Texto("Nenhum widget encontrado", area, 14, c.T.Texto2);
    }

    // Miniatura do widget como fica no dock (sem reagir ao mouse), reduzida se não couber.
    void Mini(Widget w, RectangleF q)
    {
        var (m, k, d) = (c.Mouse, c.Clique, c.Dica); c.Mouse = new(-1e4f, -1e4f); c.Clique = null;
        float s = Math.Min(1, q.Width / (w.Largura + 12)), larg = (w.Largura + 12) * s;
        var st = c.G.Save();
        c.G.SetClip(q, CombineMode.Intersect);
        c.G.TranslateTransform(q.X + (q.Width - larg) / 2, q.Y + (q.Height - 56 * s) / 2); c.G.ScaleTransform(s, s);
        c.Ret(new RectangleF(0, 0, w.Largura + 12, 56), c.T.Fundo, 16);
        if (w.Cartao) c.Cartao(new RectangleF(6, 6, w.Largura, 44));
        try { w.Desenhar(c, new RectangleF(6, 6, w.Largura, 44)); } catch { }
        c.G.Restore(st); (c.Mouse, c.Clique, c.Dica) = (m, k, d);
    }
}

// ===================== Configurações (botão direito › Configurações…) =====================
class Ajustes : Janela
{
    static Ajustes inst;
    public static void Mostrar() { if (inst == null || inst.IsDisposed) { inst = new Ajustes(); inst.Show(); } inst.Activate(); }
    // Chamado pela rede (fora da thread da janela) quando a lista de colegas muda.
    public static void Atualizar() { try { var j = inst; if (j != null && !j.IsDisposed && j.IsHandleCreated) j.BeginInvoke(j.Render); } catch { } }
    public static volatile string NomeColegas = Cfg.Ler("colegas.nome", Colegas.Limpo(Environment.UserName));
    const string RUN = @"Software\Microsoft\Windows\CurrentVersion\Run";
    protected override SizeF Tamanho() => new(560, 786);
    int aba;

    // Aba Dock: aparência dos apps e da barra (lido pelo Apps e pela Doca)
    void DesenharDock(RectangleF r)
    {
        float y = 70;
        void Opcao(string rot, string chave, string[] nomes, float[] vals, float padrao)
        {
            float v = Cfg.Ler(chave, padrao);
            Segmentado(rot, nomes, Array.FindIndex(vals, x => Math.Abs(x - v) < 0.01f), i => { Cfg.Por(chave, vals[i]); Doca.Atual.Atualizar(); }, ref y);
        }
        void Chave(string rot, string chave, bool padrao)
        {
            bool v = Cfg.Ler(chave, padrao); Rotulo(rot, y + 6);
            var sw = new RectangleF(r.Right - 74, y, 50, 28);
            c.Ret(sw, v ? Ctx.Verde : Color.FromArgb(60, c.T.Texto), 14); c.Circulo(new RectangleF(v ? sw.Right - 25 : sw.X + 3, sw.Y + 3, 22, 22), Color.White);
            if (c.Clicou(sw)) { Cfg.Por(chave, !v); Doca.Atual.Atualizar(); }
            y += 46;
        }
        Opcao("Tamanho dos ícones", "dock.iconeTam", ["Pequeno", "Médio", "Grande"], [26, 30, 34], 30);
        Opcao("Aumento ao passar o mouse", "dock.aumentoFator", ["Sem", "Médio", "Grande"], [1, 1.53f, 1.8f], 1.53f);
        Opcao("Velocidade do aumento", "dock.aumentoVel", ["Lenta", "Normal", "Rápida"], [0.25f, 0.45f, 0.7f], 0.45f);
        string[] ind = ["ponto", "pontoGrande", "linha"];
        Segmentado("Indicador de app aberto", ["Ponto", "Grande", "Linha"], Array.IndexOf(ind, Cfg.Ler("dock.indicador", "ponto")), i => Cfg.Por("dock.indicador", ind[i]), ref y);
        Opcao("Distância da borda", "dock.distancia", ["Colado", "Normal", "Alto"], [2, 8, 20], 8);
        Opcao("Espaço entre widgets", "dock.espaco", ["Junto", "Normal", "Largo"], [3, 6, 12], 6);
        Opcao("Cantos do dock", "dock.raio", ["Retos", "Normal", "Redondos"], [8, 24, 34], 24);
        Chave("Mostrar o botão Iniciar", "dock.iniciar", true);
        Chave("Travar o dock", "dock.travar", false);
        Rotulo("Cor de destaque", y + 6);
        string[] cores = ["", "#0A84FF", "#BF5AF2", "#FF375F", "#FF9F0A", "#30D158", "#8E8E93"];
        var atual = Cfg.Ler("dock.cor", "");
        for (int i = 0; i < cores.Length; i++)
        {
            var q = new RectangleF(r.Right - 24 - (cores.Length - i) * 32, y + 2, 26, 26);
            if (cores[i] == "") { c.Circulo(q, Tema.Todos.First(t => t.Nome == Cfg.D.Tema).Destaque); c.Texto("A", q, 11, Color.White, P.Negrito); }   // A = a do tema
            else c.Circulo(q, ColorTranslator.FromHtml(cores[i]));
            if (cores[i] == atual) c.Borda(RectangleF.Inflate(q, 3, 3), c.T.Texto, 16, 2);
            if (c.Clicou(q)) { Cfg.Por("dock.cor", cores[i]); Tema.Cor = cores[i] == "" ? null : ColorTranslator.FromHtml(cores[i]); Doca.Atual.Atualizar(); }
        }
    }

    protected override void Desenhar(RectangleF r)
    {
        Moldura(r, "Configurações");
        for (int i = 0; i < 2; i++)                                                  // abas: Geral | Dock
        {
            var q = new RectangleF(r.Right - 236 + i * 88, 20, 84, 28);
            c.Ret(q, i == aba ? c.T.Destaque : c.T.Hover, 14); c.Texto(i == 0 ? "Geral" : "Dock", q, 13, i == aba ? c.SobreDestaque : c.T.Texto);
            if (c.Clicou(q)) aba = i;
        }
        if (aba == 1) { DesenharDock(r); return; }
        float y = 70;
        Rotulo("Aparência", y); y += 26;
        for (int i = 0; i < Tema.Todos.Length; i++)
        {
            var t = Tema.Todos[i]; var q = new RectangleF(24 + i * 86, y, 80, 82); bool sel = t.Nome == Cfg.D.Tema;
            c.Ret(q, Color.FromArgb(120, 90, 110, 160), 12);                       // "papel de parede" atrás da amostra
            var dock = new RectangleF(q.X + 10, q.Y + 14, q.Width - 20, 26); c.Ret(dock, t.Fundo, 10); c.Borda(dock, t.Borda, 10);
            c.Ret(new RectangleF(dock.X + 5, dock.Y + 5, 26, 16), t.Card, 5);
            c.Ret(new RectangleF(dock.X + 36, dock.Y + 9, 30, 4), t.Texto, 2); c.Ret(new RectangleF(dock.X + 36, dock.Y + 15, 18, 3), t.Texto2, 2);
            c.Texto(t.Nome, new RectangleF(q.X, q.Y + 52, q.Width, 20), 11.5f, Color.White, P.Semi);
            if (sel) c.Borda(q, c.T.Destaque, 12, 2.5f);
            if (c.Clicou(q)) { Cfg.D.Tema = t.Nome; Cfg.Salvar(); AplicarVidro(); Doca.Atual.Atualizar(); }
        }
        y += 100;
        Segmentado("Tamanho do dock", ["P", "M", "G"], Cfg.D.Tamanho, i => { Cfg.D.Tamanho = i; Doca.Atual.Atualizar(); }, ref y);
        Segmentado("Desfoque do vidro", ["Fraco", "Médio", "Forte"], Cfg.Ler("vidro.desfoque", 1), i => { Cfg.Por("vidro.desfoque", i); Doca.Atual.Atualizar(); }, ref y);
        Segmentado("Escuridão do vidro", ["Claro", "Médio", "Escuro"], Cfg.Ler("vidro.veu", 1), i => { Cfg.Por("vidro.veu", i); Doca.Atual.Atualizar(); }, ref y);
        Segmentado("Relógio", ["24 horas", "12 horas"], Cfg.D.H12 ? 1 : 0, i => Cfg.D.H12 = i == 1, ref y);
        Segmentado("Posição", ["Embaixo", "No topo"], Cfg.D.Topo ? 1 : 0, i => { Cfg.D.Topo = i == 1; Doca.Atual.Atualizar(); }, ref y);
        bool auto = Registry.CurrentUser.OpenSubKey(RUN)?.GetValue("Dock") != null;
        Rotulo("Iniciar com o Windows", y + 6);
        var sw = new RectangleF(r.Right - 74, y, 50, 28);
        c.Ret(sw, auto ? Ctx.Verde : Color.FromArgb(60, c.T.Texto), 14); c.Circulo(new RectangleF(auto ? sw.Right - 25 : sw.X + 3, sw.Y + 3, 22, 22), Color.White);
        if (c.Clicou(sw))
        {
            using var k = Registry.CurrentUser.CreateSubKey(RUN);
            if (auto) k.DeleteValue("Dock", false); else k.SetValue("Dock", $"\"{Application.ExecutablePath}\"");
        }
        y += 50;
        Rotulo("Notas com colegas", y); y += 28;
        c.Texto("Seu nome", new RectangleF(24, y, 120, 36), 13, h: Al.Ini);
        var nome = c.Entrada(new RectangleF(150, y, r.Width - 174, 36), "nome", "Seu nome", out bool ok, NomeColegas);
        if (ok && Colegas.Limpo(nome) != "") { NomeColegas = Colegas.Limpo(nome); Cfg.Por("colegas.nome", NomeColegas); }
        y += 48;
        var etapa = Pareamento.Atual; var outro = Pareamento.OutroNome;
        if (etapa != Pareamento.Etapa.Nenhuma)
        {
            var q = new RectangleF(24, y, r.Width - 48, 112); c.Ret(q, c.T.Card, 12);
            c.Texto(etapa == Pareamento.Etapa.Conectando ? $"Conectando com {outro}…" : $"Parear com {outro}", new RectangleF(q.X + 16, q.Y + 10, q.Width - 32, 22), 13.5f, null, P.Semi, Al.Ini);
            if (etapa != Pareamento.Etapa.Conectando)
            {
                c.Texto(Pareamento.Codigo, new RectangleF(q.X + 16, q.Y + 36, 220, 40), 28, null, P.Semi, Al.Ini);
                c.Texto(etapa == Pareamento.Etapa.Esperando ? $"Esperando {outro} confirmar…"
                    : Pareamento.OutroConfirmou ? $"{outro} já confirmou. Confira o código e confirme." : $"Confira se o mesmo código aparece na tela de {outro}.",
                    new RectangleF(q.X + 16, q.Y + 82, q.Width - 32, 20), 12, c.T.Texto2, h: Al.Ini);
            }
            if (BotaoTexto(new RectangleF(q.Right - 104, q.Y + 42, 88, 30), "Cancelar", false)) Pareamento.Cancelar();
            if (etapa == Pareamento.Etapa.Codigo && BotaoTexto(new RectangleF(q.Right - 200, q.Y + 42, 88, 30), "Confirmar", true)) Pareamento.Confirmar();
        }
        else
        {
            if (Pareamento.Resultado != "") { c.Texto(Pareamento.Resultado, new RectangleF(24, y, r.Width - 48, 18), 12.5f, c.T.Texto2, h: Al.Ini); y += 26; }
            var online = Colegas.Online; var pares = Pareamento.Pares;
            var soltos = online.Where(k => !pares.Any(p => p.Id == k.Id)).ToList();
            if (online.Count == 0 && pares.Count == 0) c.Texto("Ninguém na rede agora.", new RectangleF(24, y, 300, 18), 12.5f, c.T.Texto2, h: Al.Ini);
            int total = pares.Count + soltos.Count, cabem = Math.Max(1, (int)((r.Bottom - 66 - y) / 30)), mostrar = total > cabem ? cabem - 1 : total, n = 0;
            void Linha(string nome, string info, string botao, Action acao)
            {
                if (n++ >= mostrar) return;
                c.Texto(nome, new RectangleF(24, y, r.Width - 290, 26), 13, h: Al.Ini);
                c.Texto(info, new RectangleF(r.Width - 262, y, 140, 26), 12, c.T.Texto2, h: Al.Fim);
                if (BotaoTexto(new RectangleF(r.Width - 112, y, 88, 26), botao, false)) acao();
                y += 30;
            }
            foreach (var p in pares) { var k = online.FirstOrDefault(o => o.Id == p.Id); Linha(k?.Nome ?? p.Nome, k != null ? "Na rede" : "Fora da rede", "Remover", () => Pareamento.Remover(p.Id)); }
            foreach (var k in soltos) Linha(k.Nome, k.Ip, "Parear", () => Pareamento.Parear(k));
            if (mostrar < total) c.Texto($"e mais {total - mostrar}", new RectangleF(24, y, 300, 18), 12, c.T.Texto2, h: Al.Ini);
        }
        c.Texto("Arraste um widget no dock para mudar a ordem.", new RectangleF(24, r.Bottom - 58, r.Width - 48, 18), 12, c.T.Texto2, h: Al.Ini);
        c.Texto("Arraste um espaço vazio do dock para cima para levá-lo ao topo.", new RectangleF(24, r.Bottom - 38, r.Width - 48, 18), 12, c.T.Texto2, h: Al.Ini);
    }


    void Segmentado(string rotulo, string[] ops, int sel, Action<int> mudar, ref float y)
    {
        Rotulo(rotulo, y + 7);
        float w = 82, x = 533 - w * ops.Length;
        c.Ret(new RectangleF(x - 3, y - 3, w * ops.Length + 6, 34), c.T.Hover, 10);
        for (int i = 0; i < ops.Length; i++)
        {
            var q = new RectangleF(x + i * w, y, w, 28);
            if (i == sel) c.Ret(q, c.T.Destaque, 8);
            c.Texto(ops[i], q, 13, i == sel ? c.SobreDestaque : c.T.Texto);
            if (c.Clicou(q) && i != sel) { mudar(i); Cfg.Salvar(); Doca.Atual.Render(); }
        }
        y += 48;
    }
}

// ===================== Menu do botão direito, no tema do dock =====================
class MenuDock : Camada
{
    readonly (string t, string ic, Action a)[] itens; readonly Point onde;
    public static void Mostrar(Point tela, params (string, string, Action)[] itens) { var m = new MenuDock(tela, itens); m.Show(); m.Activate(); }
    public MenuDock(Point p, (string, string, Action)[] i) { onde = p; itens = i; }
    protected override bool UsaTamanhoDoDock => false;
    protected override SizeF Tamanho() => new(210, 12 + itens.Length * 36);
    protected override Point Posicao(Size px)
    {
        var s = Screen.PrimaryScreen.Bounds;
        return new(Math.Clamp(onde.X - px.Width / 2, s.Left + 8, s.Right - px.Width - 8), Cfg.D.Topo ? onde.Y + 14 : onde.Y - px.Height - 14);
    }
    protected override void Desenhar(RectangleF r)
    {
        c.Ret(r, c.T.Painel, 14); c.Borda(RectangleF.Inflate(r, -0.5f, -0.5f), c.T.Borda, 14);
        for (int i = 0; i < itens.Length; i++)
        {
            var q = new RectangleF(6, 6 + i * 36, r.Width - 12, 36); var a = itens[i].a;
            if (c.Botao(q, null, 8)) BeginInvoke(() => { Close(); a(); });   // fecha e age no mesmo passo (fechar antes descartava a ação)
            c.Icone(itens[i].ic, q with { Width = 36 }, 14);
            c.Texto(itens[i].t, new RectangleF(q.X + 38, q.Y, q.Width - 40, q.Height), 13.5f, h: Al.Ini);
        }
    }
    protected override void OnDeactivate(EventArgs e) { base.OnDeactivate(e); Fechar(); }
}
