namespace YtDlpDesktop;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        if (args is ["--apply-update", ..])
        {
            AppUpdate.Apply(args);
            return;
        }
        ApplicationConfiguration.Initialize();
        using var window = new MainWindow();
        if (args is ["--finish-update", ..])
            window.Shown += async (_, _) => await AppUpdate.FinishAsync(args);
        Application.Run(window);
    }
}
