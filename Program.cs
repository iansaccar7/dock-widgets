static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        // O Dock.exe novo, aberto pelo antigo para se instalar por cima dele: não abre o dock nem mexe na barra do Windows.
        if (args.Length > 2 && args[0] == "--instalar" && int.TryParse(args[2], out int pid)) { Atualizacao.Instalar(args[1], pid); return; }
        if (args.Length > 1 && args[0] == "--previa") { Previa.Gerar(args[1], args[2..]); return; }
        using var mutex = new Mutex(true, "Dock_Unico", out bool primeiro);
        if (!primeiro) return;
        ApplicationConfiguration.Initialize();
        var id = Cfg.Ler("colegas.id", "");
        if (id == "") Cfg.Por("colegas.id", id = Guid.NewGuid().ToString("N")[..12]);
        Colegas.Mudou = Ajustes.Atualizar;
        Colegas.Iniciar(id, () => Ajustes.NomeColegas);
        Pareamento.Mudou = Ajustes.Atualizar;
        Pareamento.Pedido = () => Doca.Atual?.BeginInvoke(Ajustes.Mostrar);   // pedido de pareamento abre as Configurações
        Pareamento.Iniciar(id, () => Ajustes.NomeColegas);
        NotasColegas.Iniciar(id);
        NotasColegas.Mudou = NotasJanela.Atualizar;
        NotasColegas.MostrarJanela = () => Doca.Atual?.BeginInvoke(NotasJanela.Mostrar);   // pedido ou aviso abre a janela das notas
        NotasColegas.Receber = t => Doca.Atual?.BeginInvoke(() => { (Widget.Achar("notas") as Notas)?.Receber(t); Doca.Atual.Render(); });
        Atualizacao.Mudou = Ajustes.Atualizar;
        Atualizacao.Sair = () => Doca.Atual?.BeginInvoke(Doca.Atual.Close);
        Atualizacao.Iniciar();
        var dock = new Doca();
        Application.ThreadException += (_, _) => { };                          // um erro pontual não derruba o dock
        AppDomain.CurrentDomain.UnhandledException += (_, _) => dock.RestaurarBarra();
        Application.Run(dock);
    }
}
