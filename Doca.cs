class Doca : Camada
{
    public static Doca Atual;
    const float ALT = 68, PAD = 12;                                              // mais alta, como o dock do Mac (widgets continuam com 44)
    static float GAP = 6, MARGEM = 8, RAIO = 24; static bool travado;             // ajustáveis em Configurações > Dock
    static void LerAjustes() { GAP = Cfg.Ler("dock.espaco", 6f); MARGEM = Cfg.Ler("dock.distancia", 8f); RAIO = Cfg.Ler("dock.raio", 24f); travado = Cfg.Ler("dock.travar", false); }
    static readonly HashSet<string> ContaEmJogo = ["tempo_tela", "linha_do_dia", "pomodoro", "timer", "cronometro", "automacoes"];   // seguem contando em tela cheia
    const int WM_APPBAR = 0x0400 + 77;
    readonly List<(Widget w, RectangleF q)> layout = new();
    readonly System.Windows.Forms.Timer timer = new() { Interval = 1000 };
    nint me, tray; int estadoOriginal, idxDown = -1; bool restaurado, arrastando, movendo; PointF? pDown; Widget item;
    public static readonly HashSet<nint> Atencao = new();                         // janelas piscando (pedindo atenção)
    static readonly int SHELLHOOK = W.RegisterWindowMessage("SHELLHOOK");
    Painel painel;

    public Doca()
    {
        Atual = this; Text = "Dock"; LerAjustes();
        timer.Tick += (_, _) => Tick();
        foto.Tick += (_, _) => Fotografar();
    }

    protected override bool SemFoco => true;
    static IEnumerable<Widget> Ativos() => Cfg.D.Widgets.Select(Widget.Achar).Where(w => w != null);
    protected override SizeF Tamanho() => new(Math.Max(60, PAD * 2 + Ativos().Sum(w => w.Largura + GAP) - GAP), ALT);
    protected override Point Posicao(Size px)
    {
        var s = Screen.PrimaryScreen.Bounds; int m = (int)(MARGEM * E);
        return new(s.Left + (s.Width - px.Width) / 2, Cfg.D.Topo ? s.Top + m : s.Bottom - m - px.Height);
    }

    // aplica tema/tamanho/posição depois de mudar as configurações
    public void Atualizar() { LerAjustes(); AplicarVidro(); Reservar(); EsquecerVidro(); Render(); }

    // Vidro próprio, como o dock do Mac: uma foto da faixa da tela atrás do dock (papel de parede, mesmo animado), reduzida = desfocada.
    // Não usa o desfoque do Windows, que neste PC pinta preto atrás da janela. A foto pega a largura toda da tela, então abrir e fechar
    // apps não pede outra; só refaz quando o papel de parede, a altura/posição do dock ou o tema mudam — assim quase não pisca em gravações.
    [System.Runtime.InteropServices.DllImport("user32")] static extern bool SetWindowDisplayAffinity(nint h, uint a);
    Bitmap vidro; Rectangle faixa; bool telaCheia;
    readonly System.Windows.Forms.Timer foto = new() { Interval = 40 };
    readonly System.Drawing.Imaging.ImageAttributes espelhar = Espelhar();
    static System.Drawing.Imaging.ImageAttributes Espelhar() { var a = new System.Drawing.Imaging.ImageAttributes(); a.SetWrapMode(System.Drawing.Drawing2D.WrapMode.TileFlipXY); return a; }
    Rectangle TelaDoDock() { var t = Tamanho(); var px = new Size((int)Math.Ceiling(t.Width * E), (int)Math.Ceiling(t.Height * E)); return new(Posicao(px), px); }
    Rectangle Faixa() { var t = TelaDoDock(); var s = Screen.PrimaryScreen.Bounds; return new(s.Left, t.Y, s.Width, t.Height); }
    void EsquecerVidro() { vidro?.Dispose(); vidro = null; }
    protected override bool Pausado => telaCheia;                                     // jogo/vídeo em tela cheia: não desenha nada

    void PedirFoto()                                                                  // some só das capturas de tela por um instante e fotografa
    {
        if (!IsHandleCreated || telaCheia || foto.Enabled || c.T.Vidro == 0) return;
        SetWindowDisplayAffinity(Handle, 0x11); foto.Start();
    }
    void Fotografar()
    {
        foto.Stop();
        try
        {
            var f = Faixa();
            using var cheia = new Bitmap(f.Width, f.Height);
            using (var g = Graphics.FromImage(cheia)) g.CopyFromScreen(f.Location, Point.Empty, f.Size);
            int k = new[] { 14, 28, 48 }[Math.Clamp(Cfg.Ler("vidro.desfoque", 1), 0, 2)];   // quanto menor a foto, mais desfocado
            var p = new Bitmap(Math.Max(4, f.Width / k), Math.Max(3, f.Height / k));
            using (var g = Graphics.FromImage(p)) { g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBilinear; g.DrawImage(cheia, 0, 0, p.Width, p.Height); }
            EsquecerVidro(); vidro = p; faixa = f;
        }
        catch { }
        SetWindowDisplayAffinity(Handle, 0); Render();
    }

    protected override void Desenhar(RectangleF r)
    {
        if (c.T.Vidro > 0 && vidro != null)                                           // vidro: o que está atrás, desfocado, por baixo do véu
            using (var p = Ctx.Caminho(r, RAIO))
            {
                var t = TelaDoDock(); float k = (float)vidro.Width / faixa.Width;      // só o pedaço da faixa que fica atrás do dock
                var st = c.G.Save(); c.G.SetClip(p);
                c.G.DrawImage(vidro, Rectangle.Round(r), (t.X - faixa.X) * k, 0, t.Width * k, vidro.Height, GraphicsUnit.Pixel, espelhar);
                c.G.Restore(st);
            }
        var veu = c.T.Vidro > 0 ? new[] { 0.55f, 1f, 1.5f }[Math.Clamp(Cfg.Ler("vidro.veu", 1), 0, 2)] : 1f;   // escuridão do vidro
        c.Ret(r, Color.FromArgb((int)Math.Min(255, c.T.Fundo.A * veu), c.T.Fundo), RAIO);
        if (c.T.Vidro > 0)                                                            // brilho do vidro: claro em cima, some no meio
            using (var p = Ctx.Caminho(r, RAIO)) using (var b = new System.Drawing.Drawing2D.LinearGradientBrush(r, Color.FromArgb(22, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), 90f)) c.G.FillPath(b, p);
        c.Borda(RectangleF.Inflate(r, -0.5f, -0.5f), c.T.Borda, RAIO);
        layout.Clear(); float x = PAD;
        foreach (var w in Ativos()) { layout.Add((w, new RectangleF(x, PAD, w.Largura, ALT - 2 * PAD))); x += w.Largura + GAP; }
        string remover = null;                                                    // com o seletor aberto, o "−" tem prioridade
        if (Seletor.Aberto) foreach (var (w, q) in layout) if (c.Clicou(Selo(q))) remover = w.Id;
        foreach (var (w, q) in layout)
        {
            if (w.Cartao) c.Cartao(q);                                                 // cada widget no seu card de vidro
            if (!w.RealceProprio && c.Sobre(q) && !arrastando) c.Ret(q, c.T.Hover, 12);
            try { w.Desenhar(c, q); } catch { }
            if (c.Sobre(q) && c.Dica == null) c.Dica = w.Dica;
            if (Seletor.Aberto) { var b = Selo(q); c.Circulo(b, Ctx.Vermelho); c.Texto("−", b, 14, Color.White, P.Negrito); }
        }
        if (remover != null) { Cfg.D.Widgets.Remove(remover); Cfg.Salvar(); Pedir(); }
    }
    static RectangleF Selo(RectangleF q) => new(q.Right - 12, q.Y - 5, 16, 16);

    protected override void NaoConsumido(PointF p, MouseButtons b)
    {
        int i = layout.FindIndex(l => l.q.Contains(p));
        if (b == MouseButtons.Right) { MenuDock.Mostrar(Cursor.Position, ("Widgets…", "", Seletor.Mostrar), ("Configurações…", "", Ajustes.Mostrar), ("Sair", "", Close)); return; }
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
        if (!arrastando && !movendo && item == null && (!travado || Seletor.Aberto) && Math.Abs(m.X - d.X) + Math.Abs(m.Y - d.Y) > 8)
        {
            if (idxDown >= 0 && layout[idxDown].w.ArrastarItem(d)) item = layout[idxDown].w;   // o widget arrasta o próprio item
            else if (idxDown >= 0) arrastando = true; else movendo = true;
        }
        if (item != null) { item.Arrastando(m); Render(); return; }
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
        if (item != null)                                                             // soltou um item: longe do dock = tirar
        {
            var m = new PointF(e.X / E, e.Y / E);
            item.SoltouItem(m, m.Y < -40 || m.Y > ALT + 40); item = null; pDown = null; Cfg.Salvar(); Render(); return;
        }
        if (arrastando || movendo)
        {
            if (movendo) { Cfg.D.Topo = Cursor.Position.Y < Screen.PrimaryScreen.Bounds.Height / 2; Reservar(); }
            arrastando = movendo = false; pDown = null; Cfg.Salvar(); Render(); return;
        }
        pDown = null; base.OnMouseUp(e);
    }

    // ---------- arquivos e apps arrastados do Explorador (Apps fixa; Lixeira recicla) ----------
    (Widget w, PointF p) SobArraste(DragEventArgs e)
    {
        var p = PointToClient(new Point(e.X, e.Y)); var q = new PointF(p.X / E, p.Y / E);
        int i = layout.FindIndex(l => l.q.Contains(q)); return (i >= 0 ? layout[i].w : null, q);
    }
    protected override void OnDragEnter(DragEventArgs e) { base.OnDragEnter(e); OnDragOver(e); }
    protected override void OnDragOver(DragEventArgs e)
    { base.OnDragOver(e); e.Effect = e.Data.GetDataPresent(DataFormats.FileDrop) && SobArraste(e).w != null ? DragDropEffects.Link : DragDropEffects.None; }
    protected override void OnDragDrop(DragEventArgs e)
    {
        base.OnDragDrop(e); var (w, p) = SobArraste(e);
        if (w != null && e.Data.GetData(DataFormats.FileDrop) is string[] a) try { if (w.Soltar(a, p)) { Cfg.Salvar(); Render(); } } catch { }
    }

    // ---------- barra do Windows / AppBar ----------
    static W.APPBARDATA Abd(nint h) => new() { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<W.APPBARDATA>(), hWnd = h };
    int AltReservada => (int)((ALT + 2 * MARGEM) * E);

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        me = Handle;
        W.RegisterShellHookWindow(me);                                                // avisos de janelas: piscar, ativar, fechar
        AllowDrop = true;                                                             // arrastar arquivos e apps para o dock
        tray = W.FindWindow("Shell_TrayWnd", null);
        var d = Abd(tray);
        // se a última sessão não devolveu a barra (ex.: PC desligado com o dock aberto), usa o estado guardado, não o atual
        estadoOriginal = Cfg.Ler("barra.ativa", false) ? Cfg.Ler("barra.estado", 0) : (int)W.SHAppBarMessage(4, ref d);
        Cfg.Por("barra.estado", estadoOriginal); Cfg.Por("barra.ativa", true); Cfg.Gravar();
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
        Cfg.Por("barra.ativa", false); Cfg.Gravar();
    }

    protected override void OnFormClosed(FormClosedEventArgs e) { RestaurarBarra(); base.OnFormClosed(e); }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_APPBAR && m.WParam == 1 || m.Msg == 0x7E) Reservar();   // ABN_POSCHANGED / mudança de resolução
        if (m.Msg == WM_APPBAR && m.WParam == 2)                                      // tela cheia: some, para de desenhar e devolve memória
        {
            telaCheia = m.LParam != 0; W.ShowWindow(Handle, telaCheia ? 0 : 4);
            if (telaCheia) { GC.Collect(); W.SetProcessWorkingSetSize(-1, -1, -1); } else Render();
        }
        if (m.Msg == 0x1A && m.WParam == 0x14 || m.Msg == 0x7E) EsquecerVidro();       // papel de parede ou resolução mudou: nova foto
        if (m.Msg == W.TaskbarCreated && me != 0 && !restaurado) OcultarBarra();  // Explorer reiniciou
        if (m.Msg == SHELLHOOK)                                                       // app piscando na barra: pede atenção; ativado: para
        {
            int cod = (int)m.WParam;
            if (cod == 0x8006) Atencao.Add(m.LParam); else if (cod is 4 or 0x8004 or 2) Atencao.Remove(m.LParam);
            if (cod is 0x8006 or 4 or 0x8004) Pedir();
        }
        if (m.Msg == 0x16 && m.WParam != 0) RestaurarBarra();                      // Windows desligando: devolve a barra antes
        base.WndProc(ref m);
    }

    void Tick()
    {
        if (W.IsWindowVisible(tray)) W.ShowWindow(tray, 0);                     // o Explorer às vezes mostra de novo
        Bandeja.Manter();
        foreach (var w in Ativos()) if (!telaCheia || ContaEmJogo.Contains(w.Id)) try { w.Tick(); } catch { }   // Modo Jogo: só o que conta tempo
        if (vidro == null || faixa != Faixa()) PedirFoto();                           // vidro: nova foto só quando a faixa muda
        Render(); Cfg.Gravar();
        // a cada minuto parado (mouse fora e nada aberto), devolve ao Windows a memória que não está em uso
        if (++segundos % 60 == 0 && c.Mouse.X < -1000 && Application.OpenForms.Count == 1)
        { GC.Collect(); GC.WaitForPendingFinalizers(); W.SetProcessWorkingSetSize(-1, -1, -1); }
    }
    int segundos;
}
