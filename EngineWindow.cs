using System.ComponentModel;

namespace YtDlpDesktop;

internal sealed class EngineWindow : Form
{
    private readonly ComboBox engines = Ui.Select("Engine");
    private readonly TextBox arguments = Ui.Input("Engine arguments, one per line", multiline: true);
    private readonly TextBox stdin = Ui.Input("Optional standard input", multiline: true);
    private readonly TextBox output = Ui.Input("Engine output", multiline: true);
    private readonly Label status = Ui.Label("");
    private readonly Button run = Ui.Button("Run", primary: true);
    private readonly Button help = Ui.Button("Show tool options");
    private readonly Button check = Ui.Button("Check installed tools");
    private readonly Button stop = Ui.Button("Stop");
    private readonly string folder;
    private readonly Queue<string> pending = new();
    private readonly System.Windows.Forms.Timer timer = new() { Interval = 140 };
    private CancellationTokenSource? operation;
    private bool closeRequested;

    internal EngineWindow(DownloadEngine engine, string folder)
    {
        this.folder = folder;
        Ui.Style(this);
        TitleInit();
        Ui.Fill(engines, Tools.Engines, (int)engine);
        engines.SelectedIndexChanged += (_, _) => RefreshActions();
        output.ReadOnly = true;
        output.WordWrap = false;
        output.ScrollBars = ScrollBars.Both;
        output.Font = new Font("Consolas", 10);
        var table = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(18), ColumnCount = 1, RowCount = 9 };
        table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var intro = Ui.Label("For normal downloads, use Download options. Here you can run a tool once.\n" +
            "Try --version to see its version. Only run options you trust. They can change files.", muted: true);
        intro.Margin = new Padding(3, 0, 3, 10);
        table.Controls.Add(intro, 0, 0);
        foreach (int height in new[] { 25, 36, 26, 90, 26, 56, 50 })
            table.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
        table.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        table.Controls.Add(Ui.Label("Choose a tool"), 0, 1);
        table.Controls.Add(engines, 0, 2);
        table.Controls.Add(Ui.Label("Enter each option, value or link on its own line, without quotes"), 0, 3);
        table.Controls.Add(arguments, 0, 4);
        table.Controls.Add(Ui.Label("Extra text for the tool (leave blank unless it asks for input)"), 0, 5);
        table.Controls.Add(stdin, 0, 6);
        table.Controls.Add(Ui.Row(run, stop, help, check), 0, 7);
        var results = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2 };
        results.RowStyles.Add(new RowStyle(SizeType.Absolute, 25));
        results.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        results.Controls.Add(status, 0, 0);
        results.Controls.Add(output, 0, 1);
        table.Controls.Add(results, 0, 8);
        output.Dock = arguments.Dock = stdin.Dock = DockStyle.Fill;
        engines.Dock = DockStyle.Top;
        Controls.Add(table);
        timer.Tick += (_, _) => FlushOutput();
        Disposed += (_, _) => timer.Dispose();

        run.Click += async (_, _) =>
        {
            var args = arguments.Text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
            if (args.Length == 0)
            {
                status.Text = "Enter an option or click Show tool options.";
                return;
            }
            await RunAsync(token => Execute(args, stdin.Text, token));
        };
        help.Click += async (_, _) => await RunAsync(token => Execute(["--help"], null, token));
        check.Click += async (_, _) => await RunAsync(async token =>
        {
            await Tools.CheckCompanionsAsync(folder, Report, token);
            return "Finished checking FFmpeg, FFprobe, and Deno.";
        });
        stop.Click += (_, _) => { operation?.Cancel(); RefreshActions(); };
        RefreshActions();
    }

    private void TitleInit()
    {
        Text = "Run a tool directly (advanced)";
        ClientSize = new Size(760, 610);
        MinimumSize = new Size(660, 540);
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = false;
        ShowInTaskbar = false;
    }

    private DownloadEngine Engine => (DownloadEngine)Math.Max(0, engines.SelectedIndex);

    private async Task<string> Execute(string[] args, string? input, CancellationToken token)
    {
        int code = await Tools.RunEngineAsync(Engine, folder, args, input, Report, token);
        return $"{Tools.Label(Engine)} exited with code {code}.";
    }

    private async Task RunAsync(Func<CancellationToken, Task<string>> execute)
    {
        if (operation is not null)
            return;
        using var cancellation = new CancellationTokenSource();
        operation = cancellation;
        output.Clear();
        status.Text = "Running…";
        timer.Start();
        RefreshActions();
        try
        {
            Directory.CreateDirectory(folder);
            status.Text = await execute(cancellation.Token);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { status.Text = "Stopped."; }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or Win32Exception)
        { status.Text = exception.Message; }
        finally
        {
            timer.Stop();
            FlushOutput();
            operation = null;
            RefreshActions();
            if (closeRequested)
                Close();
        }
    }

    private void Report(string line)
    {
        lock (pending)
        {
            if (pending.Count == 512)
                pending.Dequeue();
            pending.Enqueue(line.Length <= 2000 ? line : line[..2000]);
        }
    }

    private void FlushOutput()
    {
        string[] lines;
        lock (pending)
        {
            if (pending.Count == 0)
                return;
            lines = pending.ToArray();
            pending.Clear();
        }
        if (output.TextLength > 160000)
        {
            output.Select(0, output.TextLength - 80000);
            output.SelectedText = "";
        }
        output.AppendText(string.Join(Environment.NewLine, lines) + Environment.NewLine);
    }

    private void RefreshActions()
    {
        bool idle = operation is null;
        bool installed = Tools.IsReady(Engine);
        run.Enabled = help.Enabled = idle && installed;
        engines.Enabled = stdin.Enabled = arguments.Enabled = check.Enabled = idle;
        stop.Enabled = !idle && operation?.IsCancellationRequested == false;
        if (idle && !installed && output.TextLength == 0)
            status.Text = $"Locate {Tools.Label(Engine)} in Tool paths to run it.";
        else if (idle && installed && status.Text.StartsWith("Locate ", StringComparison.Ordinal))
            status.Text = "";
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        base.OnFormClosing(e);
        if (operation is null)
            return;
        e.Cancel = true;
        closeRequested = true;
        operation.Cancel();
    }
}
