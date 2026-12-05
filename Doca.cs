class Doca : Camada
{
    public static Doca Atual;
    const float ALT = 56, PAD = 6, GAP = 6, MARGEM = 6;
    const int WM_APPBAR = 0x0400 + 77;
    readonly List<(Widget w, RectangleF q)> layout = new();
    readonly System.Windows.Forms.Timer timer = new() { Interval = 1000 };
    nint me, tray; int estadoOriginal, idxDown = -1; bool restaurado, arrastando, movendo; PointF? pDown;
    Painel painel;

    public Doca()
    {
        Atual = this; Text = "Dock";
        timer.Tick += (_, _) => Tick();
    }

    protected override bool SemFoco => true;
    static IEnumerable<Widget> Ativos() => Cfg.D.Widgets.Select(Widget.Achar).Where(w => w != null);
    const float BOTAO_ATUALIZAR = 40;
    static bool MostrarAtualizar => Atualizacao.Nova != null;
    protected override SizeF Tamanho() => new(Math.Max(60, PAD * 2 + Ativos().Sum(w => w.Largura + GAP) - GAP + (MostrarAtualizar ? BOTAO_ATUALIZAR + GAP : 0)), ALT);
    protected override Point Posicao(Size px)
    {
        var s = Screen.PrimaryScreen.Bounds; int m = (int)(MARGEM * E);
        return new(s.Left + (s.Width - px.Width) / 2, Cfg.D.Topo ? s.Top + m : s.Bottom - m - px.Height);
    }

    // aplica tema/tamanho/posição depois de mudar as configurações
    public void Atualizar() { AplicarVidro(); Reservar(); Render(); }

    protected override void Desenhar(RectangleF r)
    {
        c.Ret(r, c.T.Fundo, 18); c.Borda(RectangleF.Inflate(r, -0.5f, -0.5f), c.T.Borda, 18);
        layout.Clear(); float x = PAD;
        foreach (var w in Ativos()) { layout.Add((w, new RectangleF(x, PAD, w.Largura, ALT - 2 * PAD))); x += w.Largura + GAP; }
        string remover = null;                                                    // com o seletor aberto, o "−" tem prioridade
        if (Seletor.Aberto) foreach (var (w, q) in layout) if (c.Clicou(Selo(q))) remover = w.Id;
        foreach (var (w, q) in layout)
        {
            if (!w.RealceProprio && c.Sobre(q) && !arrastando) c.Ret(q, c.T.Hover, 12);
            try { w.Desenhar(c, q); } catch { }
            if (c.Sobre(q) && c.Dica == null) c.Dica = w.Dica;
            if (Seletor.Aberto) { var b = Selo(q); c.Circulo(b, Ctx.Vermelho); c.Texto("−", b, 14, Color.White, P.Negrito); }
        }
        if (remover != null) { Cfg.D.Widgets.Remove(remover); Cfg.Salvar(); Pedir(); }
        if (MostrarAtualizar)                                                    // versão nova: botão no fim do dock, atualiza no clique
        {
            var q = new RectangleF(x, PAD, BOTAO_ATUALIZAR, ALT - 2 * PAD);
            c.Ret(q, c.Sobre(q) ? Color.FromArgb(230, c.T.Destaque) : c.T.Destaque, 12);
            c.Texto(Atualizacao.Trabalhando ? "…" : "↑", q, 18, Color.White, P.Semi);
            if (c.Sobre(q)) c.Dica = Atualizacao.Trabalhando ? Atualizacao.Estado : $"Versão nova do Dock ({Atualizacao.Nova?.Numero}): clique para atualizar.";
            if (c.Clicou(q) && !Atualizacao.Trabalhando) _ = Atualizacao.Atualizar();
        }
    }
    static RectangleF Selo(RectangleF q) => new(q.Right - 12, q.Y - 5, 16, 16);

    protected override void NaoConsumido(PointF p, MouseButtons b)
    {
        int i = layout.FindIndex(l => l.q.Contains(p));
        if (b == MouseButtons.Right)
        {
            (string, string, Action)[] itens = [("Widgets…", "", Seletor.Mostrar), ("Configurações…", "", Ajustes.Mostrar), ("Sair", "", Close)];
            if (Atualizacao.Nova is { } v && !Atualizacao.Trabalhando) itens = [($"Atualizar para a {v.Numero}", "", () => _ = Atualizacao.Atualizar()), .. itens];
            MenuDock.Mostrar(Cursor.Position, itens); return;
        }
        if (b != MouseButtons.Left || i < 0) return;
        var (w, q) = layout[i];
        if (w.Painel != SizeF.Empty) AbrirPainel(w, q); else try { w.Acao(); } catch { }
    }

    void AbrirPainel(Widget w, RectangleF q)
    {
        if (painel != null && !painel.IsDisposed) { bool mesmo = painel.Wd == w; painel.Close(); painel = null; if (mesmo) return; }
        var a = new Rectangle(Left + (int)(q.X * E), Top + (int)(q.Y * E), (int)(q.Width * E), (int)(q.Height * E));
        painel = new Painel(w, a, Cfg.D.Topo); painel.Show(); painel.Activate();
    }

    // ---------- arrastar: widget muda de lugar; espaço vazio move o dock para o topo/base ----------
    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        pDown = new PointF(e.X / E, e.Y / E); idxDown = layout.FindIndex(l => l.q.Contains(pDown.Value));
    }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (e.Button != MouseButtons.Left || pDown is not PointF d) return;
        var m = new PointF(e.X / E, e.Y / E);
        if (!arrastando && !movendo && Math.Abs(m.X - d.X) + Math.Abs(m.Y - d.Y) > 8) { if (idxDown >= 0) arrastando = true; else movendo = true; }
        if (!arrastando) return;
        int alvo = idxDown;
        if (idxDown + 1 < layout.Count && m.X > layout[idxDown + 1].q.X + layout[idxDown + 1].q.Width / 2) alvo = idxDown + 1;
        if (idxDown > 0 && m.X < layout[idxDown - 1].q.X + layout[idxDown - 1].q.Width / 2) alvo = idxDown - 1;
        if (alvo == idxDown) return;
        var ids = Cfg.D.Widgets; string a = layout[idxDown].w.Id, b = layout[alvo].w.Id;
        ids.Remove(a); ids.Insert(ids.IndexOf(b) + (alvo > idxDown ? 1 : 0), a);
        idxDown = alvo; Render();
    }
    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (arrastando || movendo)
        {
            if (movendo) { Cfg.D.Topo = Cursor.Position.Y < Screen.PrimaryScreen.Bounds.Height / 2; Reservar(); }
            arrastando = movendo = false; pDown = null; Cfg.Salvar(); Render(); return;
        }
        pDown = null; base.OnMouseUp(e);
    }

    // ---------- barra do Windows / AppBar ----------
    static W.APPBARDATA Abd(nint h) => new() { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<W.APPBARDATA>(), hWnd = h };
    int AltReservada => (int)((ALT + 2 * MARGEM) * E);

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        me = Handle;
        tray = W.FindWindow("Shell_TrayWnd", null);
        var d = Abd(tray); estadoOriginal = (int)W.SHAppBarMessage(4, ref d);   // ABM_GETSTATE
        OcultarBarra();
        var s = Screen.PrimaryScreen.Bounds;
        Bandeja.Iniciar(new Rectangle(s.Left, Cfg.D.Topo ? s.Top : s.Bottom - AltReservada, s.Width, AltReservada));
        Tick(); timer.Start();
    }

    void OcultarBarra()
    {
        tray = Bandeja.Real();
        var d = Abd(tray); d.lParam = 1; W.SHAppBarMessage(10, ref d);         // ABM_SETSTATE: auto-ocultar
        W.ShowWindow(tray, 0);
        d = Abd(me); d.uCallbackMessage = WM_APPBAR; W.SHAppBarMessage(0, ref d); // ABM_NEW
        Reservar();
    }

    void Reservar()                                                               // janelas maximizadas não cobrem o dock
    {
        if (me == 0) return;
        var s = Screen.PrimaryScreen.Bounds; int h = AltReservada; var d = Abd(me); d.uEdge = Cfg.D.Topo ? 1u : 3u;
        d.rc = new W.RECT { L = s.Left, R = s.Right, T = Cfg.D.Topo ? s.Top : s.Bottom - h, B = Cfg.D.Topo ? s.Top + h : s.Bottom };
        W.SHAppBarMessage(2, ref d);
        if (Cfg.D.Topo) d.rc.B = d.rc.T + h; else d.rc.T = d.rc.B - h;
        W.SHAppBarMessage(3, ref d);
    }

    public void RestaurarBarra()
    {
        if (restaurado || me == 0) return; restaurado = true;
        Bandeja.Parar();
        var d = Abd(me); W.SHAppBarMessage(1, ref d);                           // ABM_REMOVE
        d = Abd(tray); d.lParam = estadoOriginal; W.SHAppBarMessage(10, ref d);
        W.ShowWindow(tray, 5);
        Cfg.Gravar();
    }

    protected override void OnFormClosed(FormClosedEventArgs e) { RestaurarBarra(); base.OnFormClosed(e); }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_APPBAR && m.WParam == 1 || m.Msg == 0x7E) Reservar();   // ABN_POSCHANGED / mudança de resolução
        if (m.Msg == WM_APPBAR && m.WParam == 2) W.ShowWindow(Handle, m.LParam != 0 ? 0 : 4); // tela cheia: some e volta
        if (m.Msg == W.TaskbarCreated && me != 0) OcultarBarra();                 // Explorer reiniciou
        base.WndProc(ref m);
    }

    void Tick()
    {
        if (W.IsWindowVisible(tray)) W.ShowWindow(tray, 0);                     // o Explorer às vezes mostra de novo
        Bandeja.Manter();
        foreach (var w in Ativos()) try { w.Tick(); } catch { }
        Render(); Cfg.Gravar();
    }
}
