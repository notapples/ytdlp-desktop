namespace YtDlpDesktop;

internal sealed class ToolSetupWindow : Form
{
    private static readonly string Dismissed = Path.Combine(Tools.DataDirectory, "setup-seen");
    internal static bool ShouldPrompt => !File.Exists(Dismissed)
        && ToolInstaller.Packages.Any(package => !package.Optional && package.Names.Any(name => Tools.FindInstalled(name) is null));

    private readonly Dictionary<ToolInstaller.Package, CheckBox> choices = new();
    private readonly Button download = Ui.Button("Download selected", primary: true);
    private readonly Button browse = Ui.Button("Tool paths / Remove…");
    private readonly Button skip = Ui.Button("Decline");
    private readonly Label status = Ui.Label("Downloads go to your local app data folder.", muted: true);
    private CancellationTokenSource? active;

    private readonly ToolInstaller.Package? requested;

    internal ToolSetupWindow(ToolInstaller.Package? requested = null)
    {
        this.requested = requested;
        Ui.Style(this);
        Text = "Set up download tools";
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        ShowInTaskbar = MinimizeBox = MaximizeBox = false;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        var panel = new FlowLayoutPanel
        {
            AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(20),
            FlowDirection = FlowDirection.TopDown, WrapContents = false
        };
        var title = Ui.Label("Set up download tools");
        title.Font = new Font(Font.FontFamily, 16, FontStyle.Bold);
        panel.Controls.Add(title);
        panel.Controls.Add(Ui.Label("Select the tools you want to install. You can return in Settings → Set up tools."));
        foreach (var package in ToolInstaller.Packages)
        {
            var check = new Ui.OptionCheck { ForeColor = Ui.Ink, AutoSize = true, Margin = new Padding(4, 14, 4, 0) };
            choices.Add(package, check);
            check.CheckedChanged += (_, _) => RefreshButtons();
            panel.Controls.Add(check);
        }
        status.Margin = new Padding(3, 18, 3, 14);
        panel.Controls.Add(status);
        panel.Controls.Add(Ui.Row(browse, skip, download));
        Controls.Add(panel);
        browse.Click += (_, _) =>
        {
            using var paths = new ToolPathsWindow();
            paths.ShowDialog(this);
            Scan();
        };
        skip.Click += (_, _) =>
        {
            if (active is null)
                Close();
            else
                CancelDownload();
        };
        CancelButton = skip;
        skip.DialogResult = DialogResult.None;
        download.Click += async (_, _) => await DownloadAsync();
        FormClosing += (_, e) =>
        {
            if (active is null)
                return;
            e.Cancel = true;
            CancelDownload();
        };
        Scan();
    }

    private void CancelDownload()
    {
        status.Text = "Cancelling…";
        active?.Cancel();
    }

    private bool initialized;

    private void Scan()
    {
        Tools.RefreshDiscovery();
        foreach (var (package, check) in choices)
        {
            var missing = package.Names.Where(name => Tools.FindInstalled(name) is null).ToArray();
            bool found = missing.Length == 0;
            check.Text = found ? $"{package.Label}   ·   {(package.Names.Any(Tools.IsDisabled) ? "Disabled in Tool paths" : "Found")}"
                : package.Optional ? $"{package.Label}   ·   Optional   ·   {package.Repository}"
                : $"{string.Join(" + ", missing)}   ·   {package.Repository}";
            check.Enabled = !found;
            check.Checked = !found && (check.Checked || (!initialized && (requested is null ? !package.Optional : package == requested)));
        }
        initialized = true;
        RefreshButtons();
    }

    private void RefreshButtons()
    {
        int available = choices.Values.Count(check => check.Enabled);
        int selected = choices.Values.Count(check => check.Checked);
        download.Enabled = selected > 0 && active is null;
        download.Text = selected == choices.Count ? "Download all tools"
            : selected == available ? "Download missing tools" : "Download selected";
        skip.Text = active is not null ? "Cancel" : available == 0 ? "Done" : "Decline";
    }

    private async Task DownloadAsync()
    {
        var selected = choices.Where(pair => pair.Value.Checked).Select(pair => pair.Key).ToArray();
        using var cancellation = new CancellationTokenSource();
        active = cancellation;
        browse.Enabled = false;
        foreach (var check in choices.Values)
            check.Enabled = false;
        RefreshButtons();
        try
        {
            foreach (var package in selected)
            {
                status.Text = $"Downloading and verifying {package.Label}…";
                await ToolInstaller.InstallAsync(package, cancellation.Token);
            }
            status.Text = "Selected tools installed.";
        }
        catch (OperationCanceledException)
        {
            status.Text = cancellation.IsCancellationRequested ? "Download cancelled." : "Download timed out. Try again.";
        }
        catch (Exception error)
        {
            status.Text = "Setup interrupted. Retry or choose existing files.";
            MessageBox.Show(this, error.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally
        {
            active = null;
            browse.Enabled = true;
            Scan();
        }
        if (choices.Values.All(check => !check.Enabled))
            Close();
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(Tools.DataDirectory);
            File.WriteAllText(Dismissed, "");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, "Could not save your setup preference. Setup may appear again.");
        }
        base.OnFormClosed(e);
    }
}
