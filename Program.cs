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
        bool existingProfile = File.Exists(Path.Combine(Tools.DataDirectory, "settings.json"));
        using var window = new MainWindow();
        if (args is ["--finish-update", ..])
            window.Shown += async (_, _) => await AppUpdate.FinishAsync(args);
        window.Shown += (_, _) =>
        {
            if (ReleaseHistory.RecordLaunch(Tools.DataDirectory, AppUpdate.Current, existingProfile,
                args is ["--finish-update", _, _]))
                HistoryWindow.Open(window, updated: true);
        };
        Application.Run(window);
    }
}
