namespace YtDlpDesktop;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        var app = new System.Windows.Application();
        app.Run(new MainWindow());
    }
}
