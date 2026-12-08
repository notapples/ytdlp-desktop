using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace YtDlpDesktop;

internal sealed class EngineWindow : Window
{
    private readonly ComboBox engines = new();
    private readonly TextBox arguments = MultiLine(106);
    private readonly TextBox input = MultiLine(62);
    private readonly TextBox output = MultiLine(140);
    private readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap };
    private readonly Button run = new() { Content = "_Run" };
    private readonly Button help = new() { Content = "Engine _help" };
    private readonly Button check = new() { Content = "Check companion tools" };
    private readonly Button stop = new() { Content = "_Stop" };
    private readonly string folder;
    private CancellationTokenSource? operation;
    private bool closeWhenFinished;

    internal EngineWindow(MainWindow parent, DownloadEngine engine, string folder)
    {
        Owner = parent;
        this.folder = folder;
        Title = "Advanced options · yt-dlp Desktop";
        Width = 760;
        Height = 650;
        MinWidth = 560;
        MinHeight = 520;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = parent.Background;
        Foreground = parent.Foreground;
        FontFamily = parent.FontFamily;
        FontSize = parent.FontSize;
        foreach (var key in new[] { typeof(Button), typeof(TextBox), typeof(TextBlock), typeof(ComboBox), typeof(ComboBoxItem) })
            Resources.Add(key, parent.FindResource(key));
        run.Style = (Style)parent.FindResource("Primary");
        engines.ItemsSource = Tools.Engines;
        engines.SelectedIndex = (int)engine;
        engines.SelectionChanged += (_, _) => Refresh();
        output.IsReadOnly = true;
        output.FontFamily = new FontFamily("Consolas");
        output.HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;
        output.TextWrapping = TextWrapping.NoWrap;
        System.Windows.Automation.AutomationProperties.SetName(arguments, "Engine arguments, one argument per line");
        System.Windows.Automation.AutomationProperties.SetName(input, "Optional standard input");
        System.Windows.Automation.AutomationProperties.SetName(output, "Engine output");
        System.Windows.Automation.AutomationProperties.SetName(engines, "Engine");

        var shell = new DockPanel { Margin = new Thickness(22) };
        var editor = new StackPanel();
        DockPanel.SetDock(editor, Dock.Top);
        shell.Children.Add(editor);
        editor.Children.Add(new TextBlock { Text = "Engine and options", FontSize = 21, FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, 8) });
        editor.Children.Add(engines);
        editor.Children.Add(new TextBlock
        {
            Text = "Enter one argument per line, including each value and URL. Spaces inside a value are kept.",
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 5)
        });
        editor.Children.Add(arguments);
        editor.Children.Add(new Expander { Header = "Optional standard input", Foreground = Foreground,
            Content = input, Margin = new Thickness(0, 8, 0, 0) });
        var actions = new WrapPanel { Margin = new Thickness(0, 10, 0, 8) };
        foreach (Button button in new[] { run, stop, help, check })
        {
            button.Margin = new Thickness(0, 0, 7, 4);
            actions.Children.Add(button);
        }
        editor.Children.Add(actions);
        editor.Children.Add(status);
        shell.Children.Add(output);
        output.Margin = new Thickness(0, 8, 0, 0);
        Content = shell;

        run.Click += async (_, _) =>
        {
            string[] values = arguments.Text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
            if (values.Length == 0)
            {
                status.Text = "Enter engine arguments or open Engine help.";
                return;
            }
            await RunAsync(token => ExecuteAsync(values, input.Text, token));
        };
        help.Click += async (_, _) => await RunAsync(token => ExecuteAsync(["--help"], null, token));
        check.Click += async (_, _) => await RunAsync(async token =>
        {
            await Tools.CheckCompanionsAsync(folder, Report, token);
            return "Finished checking FFmpeg, FFprobe and Deno.";
        });
        stop.Click += (_, _) =>
        {
            operation?.Cancel();
            status.Text = "Stopping…";
            Refresh();
        };
        Refresh();
    }

    private DownloadEngine Engine => ((EngineChoice)engines.SelectedItem).Value;

    private async Task<string> ExecuteAsync(string[] values, string? standardInput, CancellationToken token)
    {
        int code = await Tools.RunEngineAsync(Engine, folder, values, standardInput, Report, token);
        return $"{Tools.Label(Engine)} exited with code {code}.";
    }

    private async Task RunAsync(Func<CancellationToken, Task<string>> execute)
    {
        if (operation is not null)
            return;
        using var cancellation = new CancellationTokenSource();
        operation = cancellation;
        status.Text = "Running…";
        output.Clear();
        Refresh();
        try
        {
            Directory.CreateDirectory(folder);
            status.Text = await execute(cancellation.Token);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            status.Text = "Stopped.";
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or Win32Exception)
        {
            status.Text = exception.Message;
        }
        finally
        {
            operation = null;
            Refresh();
            if (closeWhenFinished)
                Close();
        }
    }

    private void Report(string line)
    {
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (output.Text.Length > 180000)
            {
                output.Select(0, 20000);
                output.SelectedText = "";
            }
            output.AppendText(line + Environment.NewLine);
            output.ScrollToEnd();
        }));
    }

    private void Refresh()
    {
        bool idle = operation is null;
        bool installed = File.Exists(Tools.Executable(Engine));
        run.IsEnabled = help.IsEnabled = idle && installed;
        engines.IsEnabled = arguments.IsEnabled = input.IsEnabled = check.IsEnabled = idle;
        stop.IsEnabled = !idle && operation?.IsCancellationRequested == false;
        if (idle && !installed && output.Text.Length == 0)
            status.Text = $"Locate {Tools.Label(Engine)} in Tool paths to use its options.";
        else if (idle && status.Text.StartsWith("Locate ", StringComparison.Ordinal))
            status.Text = "";
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (operation is null)
            return;
        e.Cancel = true;
        closeWhenFinished = true;
        operation.Cancel();
    }

    private static TextBox MultiLine(double minHeight) => new()
    {
        AcceptsReturn = true, MinHeight = minHeight, TextWrapping = TextWrapping.Wrap,
        VerticalContentAlignment = VerticalAlignment.Top, VerticalScrollBarVisibility = ScrollBarVisibility.Auto
    };
}
