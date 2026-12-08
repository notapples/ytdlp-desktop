using System.Diagnostics;
using System.Globalization;

namespace YtDlpDesktop;

internal sealed class MainWindow : Form
{
    private static readonly Color Ink = Color.FromArgb(28, 38, 49);
    private static readonly Color Muted = Color.FromArgb(76, 93, 106);
    private static readonly Color Accent = Color.FromArgb(17, 101, 89);
    private readonly TextBox link = new() { PlaceholderText = "https://.", Dock = DockStyle.Fill };
    private readonly ComboBox format = new() { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
    private readonly CheckBox playlist = new() { Text = "Download playlist when linked", AutoSize = true, Anchor = AnchorStyles.Left };
    private readonly TextBox folder = new() { ReadOnly = true, Dock = DockStyle.Fill };
    private readonly Button paste = MakeButton("&Paste");
    private readonly Button browse = MakeButton("&Browse.");
    private readonly Button openFolder = MakeButton("Open &folder");
    private readonly Button setup = MakeButton("Set up &tools");
    private readonly Button download = MakeButton("&Download", primary: true);
    private readonly Button cancel = MakeButton("&Cancel");
    private readonly Label status = MakeLabel("Set up tools to get started.");
    private readonly ProgressBar progress = new() { Dock = DockStyle.Fill, Height = 12 };
    private readonly RichTextBox log = new()
    {
        ReadOnly = true, Dock = DockStyle.Fill, DetectUrls = false, BackColor = Color.White,
        Font = new Font("Consolas", 10), ForeColor = Ink, BorderStyle = BorderStyle.FixedSingle
    };
    private CancellationTokenSource? active;
    private bool closeWhenFinished;

    internal MainWindow()
    {
        Text = "yt-dlp Desktop";
        Font = new Font("Segoe UI", 10);
        ForeColor = Ink;
        BackColor = Color.FromArgb(244, 248, 247);
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(740, 560);
        MinimumSize = new Size(655, 510);
        AutoScaleMode = AutoScaleMode.Font;
        AcceptButton = download;
        CancelButton = cancel;

        format.Items.AddRange(["Best available video", "Video � up to 1080p", "Video � up to 720p", "Audio � MP3"]);
        format.SelectedIndex = 0;
        folder.Text = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        link.AccessibleName = "Media link";
        format.AccessibleName = "Format";
        folder.AccessibleName = "Save to";
        progress.AccessibleName = "Download progress";
        log.AccessibleName = "Activity log";

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 8, Padding = new Padding(24, 16, 24, 18)
        };
        foreach (int height in new[] { 62, 60, 60, 60, 53, 28, 18 })
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        Controls.Add(layout);

        var heading = MakeLabel("yt-dlp Desktop");
        heading.ForeColor = Ink;
        heading.Font = new Font(Font.FontFamily, 24, FontStyle.Bold);
        heading.AccessibleRole = AccessibleRole.StaticText;
        layout.Controls.Add(heading, 0, 0);
        layout.Controls.Add(Field("Media link", link, paste), 0, 1);
        layout.Controls.Add(Field("Format", format, playlist), 0, 2);
        layout.Controls.Add(Field("Save to", folder, browse, openFolder), 0, 3);
        layout.Controls.Add(Buttons(), 0, 4);
        layout.Controls.Add(status, 0, 5);
        layout.Controls.Add(progress, 0, 6);
        layout.Controls.Add(log, 0, 7);

        paste.Click += (_, _) =>
        {
            try
            {
                if (Clipboard.ContainsText())
                    link.Text = Clipboard.GetText().Trim();
                link.Focus();
            }
            catch (System.Runtime.InteropServices.ExternalException exception) { ShowError(exception.Message); }
        };
        browse.Click += (_, _) =>
        {
            using var picker = new FolderBrowserDialog { SelectedPath = folder.Text, Description = "Choose a download folder" };
            if (picker.ShowDialog(this) == DialogResult.OK)
                folder.Text = picker.SelectedPath;
        };
        openFolder.Click += (_, _) =>
        {
            try
            {
                Directory.CreateDirectory(folder.Text);
                Process.Start(new ProcessStartInfo(folder.Text) { UseShellExecute = true })?.Dispose();
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
            {
                ShowError(exception.Message);
            }
        };
        setup.Click += async (_, _) => await RunAsync("Setting up tools.", async token =>
        {
            await Tools.SetUpAsync(Report, token);
            return "Tools are ready.";
        });
        download.Click += async (_, _) => await DownloadAsync();
        cancel.Click += (_, _) =>
        {
            if (active is null)
                return;
            cancel.Enabled = false;
            status.Text = "Cancelling.";
            active.Cancel();
        };
        FormClosing += (_, eventArgs) =>
        {
            if (active is null)
                return;
            eventArgs.Cancel = true;
            closeWhenFinished = true;
            active.Cancel();
        };
        if (Tools.Ready)
            status.Text = "Ready to download.";
        RefreshButtons();
    }

    private async Task DownloadAsync()
    {
        if (!Uri.TryCreate(link.Text.Trim(), UriKind.Absolute, out Uri? url)
            || url.Scheme is not ("https" or "http") || url.Host.Length == 0)
        {
            status.Text = "Enter a full link beginning with https:// or http://.";
            link.Focus();
            return;
        }

        string destination = folder.Text;
        int? height = format.SelectedIndex switch { 1 => 1080, 2 => 720, _ => null };
        bool audio = format.SelectedIndex == 3;
        bool usePlaylist = playlist.Checked;
        await RunAsync("Starting download.", async token =>
        {
            Directory.CreateDirectory(destination);
            int exitCode = await Tools.DownloadMediaAsync(url, destination, height, audio, usePlaylist, Report, token);
            if (exitCode != 0)
                throw new IOException($"Download failed (yt-dlp exit code {exitCode}). See the activity log.");
            progress.Value = 100;
            return "Download complete.";
        });
    }

    private async Task RunAsync(string startMessage, Func<CancellationToken, Task<string>> operation)
    {
        if (active is not null)
            return;

        using var cancellation = new CancellationTokenSource();
        active = cancellation;
        RefreshButtons();
        log.Clear();
        progress.Value = 0;
        status.Text = startMessage;
        try
        {
            status.Text = await operation(cancellation.Token);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            status.Text = "Cancelled.";
            progress.Value = 0;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
            or HttpRequestException or OperationCanceledException or System.ComponentModel.Win32Exception
            or InvalidDataException)
        {
            ShowError(exception is OperationCanceledException ? "The request timed out. Try again." : exception.Message);
            progress.Value = 0;
        }
        finally
        {
            active = null;
            RefreshButtons();
            if (closeWhenFinished)
                Close();
        }
    }

    private void Report(string message)
    {
        if (InvokeRequired)
        {
            BeginInvoke(() => Report(message));
            return;
        }

        if (message.StartsWith("DESKTOP_PROGRESS|", StringComparison.Ordinal))
        {
            if (active?.IsCancellationRequested != false)
                return;
            string[] fields = message.Split('|');
            if (fields.Length != 4)
                return;
            string percent = fields[1].Trim();
            if (double.TryParse(percent.TrimEnd('%'), NumberStyles.Float, CultureInfo.InvariantCulture, out double value)
                && double.IsFinite(value))
                progress.Value = (int)Math.Clamp(value, 0, 100);
            string detail = string.Join("  �  ", fields.Skip(1).Select(field => field.Trim())
                .Where(field => field.Length > 0 && field is not ("NA" or "Unknown")));
            status.Text = detail.Length > 0 ? $"Downloading  �  {detail}" : "Downloading.";
            return;
        }

        log.AppendText(message + Environment.NewLine);
        if (message.StartsWith("[Merger]", StringComparison.Ordinal)
            || message.StartsWith("[ExtractAudio]", StringComparison.Ordinal))
            status.Text = "Finishing media file.";
    }

    private void ShowError(string message)
    {
        status.Text = message;
        log.AppendText(message + Environment.NewLine);
    }

    private void RefreshButtons()
    {
        bool idle = active is null;
        bool ready = Tools.Ready;
        download.Enabled = idle && ready;
        setup.Enabled = link.Enabled = format.Enabled = playlist.Enabled = paste.Enabled = browse.Enabled = idle;
        cancel.Enabled = !idle;
        setup.Text = ready ? "Update &yt-dlp" : "Set up &tools";
    }

    private FlowLayoutPanel Buttons()
    {
        var row = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, Padding = new Padding(0, 7, 0, 0) };
        row.Controls.AddRange([download, cancel, setup]);
        return row;
    }

    private static TableLayoutPanel Field(string title, Control field, params Control[] actions)
    {
        var row = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = actions.Length + 1, RowCount = 2 };
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        row.RowStyles.Add(new RowStyle(SizeType.Absolute, 22));
        row.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var label = MakeLabel(title);
        row.Controls.Add(label, 0, 0);
        row.SetColumnSpan(label, actions.Length + 1);
        row.Controls.Add(field, 0, 1);
        for (int index = 0; index < actions.Length; index++)
        {
            row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            row.Controls.Add(actions[index], index + 1, 1);
        }
        return row;
    }

    private static Label MakeLabel(string title) => new()
    {
        Text = title, ForeColor = Muted, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft,
        AutoEllipsis = true
    };

    private static Button MakeButton(string title, bool primary = false) => new()
    {
        Text = title, AutoSize = true, Height = 33, FlatStyle = FlatStyle.Flat,
        Padding = new Padding(10, 0, 10, 0),
        BackColor = primary ? Accent : Color.White, ForeColor = primary ? Color.White : Ink
    };
}
