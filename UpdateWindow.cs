using System.ComponentModel;
using System.Net.Http;
using System.Text.Json;

namespace YtDlpDesktop;

internal sealed class UpdateWindow : Form
{
    private readonly ProgressBar bar = new() { Dock = DockStyle.Fill, Visible = false };
    private readonly Label status = Ui.Label("", muted: true);
    private readonly Button check = Ui.Button("Check now");
    private readonly Button install = Ui.Button("Install and restart", primary: true);
    private readonly Button history = Ui.Button("Update history");
    private readonly Button close = Ui.Button("Close");
    private readonly CheckBox automatic = new() { Text = "Check for updates when the app opens", AutoSize = true };
    private readonly bool pendingDownloads;
    private CancellationTokenSource? active;
    private AppRelease? release;
    private bool installing;
    private bool closeRequested;

    internal bool AutomaticChecks => automatic.Checked;
    internal bool Restarting { get; private set; }

    internal UpdateWindow(bool automaticChecks, AppRelease? found, bool pendingDownloads)
    {
        this.pendingDownloads = pendingDownloads;
        release = found;
        Ui.Style(this);
        Text = "App updates";
        ClientSize = new Size(554, 269);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        MinimizeBox = MaximizeBox = false;
        automatic.Checked = automaticChecks;
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 6, Padding = new Padding(16) };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        foreach (int height in new[] { 50, 26, 56, 24, 29, 42 })
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
        var heading = Ui.Label("yt-dlp Desktop updates");
        heading.Font = new Font(Font.FontFamily, 15, FontStyle.Bold);
        history.Click += (_, _) => HistoryWindow.Open(this);
        layout.Controls.Add(Ui.Row(heading, history), 0, 0);
        layout.Controls.Add(Ui.Label($"Installed version {AppUpdate.Current.ToString(3)}", muted: true), 0, 1);
        status.AutoSize = false;
        status.Dock = DockStyle.Fill;
        status.TextAlign = ContentAlignment.MiddleLeft;
        layout.Controls.Add(status, 0, 2);
        layout.Controls.Add(bar, 0, 3);
        layout.Controls.Add(automatic, 0, 4);
        layout.Controls.Add(Ui.Row(check, install, close), 0, 5);
        Controls.Add(layout);

        close.Click += (_, _) =>
        {
            if (active is not null)
            {
                closeRequested = true;
                active.Cancel();
                close.Enabled = false;
                status.Text = "Cancelling…";
            }
            else
            {
                Close();
            }
        };
        CancelButton = close;
        check.Click += async (_, _) => await CheckAsync();
        install.Click += async (_, _) => await InstallAsync();
        if (release is null)
            Shown += async (_, _) => await CheckAsync();
        else
            ShowRelease();
        RefreshActions();
    }

    private Task CheckAsync() => RunAsync(async token =>
    {
        release = await AppUpdate.CheckAsync(token);
        ShowRelease();
    }, "Checking GitHub for updates…");

    private Task InstallAsync()
    {
        if (release is not AppRelease update)
            return Task.CompletedTask;
        if (pendingDownloads)
        {
            status.Text = "Finish or remove queued downloads and clear pasted links before installing the update.";
            return Task.CompletedTask;
        }
        return RunAsync(async token =>
        {
            var progress = new Progress<UpdateProgress>(value =>
            {
                if (active?.Token != token || token.IsCancellationRequested) return;
                status.Text = value.Message;
                bar.Value = value.Percent;
            });
            await AppUpdate.PrepareAndLaunchAsync(update, progress, token);
            Restarting = true;
        }, "Preparing the update…", installUpdate: true);
    }

    private async Task RunAsync(Func<CancellationToken, Task> action, string initial, bool installUpdate = false)
    {
        if (active is not null)
            return;
        using var cancellation = new CancellationTokenSource();
        active = cancellation;
        bar.Value = 0;
        bar.Visible = installUpdate;
        installing = installUpdate;
        status.Text = initial;
        RefreshActions();
        try { await action(cancellation.Token); }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { status.Text = "Cancelled."; }
        catch (UnauthorizedAccessException) { status.Text = "The app folder is not writable. Move the executable to a writable folder to update."; }
        catch (IOException error) { status.Text = error.Message; }
        catch (Exception error) when (error is HttpRequestException or OperationCanceledException or JsonException or Win32Exception
            or InvalidDataException or InvalidOperationException)
        {
            status.Text = "The update could not be checked or started. Try again in a moment.";
        }
        finally
        {
            active = null;
            bar.Visible = false;
            installing = false;
            RefreshActions();
            if (Restarting || closeRequested)
                Close();
        }
    }

    private void ShowRelease() => status.Text = release is AppRelease update
        ? update.Delta is AppRelease patch
            ? $"Version {update.Version.ToString(3)} · {patch.Size / 1048576.0:F2} MB patch ({update.Size / 1048576.0:F1} MB full fallback)."
            : $"Version {update.Version.ToString(3)} · {update.Size / 1048576.0:F1} MB full update."
        : "You’re on the latest version.";

    private void RefreshActions()
    {
        history.Enabled = !installing;
        check.Enabled = active is null;
        install.Enabled = active is null && release is not null;
        close.Enabled = active?.IsCancellationRequested != true;
        close.Text = installing ? "Cancel update" : "Close";
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (active is not null)
        {
            e.Cancel = true;
            closeRequested = true;
            active.Cancel();
            RefreshActions();
        }
        base.OnFormClosing(e);
    }
}
