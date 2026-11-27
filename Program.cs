static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        if (args.Length > 1 && args[0] == "--previa") { Previa.Gerar(args[1], args[2..]); return; }
        using var mutex = new Mutex(true, "Dock_Unico", out bool primeiro);
        if (!primeiro) return;
        ApplicationConfiguration.Initialize();
        var dock = new Doca();
        Application.ThreadException += (_, _) => { };                          // um erro pontual não derruba o dock
        AppDomain.CurrentDomain.UnhandledException += (_, _) => dock.RestaurarBarra();
        Application.Run(dock);
    }
}
