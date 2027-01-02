using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace YtDlpDesktop;

internal sealed class MainWindow : Form
{
    private sealed record Choice(string Label, string? Value = null, bool Audio = false)
    {
        public override string ToString() => Label;
    }

    private static readonly Choice[] VideoFormats =
    [
        new("Best video"), new("MP4 video", "mp4"), new("WebM video", "webm"), new("MKV video", "mkv"),
        new("MP3 audio", "mp3", true), new("M4A audio", "m4a", true), new("Opus audio", "opus", true),
        new("FLAC audio", "flac", true), new("WAV audio", "wav", true)
    ];
    private static readonly Choice[] MusicFormats =
    [
        new("MP3", "mp3", true), new("M4A", "m4a", true), new("Opus", "opus", true),
        new("FLAC", "flac", true), new("WAV", "wav", true), new("Ogg Vorbis", "ogg", true)
    ];
    private static readonly Choice[] VideoQualities =
    [
        new("Best available"), new("Up to 4K", "2160"), new("Up to 1440p", "1440"), new("Up to 1080p", "1080"),
        new("Up to 720p", "720"), new("Up to 480p", "480"), new("Up to 360p", "360"),
        new("Up to 240p", "240"), new("Up to 144p", "144")
    ];
    private static readonly Choice[] AudioQualities =
    [
        new("Best available"), new("320 kbps", "320"), new("256 kbps", "256"), new("192 kbps", "192"),
        new("128 kbps", "128"), new("96 kbps", "96"), new("64 kbps", "64")
    ];

    private readonly TextBox links = Ui.Input("Links, one per line", multiline: true);
    private readonly ComboBox mode = Ui.Select("Download type");
    private readonly ComboBox format = Ui.Select("Format");
    private readonly ComboBox quality = Ui.Select("Quality");
    private readonly ComboBox streamQuality = Ui.Select("Stream quality");
    private readonly Button findStreams = Ui.Button("Find qualities");
    private readonly Button watch = Ui.Button("Watch in VLC");
    private Control? liveQualityField;
    private CancellationTokenSource? streamLookup;
    private readonly RecordingHistory recordingHistory = new(Path.Combine(Tools.DataDirectory, "recordings.json"));
    private readonly DownloadHistory downloadHistory = new(Tools.DataDirectory);
    private readonly Label linkHint = Ui.Label("", muted: true);
    private readonly Label formatLabel = Ui.Label("Format");
    private readonly Label qualityLabel = Ui.Label("Resolution");
    private readonly TextBox folder = Ui.Input("Save folder");
    private readonly CheckBox reviewTags = new() { Text = "Review music tags before downloading", AutoSize = true };
    private readonly Label status = Ui.Label("", muted: true);
    private readonly Label counter = Ui.Label("", muted: true);
    private readonly Label empty = Ui.Label("Your queue is empty", muted: true);
    private readonly Button download = Ui.Button("Download now", primary: true);
    private readonly Button clipButton = Ui.Button("Clip…");
    private ClipRange? clip;
    private void SetClip(ClipRange? value)
    {
        clip = value;
        clipButton.Text = value is null ? "Clip…" : $"Clip {value.Label}";
    }

    private readonly Button add = Ui.Button("Add to queue");
    private readonly Button start = Ui.Button("Start queue");
    private readonly Button stop = Ui.Button("Stop queue");
    private readonly Button retry = Ui.Button("Retry");
    private readonly Button remove = Ui.Button("Remove");
    private readonly Button open = Ui.Button("Show files");
    private readonly Button details = Ui.Button("Activity");
    private readonly Button clear = Ui.Button("Clear completed");
    private readonly Button savedTags = Ui.Button("Saved tags");
    private readonly Button settingsMenu = Ui.Button("Settings");
    private readonly Button updates = Ui.Button("Check for updates");
    private readonly DataGridView queue = new QueueGrid();
    private readonly List<DownloadJob> jobs = [];
    private readonly Dictionary<DownloadEngine, FormatPreference> profiles;
    private readonly System.Windows.Forms.Timer outputTimer = new() { Interval = 220 };
    private readonly Dictionary<DownloadJob, MessageBuffer> active = new();
    private DesktopSettings settings;
    private DownloadEngine currentEngine = DownloadEngine.Video;
    private CancellationTokenSource? operation;
    private bool updatingControls;
    private bool closeRequested;
    private AppRelease? availableUpdate;
    private readonly CancellationTokenSource updateCheck = new();

    // Buffer each control independently. Compositing the entire native tree
    // makes caret and grid paints redraw unrelated controls.
    private sealed class MainLayout : TableLayoutPanel
    {
        public MainLayout() => DoubleBuffered = true;
    }

    private sealed class QueueGrid : DataGridView
    {
        public QueueGrid() => DoubleBuffered = true;
    }

    // Windows temporarily gives a minimized form a zero-sized client area.
    // Keep the existing layout until the final restore bounds are available.
    private bool layoutPaused;

    protected override void OnResize(EventArgs e)
    {
        if (WindowState == FormWindowState.Minimized && !layoutPaused)
        {
            SuspendLayout();
            layoutPaused = true;
        }
        base.OnResize(e);
        if (layoutPaused && WindowState != FormWindowState.Minimized)
        {
            layoutPaused = false;
            ResumeLayout(true);
        }
    }

    internal MainWindow()
    {
        Ui.Style(this);
        Text = "yt-dlp Desktop";
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(1020, 710);
        MinimumSize = new Size(840, 670);
        settings = DesktopSettings.Load();
        profiles = settings.Profiles ?? new Dictionary<DownloadEngine, FormatPreference>
        {
            [Enum.IsDefined((DownloadEngine)settings.Engine) ? (DownloadEngine)settings.Engine : DownloadEngine.Video] =
                new(settings.Format, settings.Quality)
        };
        Tools.LoadLinks(settings.EnginePaths, settings.DisabledTools);
        folder.Text = settings.Folder;
        folder.ReadOnly = true;
        folder.Dock = DockStyle.Fill;
        Ui.Fill(mode, ["Automatic", "Video / audio · yt-dlp", "Spotify music · spotDL", "Images · gallery-dl", "Live · Streamlink"],
            settings.Mode ?? (settings.Engine == 0 ? 0 : settings.Engine + 1));
        Ui.Fill(streamQuality, StreamQualities(["best", "worst"]), 0);
        jobs.AddRange(recordingHistory.Load());
        SetFormatControls();
        var layout = new MainLayout
        {
            Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Padding = new Padding(24, 16, 24, 12)
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 66));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
        layout.SuspendLayout();
        layout.Controls.Add(Header(), 0, 0);

        var body = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Margin = Padding.Empty };
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        body.RowStyles.Add(new RowStyle(SizeType.Absolute, 294));
        body.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        body.SuspendLayout();
        body.Controls.Add(LinkCard(), 0, 0);
        body.Controls.Add(QueueCard(), 0, 1);
        layout.Controls.Add(body, 0, 1);
        status.Dock = DockStyle.Fill;
        status.AutoSize = false;
        status.AutoEllipsis = true;
        status.TextAlign = ContentAlignment.MiddleLeft;
        status.Margin = new Padding(4, 4, 4, 0);
        layout.Controls.Add(status, 0, 2);
        Controls.Add(layout);
        body.ResumeLayout(false);
        layout.ResumeLayout(true);

        folder.TextChanged += (_, _) => UpdateLinkHint();
        links.TextChanged += (_, _) =>
        {
            streamLookup?.Cancel();
            Ui.Fill(streamQuality, StreamQualities(["best", "worst"]), 0);
            UpdateInput();
        };
        links.KeyDown += async (_, e) =>
        {
            if (e.KeyCode != Keys.Enter || e.Shift || e.Alt)
                return;
            e.SuppressKeyPress = true;
            await AddAndMaybeStartAsync(true);
        };
        mode.SelectedIndexChanged += (_, _) =>
        {
            streamLookup?.Cancel();
            UpdateInput();
        };
        findStreams.Click += async (_, _) => await FindStreamsAsync();
        watch.Click += async (_, _) => await WatchStreamAsync();
        format.SelectedIndexChanged += (_, _) =>
        {
            if (!updatingControls)
                SetQualityControls(0);
        };
        add.Click += async (_, _) => await AddAndMaybeStartAsync(false);
        download.Click += async (_, _) => await AddAndMaybeStartAsync(true);
        start.Click += async (_, _) => await RunQueueAsync();
        stop.Click += (_, _) => { operation?.Cancel(); Say("Stopping active downloads…"); RefreshButtons(); };
        retry.Click += async (_, _) =>
        {
            if (Selected is not DownloadJob job || !CanRetry(job))
                return;
            if (job.Options.Engine == DownloadEngine.Live)
            {
                var retryJob = new DownloadJob(job.Uri, job.Options);
                jobs.Add(retryJob);
                RefreshQueue();
                await RunQueueAsync(retryJob);
                return;
            }
            job.State = JobState.Queued;
            job.Percent = 0;
            job.Detail = job.Options.Summary;
            RefreshQueue();
            Say("Placed back in the queue.");
            await RunQueueAsync();
        };
        remove.Click += (_, _) =>
        {
            if (Selected is DownloadJob job && !active.ContainsKey(job))
            {
                jobs.Remove(job);
                RefreshQueue();
                if (job.Options.Engine == DownloadEngine.Live)
                    SaveRecordingHistory();
            }
        };
        clear.Click += (_, _) =>
        {
            jobs.RemoveAll(job => job.State == JobState.Complete);
            RefreshQueue();
            SaveRecordingHistory();
        };
        details.Click += (_, _) => ShowActivity();
        open.Click += (_, _) => ShowFiles();
        savedTags.Click += (_, _) =>
        {
            using var editor = new MusicTagsWindow();
            editor.ShowDialog(this);
        };
        updates.Click += (_, _) => OpenUpdates();
        outputTimer.Tick += (_, _) =>
        {
            outputTimer.Stop();
            foreach (var (job, buffer) in active)
                DrainOutput(job, buffer);
        };
        Disposed += ReleaseResources;
        void ReleaseResources(object? sender, EventArgs e)
        {
            Disposed -= ReleaseResources;
            outputTimer.Dispose();
            updateCheck.Cancel();
            updateCheck.Dispose();
        }
        Shown += async (_, _) =>
        {
            if (ToolSetupWindow.ShouldPrompt)
                ShowToolSetup();
            links.Focus();
            if (settings.CheckUpdatesOnStartup)
                await CheckUpdatesOnStartupAsync(updateCheck.Token);
        };
        UpdateInput();
        RefreshQueue();
    }

    private void ShowToolSetup(ToolInstaller.Package? requested = null)
    {
        using var dialog = new ToolSetupWindow(requested);
        dialog.ShowDialog(this);
        Tools.RefreshDiscovery();
        SaveSettings();
        UpdateInput();
        RefreshQueue();
    }

    private Control Header()
    {
        var bar = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Margin = Padding.Empty };
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var heading = Ui.Label("yt-dlp Desktop");
        heading.Font = new Font(Font.FontFamily, 22, FontStyle.Bold);
        heading.Margin = new Padding(0);
        var mark = new PictureBox { Size = new Size(36, 36), SizeMode = PictureBoxSizeMode.Zoom,
            Margin = new Padding(0, 0, 12, 0), TabStop = false };
        if (Icon is Icon appIcon)
        {
            var image = appIcon.ToBitmap();
            mark.Image = image;
            mark.Disposed += (_, _) => image.Dispose();
        }
        var brand = Ui.Row(mark, heading);
        brand.Anchor = AnchorStyles.Left;
        bar.Controls.Add(brand, 0, 0);
        var menu = new ContextMenuStrip
        {
            BackColor = Ui.Surface, ForeColor = Ui.Ink, Font = Font,
            ShowImageMargin = false, ShowCheckMargin = false, Renderer = new Ui.SettingsRenderer()
        };
        menu.Items.Add("Download options", null, (_, _) =>
        {
            using var dialog = new OptionsWindow(currentEngine, settings, SupportsCover(SelectedFormat?.Value));
            if (dialog.ShowDialog(this) == DialogResult.OK)
            {
                settings = dialog.Settings;
                SaveSettings();
            }
        });
        var limits = new ToolStripMenuItem($"Simultaneous downloads · {settings.DownloadLimit()}");
        limits.DropDown.BackColor = Ui.Surface;
        limits.DropDown.ForeColor = Ui.Ink;
        foreach (int count in Enumerable.Range(1, 10))
        {
            var item = new ToolStripMenuItem(count == 5 ? "5 (default)" : count.ToString())
                { Checked = count == settings.DownloadLimit(), ForeColor = Ui.Ink, BackColor = Ui.Surface };
            item.Click += (_, _) =>
            {
                settings = settings with { SimultaneousDownloads = count };
                foreach (ToolStripMenuItem choice in limits.DropDownItems)
                    choice.Checked = choice == item;
                limits.Text = $"Simultaneous downloads · {count}";
                SaveSettings();
            };
            limits.DropDownItems.Add(item);
        }
        menu.Items.Add(limits);
        menu.Items.Add("Set up tools", null, (_, _) => ShowToolSetup());
        menu.Items.Add("Tool paths", null, (_, _) =>
        {
            using var dialog = new ToolPathsWindow();
            dialog.ShowDialog(this);
            Tools.RefreshDiscovery();
            SaveSettings();
            UpdateInput();
            RefreshQueue();
        });
        menu.Items.Add("Run a tool directly (advanced)", null, (_, _) =>
        {
            using var dialog = new EngineWindow(currentEngine, folder.Text);
            dialog.ShowDialog(this);
        });
        menu.Items.Add("Clear download history…", null, (_, _) =>
        {
            if (MessageBox.Show(this, "Forget previously downloaded links? Your files and queue will stay intact.",
                "Clear download history", MessageBoxButtons.YesNo, MessageBoxIcon.Question,
                MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            try
            {
                downloadHistory.Clear();
                UpdateLinkHint();
                Say("Download history cleared.");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { Say("Could not clear download history.", bad: true); }
        });
        menu.Items.Add("Update history", null, (_, _) => HistoryWindow.Open(this));
        foreach (ToolStripItem item in menu.Items)
            item.Padding = new Padding(10, 7, 10, 7);
        settingsMenu.Click += (_, _) => menu.Show(settingsMenu, new Point(0, settingsMenu.Height));
        Disposed += (_, _) => menu.Dispose();
        var actions = Ui.Row(savedTags, settingsMenu, updates);
        actions.Anchor = AnchorStyles.Right;
        bar.Controls.Add(actions, 1, 0);
        return bar;
    }

    private void OpenUpdates()
    {
        bool pending = jobs.Any(job => job.State is JobState.Queued or JobState.Stopped)
            || !string.IsNullOrWhiteSpace(links.Text);
        using var dialog = new UpdateWindow(settings.CheckUpdatesOnStartup, availableUpdate, pending);
        dialog.ShowDialog(this);
        if (settings.CheckUpdatesOnStartup != dialog.AutomaticChecks)
        {
            settings = settings with { CheckUpdatesOnStartup = dialog.AutomaticChecks };
            SaveSettings();
        }
        if (dialog.Restarting)
            Close();
    }

    private async Task CheckUpdatesOnStartupAsync(CancellationToken token)
    {
        try
        {
            availableUpdate = await AppUpdate.CheckAsync(token);
            if (!token.IsCancellationRequested && availableUpdate is not null)
                updates.Text = "Update available";
        }
        catch (Exception error) when (error is HttpRequestException or IOException or JsonException
            or OperationCanceledException or InvalidOperationException) { }
    }

    private Control LinkCard()
    {
        var card = Card(5);
        card.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
        card.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        card.RowStyles.Add(new RowStyle(SizeType.Absolute, 56));
        card.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
        card.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
        var heading = Ui.Label("Links");
        heading.Font = new Font(Font.FontFamily, 15, FontStyle.Bold);
        heading.Margin = Padding.Empty;
        var linkHeader = new TableLayoutPanel { Dock = DockStyle.Fill, Margin = Padding.Empty, ColumnCount = 2 };
        linkHeader.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        linkHeader.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        linkHeader.Controls.Add(heading, 0, 0);
        card.Controls.Add(linkHeader, 0, 0);
        links.Dock = DockStyle.Fill;
        links.PlaceholderText = "Paste or drop links here, one per line";
        links.AllowDrop = true;
        links.DragEnter += (_, e) => e.Effect = e.Data?.GetDataPresent(DataFormats.UnicodeText) == true
            ? DragDropEffects.Copy : DragDropEffects.None;
        links.DragDrop += (_, e) =>
        {
            if (e.Data?.GetData(DataFormats.UnicodeText) is string text)
                Paste(text);
        };
        card.Controls.Add(Ui.LinkField(links), 0, 1);
        var paste = Ui.Button("Paste links");
        paste.Click += (_, _) =>
        {
            try { if (Clipboard.ContainsText()) Paste(Clipboard.GetText()); }
            catch (ExternalException exception) { Say(exception.Message, bad: true); }
        };
        var options = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, Margin = Padding.Empty };
        liveQualityField = OptionField(Ui.Label("Stream quality"), streamQuality, width: 172);
        findStreams.Margin = watch.Margin = new Padding(3, 17, 5, 0);
        options.Controls.AddRange([OptionField(Ui.Label("Source"), mode, width: 232), OptionField(formatLabel, format),
            OptionField(qualityLabel, quality), reviewTags, liveQualityField, findStreams, watch]);
        reviewTags.Margin = new Padding(10, 24, 0, 0);
        reviewTags.Text = "Review tags";
        options.SizeChanged += (_, _) =>
        {
            int extra = Math.Max(0, options.ClientSize.Width - options.LogicalToDeviceUnits(740));
            mode.Parent!.Width = options.LogicalToDeviceUnits(216) + extra / 3;
            format.Parent!.Width = options.LogicalToDeviceUnits(160) + extra / 3;
            quality.Parent!.Width = options.LogicalToDeviceUnits(170) + extra / 3;
        };
        card.Controls.Add(options, 0, 2);
        card.Controls.Add(FolderRow(), 0, 3);
        var footer = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Margin = Padding.Empty };
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        linkHint.AutoSize = false;
        linkHint.Dock = DockStyle.Fill;
        linkHint.TextAlign = ContentAlignment.MiddleLeft;
        linkHint.AutoEllipsis = true;
        footer.Controls.Add(linkHint, 0, 0);
        paste.Margin = Padding.Empty;
        var preview = Ui.Button("Preview discography");
        preview.Margin = new Padding(0, 0, 8, 0);
        preview.Click += (_, _) => SpotifyCatalog.Preview(this, links.Text);
        linkHeader.Controls.Add(Ui.Row(preview, paste), 1, 0);
        clipButton.Click += (_, _) =>
        {
            using var dialog = new ClipRange.Editor(clip);
            if (dialog.ShowDialog(this) == DialogResult.OK)
                SetClip(dialog.Selection);
        };
        var actions = Ui.Row(clipButton, add, download);
        actions.Anchor = AnchorStyles.Right;
        footer.Controls.Add(actions, 1, 0);
        card.Controls.Add(footer, 0, 4);
        SyncSettingsRows();
        return card;
    }

    private static Control OptionField(Label label, ComboBox selector, int width = 152)
    {
        var field = new TableLayoutPanel { Width = width, Height = 51, ColumnCount = 1, RowCount = 2,
            Margin = new Padding(0, 0, 8, 0) };
        field.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        field.RowStyles.Add(new RowStyle(SizeType.Absolute, 21));
        field.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        selector.Margin = Padding.Empty;
        selector.Dock = DockStyle.Fill;
        field.Controls.Add(label, 0, 0);
        field.Controls.Add(selector, 0, 1);
        return field;
    }

    private Control FolderRow()
    {
        var row = new TableLayoutPanel { ColumnCount = 3, Dock = DockStyle.Fill, Margin = Padding.Empty };
        row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        row.Controls.Add(Ui.Label("Save to"), 0, 0);
        folder.Dock = DockStyle.None;
        folder.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        row.Controls.Add(folder, 1, 0);
        var browse = Ui.Button("Change");
        browse.AccessibleName = "Change download folder";
        var show = Ui.Button("Open folder");
        browse.Click += (_, _) =>
        {
            using var picker = new FolderBrowserDialog { SelectedPath = folder.Text, UseDescriptionForTitle = true,
                Description = "Choose where downloads are saved" };
            if (picker.ShowDialog(this) == DialogResult.OK)
                folder.Text = picker.SelectedPath;
        };
        show.Click += (_, _) => OpenFolder(folder.Text);
        row.Controls.Add(Ui.Row(browse, show), 2, 0);
        return row;
    }

    private Control QueueCard()
    {
        var card = Card(3, Padding.Empty);
        card.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
        card.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        card.RowStyles.Add(new RowStyle(SizeType.Absolute, 43));
        var heading = Ui.Label("Queue");
        heading.Font = new Font(Font.FontFamily, 15, FontStyle.Bold);
        heading.Margin = Padding.Empty;
        var head = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, Margin = Padding.Empty };
        head.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        head.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        head.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        head.Controls.Add(heading, 0, 0);
        counter.Anchor = AnchorStyles.Right;
        head.Controls.Add(counter, 1, 0);
        clear.MinimumSize = new Size(0, 26);
        clear.Padding = new Padding(7, 0, 7, 0);
        clear.Margin = new Padding(8, 0, 0, 2);
        head.Controls.Add(clear, 2, 0);
        head.SizeChanged += (_, _) => counter.Visible = head.ClientSize.Width >= 495;
        card.Controls.Add(head, 0, 0);

        queue.Dock = DockStyle.Fill;
        queue.AccessibleName = "Download queue";
        queue.ReadOnly = queue.VirtualMode = true;
        queue.RowHeadersVisible = queue.AllowUserToAddRows = queue.AllowUserToDeleteRows =
            queue.AllowUserToResizeRows = queue.MultiSelect = false;
        queue.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        queue.BackgroundColor = Ui.Field;
        queue.BorderStyle = BorderStyle.None;
        queue.GridColor = Ui.Line;
        queue.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
        queue.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;
        queue.EnableHeadersVisualStyles = false;
        queue.RowTemplate.Height = 40;
        queue.ColumnHeadersHeight = 30;
        queue.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
        queue.DefaultCellStyle.BackColor = Ui.Field;
        queue.DefaultCellStyle.ForeColor = Ui.Ink;
        queue.DefaultCellStyle.SelectionBackColor = Ui.Selected;
        queue.DefaultCellStyle.SelectionForeColor = Ui.Ink;
        queue.DefaultCellStyle.Padding = new Padding(10, 0, 8, 0);
        queue.ColumnHeadersDefaultCellStyle.BackColor = Ui.Surface;
        queue.ColumnHeadersDefaultCellStyle.ForeColor = Ui.Muted;
        queue.ColumnHeadersDefaultCellStyle.SelectionBackColor = Ui.Surface;
        queue.ColumnHeadersDefaultCellStyle.SelectionForeColor = Ui.Muted;
        queue.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Item", AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill,
            SortMode = DataGridViewColumnSortMode.NotSortable });
        queue.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Source", Width = 126, SortMode = DataGridViewColumnSortMode.NotSortable });
        queue.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Status", Width = 138, SortMode = DataGridViewColumnSortMode.NotSortable });
        queue.CellValueNeeded += (_, e) =>
        {
            if ((uint)e.RowIndex >= (uint)jobs.Count)
                return;
            DownloadJob job = jobs[e.RowIndex];
            e.Value = e.ColumnIndex switch { 0 => job.Options.Clip is { } range ? $"[{range.Label}] {job.Title}" : job.Title, 1 => Tools.Label(job.Options.Engine), _ => JobStatus(job) };
        };
        queue.CellPainting += PaintQueueStatus;
        queue.CellMouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left && e.ColumnIndex == 2 &&
                (uint)e.RowIndex < (uint)jobs.Count && jobs[e.RowIndex].State == JobState.Failed)
                ShowActivity(jobs[e.RowIndex]);
        };
        AttachMediaInspection();
        queue.CellToolTipTextNeeded += (_, e) =>
        {
            if ((uint)e.RowIndex < (uint)jobs.Count && !Inspectable(jobs[e.RowIndex]))
                e.ToolTipText = e.ColumnIndex == 0 ? jobs[e.RowIndex].Options.Summary : jobs[e.RowIndex].Detail;
        };
        queue.SelectionChanged += (_, _) => RefreshButtons();

        var rows = new Panel { Dock = DockStyle.Fill, BackColor = Ui.Field };
        rows.Controls.Add(queue);
        empty.AutoSize = false;
        empty.Dock = DockStyle.Fill;
        empty.TextAlign = ContentAlignment.MiddleCenter;
        empty.Font = new Font(Font.FontFamily, 11, FontStyle.Bold);
        rows.Controls.Add(empty);
        card.Controls.Add(rows, 0, 1);
        var actions = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Margin = Padding.Empty };
        actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        actions.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        actions.Controls.Add(Ui.Row(start, stop), 0, 0);
        actions.Controls.Add(Ui.Row(open, details, retry, remove), 1, 0);
        card.Controls.Add(actions, 0, 2);
        return card;
    }

    private static TableLayoutPanel Card(int rows, Padding? margin = null)
    {
        var card = new MainLayout { Dock = DockStyle.Fill, BackColor = Ui.Surface, ColumnCount = 1, RowCount = rows,
            Padding = new Padding(18, 12, 18, 10), Margin = margin ?? new Padding(0, 0, 0, 14) };
        // An opaque surface keeps each nested label and button from repainting
        // the entire rounded card through its transparent parent chain.
        card.Paint += (_, e) =>
        {
            e.Graphics.Clear(Ui.Base);
            Ui.Rounded(e.Graphics, card.ClientRectangle, card.DeviceDpi * 16 / 96, Ui.Surface, Ui.Line);
        };
        card.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        return card;
    }

    private static bool Inspectable(DownloadJob job) =>
        job.FilePath is not null && job.State is JobState.Complete or JobState.Stopped;

    private void AttachMediaInspection()
    {
        var cache = new MediaInspection();
        var tip = new ToolTip { ShowAlways = true };
        var delay = new System.Windows.Forms.Timer { Interval = 450 };
        var menu = new ContextMenuStrip { ShowImageMargin = false, Renderer = new Ui.SettingsRenderer(),
            ForeColor = Ui.Ink, BackColor = Ui.Surface, Font = Font };
        var details = menu.Items.Add("View full media information");
        int revision = 0;
        DownloadJob? hovered = null;
        void Reset()
        {
            revision++;
            hovered = null;
            delay.Stop();
            tip.Hide(queue);
        }
        queue.CellMouseEnter += (_, e) =>
        {
            Reset();
            if ((uint)e.RowIndex < (uint)jobs.Count && Inspectable(jobs[e.RowIndex]))
            {
                hovered = jobs[e.RowIndex];
                delay.Start();
            }
        };
        queue.CellMouseLeave += (_, _) => Reset();
        queue.MouseLeave += (_, _) => Reset();
        queue.Scroll += (_, _) => Reset();
        delay.Tick += async (_, _) =>
        {
            delay.Stop();
            int version = revision;
            if (hovered is not DownloadJob job || job.FilePath is not string file) return;
            string label;
            try
            {
                if (!File.Exists(file)) label = "File moved or deleted.";
                else if (Tools.Executable("mediainfo") is string tool)
                    label = Path.GetFileName(file) + Environment.NewLine + (await cache.ReadAsync(file, tool)).Summary;
                else label = job.Detail + "\nRight-click to set up MediaInfo.";
            }
            catch (Exception) { label = "Media information unavailable. Right-click for details."; }
            if (version != revision || queue.IsDisposed || menu.Visible || !queue.Visible) return;
            Point mouse = queue.PointToClient(Cursor.Position);
            int row = queue.HitTest(mouse.X, mouse.Y).RowIndex;
            if ((uint)row < (uint)jobs.Count && jobs[row] == job && job.FilePath == file && Inspectable(job))
                tip.Show(label, queue, mouse.X + 12, mouse.Y + 18, 12000);
        };
        queue.CellMouseDown += (_, e) =>
        {
            if (e.Button == MouseButtons.Right && (uint)e.RowIndex < (uint)jobs.Count)
                queue.CurrentCell = queue.Rows[e.RowIndex].Cells[0];
        };
        queue.ContextMenuStrip = menu;
        menu.Opening += (_, e) =>
        {
            Reset();
            e.Cancel = Selected is not DownloadJob job || !Inspectable(job);
            details.Text = Tools.Executable("mediainfo") is null ? "Set up MediaInfo…" : "View full media information";
        };
        details.Click += async (_, _) =>
        {
            if (Selected?.FilePath is not string file) return;
            if (Tools.Executable("mediainfo") is null) ShowToolSetup(ToolInstaller.Media);
            if (Tools.Executable("mediainfo") is not string tool) return;
            try
            {
                var report = await cache.ReadAsync(file, tool);
                if (IsDisposed || Disposing) return;
                using var viewer = new Form { Text = "MediaInfo · " + Path.GetFileName(file),
                    ClientSize = new Size(690, 510), StartPosition = FormStartPosition.CenterParent };
                Ui.Style(viewer);
                var box = Ui.Input("Media information", multiline: true);
                box.ReadOnly = true;
                box.Dock = DockStyle.Fill;
                box.WordWrap = false;
                box.ScrollBars = ScrollBars.Both;
                box.Text = report.Details;
                box.Select(0, 0);
                viewer.Controls.Add(box);
                viewer.ShowDialog(this);
            }
            catch (Exception ex)
            {
                if (!IsDisposed && !Disposing)
                    MessageBox.Show(this, ex.Message, "MediaInfo", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        };
        queue.Disposed += (_, _) =>
        {
            revision++;
            delay.Dispose();
            tip.Dispose();
            menu.Dispose();
            cache.Dispose();
        };
    }

    private void PaintQueueStatus(object? sender, DataGridViewCellPaintingEventArgs e)
    {
        if (e.ColumnIndex != 2 || (uint)e.RowIndex >= (uint)jobs.Count
            || e.FormattedValue is not string label || e.Graphics is not Graphics graphics)
            return;
        var (ink, fill) = jobs[e.RowIndex].State switch
        {
            JobState.Complete => (Ui.Mint, Color.FromArgb(32, 63, 52)),
            JobState.Downloading => (Color.FromArgb(164, 211, 255), Color.FromArgb(35, 57, 76)),
            JobState.Failed => (Ui.Error, Color.FromArgb(72, 41, 44)),
            JobState.Stopped => (Color.FromArgb(249, 209, 148), Color.FromArgb(67, 52, 32)),
            _ => (Ui.Muted, Ui.Surface)
        };
        e.Paint(e.ClipBounds, e.PaintParts & ~DataGridViewPaintParts.ContentForeground);
        int inset = queue.DeviceDpi * 8 / 96;
        int height = queue.DeviceDpi * 24 / 96;
        Font font = e.CellStyle?.Font ?? queue.Font;
        int width = Math.Min(e.CellBounds.Width - (inset * 2), TextRenderer.MeasureText(label, font).Width + inset * 2);
        if (width > 0)
        {
            var badge = new Rectangle(e.CellBounds.Left + inset, e.CellBounds.Top + (e.CellBounds.Height - height) / 2,
                width, height);
            Ui.Rounded(graphics, badge, height / 2, fill, Color.Transparent);
            TextRenderer.DrawText(graphics, label, font, Rectangle.Inflate(badge, -inset / 2, 0), ink,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis
                | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        }
        e.Handled = true;
    }

    private DownloadJob? Selected => queue.CurrentCell is DataGridViewCell cell && (uint)cell.RowIndex < (uint)jobs.Count
        ? jobs[cell.RowIndex] : null;
    private Choice? SelectedFormat => format.SelectedItem as Choice;
    private static bool SupportsCover(string? container) => container is "mp4" or "mkv" or "mp3" or "m4a" or "opus" or "flac";

    private void UpdateInput()
    {
        DownloadEngine next = mode.SelectedIndex > 0 ? (DownloadEngine)(mode.SelectedIndex - 1) : AutomaticPreview();
        if (next != currentEngine || automaticSource != (mode.SelectedIndex == 0))
        {
            RememberFormat();
            currentEngine = next;
            SetFormatControls();
        }
        UpdateLinkHint();
        if (operation is null)
            Say(Tools.IsReady(currentEngine)
                ? (mode.SelectedIndex == 0 ? "Automatic format uses MP3 for Spotify and MP4 for other links." : $"Ready to use {Tools.Label(currentEngine)}.")
                : $"Can't find {Tools.Label(currentEngine)}. Open Settings → Set up tools or Tool paths.", !Tools.IsReady(currentEngine));
        RefreshButtons();
    }

    private DownloadEngine AutomaticPreview()
    {
        bool hasMusic = false;
        foreach (string entry in Entries())
        {
            if (!TryLink(entry, out Uri? uri))
                continue;
            if (Route(uri!) == DownloadEngine.Video)
                return DownloadEngine.Video;
            hasMusic = true;
        }
        return hasMusic ? DownloadEngine.Music : DownloadEngine.Video;
    }

    private bool automaticSource;
    internal static int DefaultFormatIndex(DownloadEngine engine) => engine == DownloadEngine.Music ? 0 : 1;

    private void SetFormatControls()
    {
        var profile = Profile(currentEngine);
        updatingControls = true;
        automaticSource = mode.SelectedIndex == 0;
        Choice[] formats = currentEngine == DownloadEngine.Music ? MusicFormats : VideoFormats;
        if (automaticSource)
        {
            Choice automatic = formats[DefaultFormatIndex(currentEngine)] with { Label = "Automatic" };
            Ui.Fill(format, [automatic, .. formats], 0);
        }
        else
            Ui.Fill(format, formats, profile.Format);
        SetQualityControls(automaticSource ? 0 : profile.Quality);
        updatingControls = false;
    }

    private void SetQualityControls(int selected)
    {
        Choice? currentFormat = SelectedFormat;
        qualityLabel.Text = currentFormat?.Audio == true ? "Audio bitrate" : "Resolution";
        Ui.Fill(quality, currentFormat?.Audio == true ? AudioQualities : VideoQualities, selected);
        SyncSettingsRows();
    }

    private void SyncSettingsRows()
    {
        bool showFormat = currentEngine is DownloadEngine.Video or DownloadEngine.Music;
        bool showQuality = showFormat && SelectedFormat?.Value is not ("wav" or "flac");
        bool showTags = currentEngine == DownloadEngine.Video && MusicTagWriter.Supports(SelectedFormat?.Value);
        if (format.Parent is Control formatField)
            formatField.Visible = showFormat;
        if (quality.Parent is Control qualityField)
            qualityField.Visible = showQuality;
        reviewTags.Visible = showTags;
        clipButton.Visible = currentEngine == DownloadEngine.Video;
        if (currentEngine != DownloadEngine.Video) SetClip(null);
        bool live = currentEngine == DownloadEngine.Live;
        if (liveQualityField is not null)
            liveQualityField.Visible = live;
        findStreams.Visible = watch.Visible = live;
        download.Text = live ? "Record now" : "Download now";
    }

    private FormatPreference Profile(DownloadEngine engine) => profiles.TryGetValue(engine, out var profile) && profile is not null
        ? profile : new FormatPreference(engine == DownloadEngine.Video ? 1 : 0);

    private void RememberFormat()
    {
        if (!automaticSource)
            profiles[currentEngine] = new FormatPreference(format.SelectedIndex, quality.SelectedIndex);
    }

    private string[] Entries() => links.Text.Split(['\r', '\n'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

    private static bool TryLink(string value, out Uri? uri) => Uri.TryCreate(value, UriKind.Absolute, out uri)
        && uri.Scheme is "http" or "https" && uri.Host.Length > 0 && uri.UserInfo.Length == 0;

    private static DownloadEngine Route(Uri uri) => uri.Host.Equals("open.spotify.com", StringComparison.OrdinalIgnoreCase)
        || uri.Host.Equals("spotify.link", StringComparison.OrdinalIgnoreCase) ? DownloadEngine.Music : DownloadEngine.Video;

    private DownloadOptions Options(DownloadEngine engine)
    {
        if (engine == DownloadEngine.Live)
        {
            string quality = (streamQuality.SelectedItem as Choice)?.Value ?? "best";
            return new(engine, folder.Text, $"Recording · {quality}")
                { StreamQuality = quality, RemuxRecording = settings.RemuxRecording };
        }
        if (engine == DownloadEngine.Gallery)
            return new(engine, folder.Text, "Images") { GalleryRange = settings.GalleryRange, Metadata = settings.GalleryMetadata };
        Choice[] formats = engine == DownloadEngine.Music ? MusicFormats : VideoFormats;
        var profile = !automaticSource ? Profile(engine)
            : new FormatPreference(engine == currentEngine && format.SelectedIndex > 0
                ? format.SelectedIndex - 1 : DefaultFormatIndex(engine),
                engine == currentEngine ? quality.SelectedIndex : 0);
        Choice choice = formats[Math.Clamp(profile.Format, 0, formats.Length - 1)];
        var qualities = choice.Audio ? AudioQualities : VideoQualities;
        Choice selected = qualities[Math.Clamp(profile.Quality, 0, qualities.Length - 1)];
        return new DownloadOptions(engine, folder.Text, choice.Label)
        {
            AriaConnections = engine == DownloadEngine.Video ? settings.AriaConnections : 0,
            Container = choice.Value, Audio = choice.Audio, Height = choice.Audio ? null : selected.Value,
            AudioQuality = choice.Audio && choice.Value is not ("flac" or "wav") ? selected.Value : null,
            Playlist = settings.Playlist, PlaylistItems = settings.Playlist ? settings.PlaylistItems : null,
            Captions = settings.Captions, Languages = string.IsNullOrWhiteSpace(settings.Languages) ? "en.*" : settings.Languages,
            Thumbnail = settings.Thumbnail, Cover = settings.Cover && SupportsCover(choice.Value), Metadata = settings.Metadata,
            Provider = OptionsWindow.ProviderValue(settings.Provider), Lyrics = settings.Lyrics
        };
    }

    private static Choice[] StreamQualities(IEnumerable<string> names) => names.Select(name => new Choice(
        name == "best" ? "Best available" : name == "worst" ? "Lowest available" : name, name)).ToArray();

    private Uri? SingleLiveLink()
    {
        string[] entries = Entries();
        if (entries.Length == 1 && TryLink(entries[0], out Uri? url))
            return url;
        Say("Paste one livestream URL to check qualities or watch in VLC.", bad: true);
        return null;
    }

    private async Task FindStreamsAsync()
    {
        if (SingleLiveLink() is not Uri url)
            return;
        using var lookup = new CancellationTokenSource();
        streamLookup = lookup;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(lookup.Token);
        timeout.CancelAfter(TimeSpan.FromSeconds(25));
        RefreshButtons();
        Say("Looking up available stream qualities.");
        try
        {
            string[] names = await LiveStreams.QualitiesAsync(url, timeout.Token);
            lookup.Token.ThrowIfCancellationRequested();
            string? selected = (streamQuality.SelectedItem as Choice)?.Value;
            Ui.Fill(streamQuality, StreamQualities(names), Array.IndexOf(names, selected));
            Say("Select a quality, then watch or record.");
        }
        catch (OperationCanceledException) when (lookup.IsCancellationRequested) { }
        catch (OperationCanceledException) { Say("Stream quality lookup timed out. Try again.", bad: true); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or Win32Exception)
        { Say(error.Message, bad: true); }
        finally
        {
            streamLookup = null;
            if (!IsDisposed)
                RefreshButtons();
        }
    }

    private async Task WatchStreamAsync()
    {
        if (SingleLiveLink() is not Uri url)
            return;
        if (!Tools.IsReady(DownloadEngine.Live) || Tools.Executable("VLC") is null)
        {
            Say("Watching requires Streamlink and VLC. Locate them in Settings → Tool paths.", bad: true);
            return;
        }
        var options = Options(DownloadEngine.Live) with { WatchLive = true, FormatLabel = "VLC playback" };
        var job = new DownloadJob(url, options);
        jobs.Add(job);
        RefreshQueue();
        await RunQueueAsync(job);
    }

    private HashSet<string> PreviousDownloads(string[] entries)
    {
        var matches = new HashSet<string>(StringComparer.Ordinal);
        if (currentEngine == DownloadEngine.Live) return matches;
        foreach (string entry in entries)
            if (TryLink(entry, out Uri? url) && downloadHistory.Contains(url!, folder.Text))
                matches.Add(entry);
        return matches;
    }

    private void UpdateLinkHint()
    {
        var entries = Entries();
        var matches = PreviousDownloads(entries);
        int count = entries.Count(matches.Contains);
        linkHint.ForeColor = count > 0 ? Color.FromArgb(255, 207, 115) : downloadHistory.StorageError ? Ui.Error : Ui.Muted;
        linkHint.Text = count > 0
            ? entries.Length == 1 ? "Already downloaded" : $"{count} of {entries.Length} already downloaded"
            : downloadHistory.StorageError ? "Download history unavailable on disk"
            : "Enter to start · Shift + Enter for a new line";
    }

    private TaskDialogButton ConfirmRepeats(string[] entries, HashSet<string> matches, TaskDialogButton skip, TaskDialogButton again)
    {
        int count = entries.Count(matches.Contains);
        string examples = string.Join(Environment.NewLine, matches.Take(4).Select(s => s.Length > 90 ? s[..87] + "…" : s));
        if (matches.Count > 4) examples += $"{Environment.NewLine}… and {matches.Count - 4} more";
        return TaskDialog.ShowDialog(this, new TaskDialogPage
        {
            Caption = "yt-dlp Desktop",
            Heading = count == 1 ? "Already downloaded this link" : $"{count} links already downloaded",
            Text = examples + Environment.NewLine + Environment.NewLine +
                "History includes other formats and clips. Files may have been moved or deleted.",
            Buttons = { skip, again, TaskDialogButton.Cancel },
            DefaultButton = skip,
            AllowCancel = true
        });
    }

    private async Task AddAndMaybeStartAsync(bool runNow)
    {
        if (runNow && (operation is not null || streamLookup is not null))
            return;
        RememberFormat();
        var existing = jobs.Where(job => job.State is JobState.Queued or JobState.Downloading)
            .Select(job => (job.Uri, job.Options with { Tags = null })).ToHashSet();
        var invalid = new List<string>();
        var remaining = new List<string>();
        string? blocked = null;
        bool cancelled = false;
        int added = 0, duplicate = 0;
        string[] entries = Entries();
        var matches = PreviousDownloads(entries);
        int skipped = 0;
        if (matches.Count > 0)
        {
            var skip = new TaskDialogButton(entries.Length == 1 ? "Skip" : "Skip repeats");
            var again = new TaskDialogButton(runNow ? "Download again" : "Queue again");
            var choice = ConfirmRepeats(entries, matches, skip, again);
            if (choice == again) matches.Clear();
            else if (choice != skip) return;
        }
        for (int index = 0; index < entries.Length; index++)
        {
            string entry = entries[index];
            if (matches.Contains(entry))
            {
                skipped++;
                continue;
            }
            if (!TryLink(entry, out Uri? url))
            {
                invalid.Add(entry);
                continue;
            }
            var options = Options(mode.SelectedIndex == 0 ? Route(url!) : currentEngine);
            if (options.Engine == DownloadEngine.Video && Tools.IsPlaylist(url!))
                options = options with { Playlist = true };
            if (options.Engine == DownloadEngine.Video && clip is not null)
            {
                if (Tools.Executable("ffmpeg") is null || Tools.Executable("ffprobe") is null)
                {
                    blocked = "Clips require FFmpeg and FFprobe. Open Settings → Set up tools.";
                    remaining.AddRange(entries.Skip(index));
                    break;
                }
                options = options with { Clip = clip, Captions = false };
            }
            var segments = options.Clip is null ? SegmentProfile.ForJob(settings, url!, options) : null;
            if (segments is not null)
            {
                if (Tools.Executable("ffmpeg") is null || Tools.Executable("ffprobe") is null)
                {
                    blocked = "SponsorBlock requires FFmpeg and FFprobe. Open Settings → Set up tools or turn SponsorBlock off.";
                    remaining.AddRange(entries.Skip(index));
                    break;
                }
                options = options with { Segments = segments };
            }
            if (!existing.Add((url!, options)))
            {
                duplicate++;
                continue;
            }
            if (reviewTags.Checked && !options.Playlist && options.Engine == DownloadEngine.Video && MusicTagWriter.Supports(options.Container))
            {
                if (Tools.Executable("ffmpeg") is null || !Tools.IsReady(DownloadEngine.Video))
                {
                    blocked = "Open Tool paths to locate yt-dlp and FFmpeg before using the music tags editor.";
                    remaining.AddRange(entries.Skip(index));
                    break;
                }
                using var editor = new MusicTagsWindow(url!);
                var decision = editor.ShowDialog(this);
                if (decision != DialogResult.OK && decision != DialogResult.Ignore)
                {
                    cancelled = true;
                    remaining.AddRange(entries.Skip(index));
                    break;
                }
                if (decision == DialogResult.OK && editor.Tags is MusicTags tags)
                    options = options with { Tags = tags, Playlist = false, PlaylistItems = null };
            }
            jobs.Add(new DownloadJob(url!, options));
            added++;
        }
        if (added > 0 && invalid.Count == 0 && remaining.Count == 0) SetClip(null);
        links.Text = string.Join(Environment.NewLine, invalid.Concat(remaining));
        RefreshQueue();
        string feedback = $"{added} added";
        if (skipped > 0)
            feedback += $" · {skipped} previously downloaded";
        if (duplicate > 0)
            feedback += $" · {duplicate} already queued";
        if (invalid.Count > 0)
            feedback += $" · {invalid.Count} invalid links left in the box";
        Say(blocked ?? (cancelled ? $"{feedback} · Remaining links kept in the box." : feedback),
            blocked is not null || invalid.Count > 0 && added == 0);
        if (runNow && !cancelled && blocked is null && added + duplicate > 0)
            await RunQueueAsync();
    }

    private async Task RunQueueAsync(DownloadJob? only = null)
    {
        if (operation is not null || streamLookup is not null)
            return;
        using var cancellation = new CancellationTokenSource();
        operation = cancellation;
        int complete = 0, failed = 0;
        RefreshButtons();
        var ui = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();
        try
        {
            await DownloadQueue.RunAsync(jobs, settings.DownloadLimit(), job =>
                (only is null || job == only) && Tools.IsReady(job.Options.Engine)
                && !active.Keys.Any(other => other.Uri == job.Uri ||
                    (Tools.YouTubeVideoId(job.Uri) is string id && Tools.YouTubeVideoId(other.Uri) == id)),
                async job =>
            {
                var output = new MessageBuffer(() => ui.Post(_ =>
                {
                    if (operation == cancellation && active.ContainsKey(job) && !outputTimer.Enabled)
                        outputTimer.Start();
                }, null));
                active.Add(job, output);
                job.Detail = "Reading the link…";
                job.ClearActivity();
                job.Percent = 0;
                job.FilePath = null;
                job.MediaId = null;
                ChangedJob(job);
                try
                {
                    if (job.Options.Engine == DownloadEngine.Live)
                    {
                        if (job.Options.WatchLive)
                            await LiveStreams.WatchAsync(job.Uri, job.Options.StreamQuality, output.Add, cancellation.Token);
                        else
                        {
                            Directory.CreateDirectory(job.Options.Folder);
                            await LiveStreams.RecordAsync(job.Uri, job.Options, output.Add, cancellation.Token);
                        }
                        DrainOutput(job, output);
                        job.State = JobState.Complete;
                        if (job.Options.WatchLive)
                            job.Detail = "Stream ended. VLC can finish playing buffered media.";
                        job.FinishActivity();
                        complete++;
                    }
                    else
                    {
                        Directory.CreateDirectory(job.Options.Folder);
                        string? videoId = job.Options.Tags is null ? null : Tools.YouTubeVideoId(job.Uri);
                        string? existingAudio = videoId is null || job.Options.VariantSuffix.Length > 0 ? null
                            : MusicTagWriter.FindAudio(null, job.Options.Folder, job.Options.Container, videoId);
                        int code = existingAudio is null
                            ? await Tools.DownloadMediaAsync(job.Uri, job.Options, output.Add, cancellation.Token) : 0;
                        DrainOutput(job, output);
                        if (code == 0)
                        {
                            string? tagNote = null;
                            if (job.Options.Tags is MusicTags tags)
                            {
                                string? mediaId = job.MediaId ?? videoId;
                                if (mediaId is not null)
                                    mediaId += job.Options.VariantSuffix;
                                string? audio = existingAudio ?? MusicTagWriter.FindAudio(job.FilePath, job.Options.Folder,
                                    job.Options.Container, mediaId);
                                if (audio is null)
                                    throw new IOException("Could not identify a single audio file for these tags. The download was kept.");
                                job.FilePath = audio;
                                Say("Embedding music tags and artwork…");
                                tagNote = await MusicTagWriter.WriteAsync(audio, job.Options.Folder, tags, output.Add, cancellation.Token);
                                DrainOutput(job, output);
                                job.FilePath = MusicTagWriter.RenameAudio(audio,
                                    Tools.IsYouTube(job.Uri) ? tags with { Artist = "" } : tags, mediaId);
                                if (tags.Title.Length > 0)
                                    job.Title = tags.Title;
                            }
                            job.State = JobState.Complete;
                            job.Percent = 100;
                            job.Detail = tagNote ?? (job.FilePath is string path ? Path.GetFileName(path) : "Saved in the selected folder.");
                            job.FinishActivity();
                            downloadHistory.Record(job);
                            UpdateLinkHint();
                            complete++;
                        }
                        else
                        {
                            job.State = JobState.Failed;
                            job.Detail = ExplainFailure(job, code);
                            failed++;
                        }
                    }
                }
                catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
                {
                    DrainOutput(job, output);
                    job.State = JobState.Stopped;
                    job.Detail = job.Options.Engine == DownloadEngine.Live
                        ? job.Options.WatchLive ? "VLC playback stopped."
                            : HasFile(job) ? $"Recording kept. {job.Detail}" : "Stopped before any media was recorded."
                        : "Select Retry to resume where the engine can.";
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or Win32Exception)
                {
                    DrainOutput(job, output);
                    job.State = JobState.Failed;
                    job.Detail = exception.Message;
                    job.AppendActivity(exception.Message);
                    failed++;
                }
                finally
                {
                    active.Remove(job);
                    if (active.Count == 0) outputTimer.Stop();
                    ChangedJob(job);
                    if (job.Options.Engine == DownloadEngine.Live && !job.Options.WatchLive)
                        SaveRecordingHistory();
                }
            }, cancellation.Token);
            if (only is not null)
            {
                Say(only.Detail, only.State == JobState.Failed);
                return;
            }
            string[] missing = jobs.Where(job => job.State == JobState.Queued && !Tools.IsReady(job.Options.Engine))
                .Select(job => Tools.Label(job.Options.Engine)).Distinct().ToArray();
            if (cancellation.IsCancellationRequested)
                Say("Queue paused. Start queue resumes waiting links. Use Retry for stopped downloads.");
            else if (missing.Length > 0)
                Say($"Some links are waiting for {string.Join(", ", missing)}. Open Tool paths.", bad: true);
            else
                Say($"{complete} finished{(failed > 0 ? $" · {failed} failed. Click Failed ⓘ for details." : ".")}", failed > 0);
        }
        finally
        {
            outputTimer.Stop();
            active.Clear();
            operation = null;
            RefreshButtons();
            if (closeRequested)
                Close();
        }
    }

    private void DrainOutput(DownloadJob job, MessageBuffer output)
    {
        var messages = output.Take();
        foreach (string line in messages.Log)
            job.AppendActivity(line);
        if (messages.Title is string title && Unquote(title) is string resolvedTitle)
            job.Title = resolvedTitle;
        if (messages.Path is string path && Unquote(path) is string file && Path.IsPathFullyQualified(file))
            job.FilePath = file;
        if (messages.Id is string id)
            job.MediaId = Unquote(id);
        if (messages.Progress is string progress)
        {
            string[] fields = progress.Split('|');
            if (double.TryParse(fields[0].Trim().TrimEnd('%'), NumberStyles.Float, CultureInfo.InvariantCulture, out double percent)
                && double.IsFinite(percent))
                job.Percent = (int)Math.Clamp(percent, 0, 100);
            job.Detail = string.Join(" · ", fields.Select(field => field.Trim()).Where(field => field is not ("NA" or "")));
        }
        else if (messages.Log.Length > 0)
        {
            job.Detail = messages.Log[^1];
        }
        if (messages.Title is not null || messages.Progress is not null || messages.Log.Length > 0)
        {
            InvalidateJob(job);
            Say($"{job.Title} · {job.Detail}");
        }
    }

    private static string? Unquote(string value)
    {
        try { return JsonSerializer.Deserialize<string>(value); }
        catch (JsonException) { return null; }
    }

    private static bool CanRetry(DownloadJob job) => job.State is JobState.Stopped or JobState.Failed;
    private static bool HasFile(DownloadJob job) => job.FilePath is string path && File.Exists(path);

    private void SaveRecordingHistory()
    {
        try { recordingHistory.Save(jobs); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        { Say("Could not save recording history. Recording files are still in the selected folder.", bad: true); }
    }

    private static string JobStatus(DownloadJob job) => job.State switch
    {
        JobState.Queued when Tools.IsDisabled(Tools.Label(job.Options.Engine)) => "Tool disabled",
        JobState.Queued when !Tools.IsReady(job.Options.Engine) => "Tool missing",
        JobState.Downloading when job.Options.Engine == DownloadEngine.Live => job.Options.WatchLive ? "Playing in VLC" : "Recording",
        JobState.Downloading when job.Percent > 0 => $"{job.Percent}%",
        JobState.Failed => "Failed  ⓘ",
        _ => job.State.ToString()
    };

    private void InvalidateJob(DownloadJob job)
    {
        int row = jobs.IndexOf(job);
        if ((uint)row < (uint)queue.RowCount)
            queue.InvalidateRow(row);
    }

    private void ChangedJob(DownloadJob job)
    {
        InvalidateJob(job);
        RefreshButtons();
    }

    private void RefreshQueue()
    {
        int selected = queue.CurrentCell?.RowIndex ?? 0;
        queue.RowCount = jobs.Count;
        if (jobs.Count != 0)
            queue.CurrentCell = queue.Rows[Math.Min(selected, jobs.Count - 1)].Cells[0];
        queue.Invalidate();
        RefreshButtons();
    }

    private void RefreshButtons()
    {
        bool idle = operation is null;
        bool hasInput = links.TextLength > 0;
        bool readyToStart = idle && streamLookup is null;
        download.Enabled = readyToStart && hasInput;
        findStreams.Enabled = watch.Enabled = readyToStart && hasInput;
        streamQuality.Enabled = streamLookup is null;
        add.Enabled = hasInput && streamLookup is null;
        settingsMenu.Enabled = updates.Enabled = readyToStart;
        start.Enabled = readyToStart && jobs.Any(job => job.State == JobState.Queued && Tools.IsReady(job.Options.Engine));
        stop.Enabled = !idle && operation?.IsCancellationRequested == false;
        if (Selected is DownloadJob selected)
        {
            retry.Enabled = readyToStart && CanRetry(selected) && Tools.IsReady(selected.Options.Engine);
            remove.Enabled = !active.ContainsKey(selected);
            open.Enabled = selected.Options.Engine == DownloadEngine.Live
                ? !active.ContainsKey(selected) && HasFile(selected) : selected.State == JobState.Complete;
        }
        else
            retry.Enabled = open.Enabled = remove.Enabled = false;
        details.Enabled = Selected is not null;
        clear.Enabled = jobs.Any(job => job.State == JobState.Complete);
        empty.Visible = jobs.Count == 0;
        counter.Text = active.Count > 0
            ? $"{active.Count} active · {jobs.Count(job => job.State == JobState.Queued)} queued"
            : $"{jobs.Count(job => job.State == JobState.Queued)} queued · {jobs.Count(job => job.State == JobState.Complete)} done";
    }

    internal static string ExplainFailure(DownloadJob job, int code)
    {
        string log = string.Join("\n", job.Activity).ToLowerInvariant();
        if (log.Contains("'--print' is not a valid url") || (log.Contains("after_move:desktop_song|") && log.Contains("not a valid url")))
            return "The app passed a download option as a link. Check your folder for saved audio and update the app before retrying.";
        if (log.Contains("unsupported url"))
            return "This downloader doesn't support the link. Check the URL or choose another source.";
        if (log.Contains("requested format is not available"))
            return "The requested format isn't available. Try Best video or a lower resolution.";
        if (log.Contains("no space left") || log.Contains("not enough space"))
            return "The drive is full. Free up space or choose another save folder.";
        if (log.Contains("video unavailable") || log.Contains("video has been removed"))
            return "The video is unavailable. Check whether it still plays in your browser.";
        if (log.Contains("429") || log.Contains("rate limit") || log.Contains("too many requests"))
            return "The service is limiting requests. Wait before retrying.";
        if (log.Contains("ffmpeg not found") || log.Contains("ffprobe and ffmpeg not found") || log.Contains("ffmpeg is not installed"))
            return "Audio conversion needs FFmpeg and FFprobe. Install them in Settings → Set up tools.";
        if (log.Contains("unrecognized arguments") || log.Contains("invalid choice") || log.Contains("usage: spotdl"))
            return "The downloader rejected an option. Check the tool version and try the default download options.";
        if (log.Contains("permission denied") || log.Contains("access is denied"))
            return "Access denied. Check the tool path and choose a writable save folder.";
        if (log.Contains("private playlist") || log.Contains("private video") || log.Contains("sign in"))
            return "The provider requires access to this media. Check whether the link is public.";
        if (log.Contains("timed out") || log.Contains("connectionerror"))
            return "The provider did not respond. Check your connection and retry.";
        if (log.Contains("no results") || log.Contains("lookuperror"))
            return "No matching audio was found. Try another audio provider in Download options.";
        if (job.Options.Engine == DownloadEngine.Music && (log.Contains("403") || log.Contains("401")))
            return "A music service refused access. Check that the link is public and update spotDL.";
        if (log.Contains("http error 403") || log.Contains("403 forbidden"))
            return "The service refused access (403). Check the link in your browser and update the downloader.";
        return job.Options.Playlist
            ? "Some playlist entries may be unavailable. Check the saved files and Activity before retrying."
            : $"{Tools.Label(job.Options.Engine)} failed (code {code}). Open Activity for technical details.";
    }

    private void ShowActivity(DownloadJob? job = null)
    {
        job ??= Selected;
        if (job is null)
            return;
        string activity = string.Join(Environment.NewLine, job.Activity);
        using var viewer = new Form { Text = "Download activity", ClientSize = new Size(620, 340),
            StartPosition = FormStartPosition.CenterParent, MinimizeBox = false, MaximizeBox = false, ShowInTaskbar = false };
        Ui.Style(viewer);
        var text = Ui.Input("Download activity", multiline: true);
        text.Dock = DockStyle.Fill;
        text.ReadOnly = true;
        text.Text = string.IsNullOrEmpty(activity) ? job.Detail : job.Detail + Environment.NewLine + Environment.NewLine + "Technical details" + Environment.NewLine + activity;
        viewer.Controls.Add(text);
        viewer.ShowDialog(this);
    }

    private void ShowFiles()
    {
        if (Selected is not DownloadJob job)
            return;
        if (job.FilePath is not string path || !File.Exists(path))
        {
            OpenFolder(job.Options.Folder);
            return;
        }
        var explorer = new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"));
        explorer.ArgumentList.Add($"/select,{path}");
        try { Process.Start(explorer)?.Dispose(); }
        catch (Win32Exception exception) { Say(exception.Message, true); }
    }

    private void OpenFolder(string path)
    {
        try
        {
            Directory.CreateDirectory(path);
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or Win32Exception)
        {
            Say(exception.Message, true);
        }
    }

    private void Paste(string text)
    {
        if (!string.IsNullOrWhiteSpace(text))
            links.AppendText((links.TextLength == 0 ? "" : Environment.NewLine) + text.Trim());
        links.Focus();
    }

    private void Say(string message, bool bad = false)
    {
        status.ForeColor = bad ? Ui.Error : Ui.Muted;
        status.Text = message;
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (operation is not null)
        {
            e.Cancel = true;
            closeRequested = true;
            operation.Cancel();
            return;
        }
        streamLookup?.Cancel();
        SaveSettings();
        base.OnFormClosing(e);
    }

    private void SaveSettings()
    {
        RememberFormat();
        settings = settings with { Folder = folder.Text, Engine = (int)currentEngine, Mode = mode.SelectedIndex,
            Profiles = profiles, EnginePaths = Tools.LinkedPaths(), DisabledTools = Tools.DisabledNames() };
        settings.Save();
    }
}

internal sealed class MessageBuffer(Action? onPending = null)
{
    private readonly Queue<string> log = new(16);
    private string? title, path, progress, id;
    private bool pending;

    internal void Add(string line)
    {
        lock (log)
        {
            if (line.StartsWith("DESKTOP_PROGRESS|", StringComparison.Ordinal))
                progress = line[17..];
            else if (line.StartsWith("DESKTOP_TITLE|", StringComparison.Ordinal))
                title = line[14..];
            else if (line.StartsWith("DESKTOP_FILE|", StringComparison.Ordinal))
                path = line[13..];
            else if (line.StartsWith("DESKTOP_ID|", StringComparison.Ordinal))
                id = line[11..];
            else
            {
                if (log.Count == 64)
                    log.Dequeue();
                log.Enqueue(line.Length <= 600 ? line : line[..600]);
            }
            if (pending) return;
            pending = true;
        }
        onPending?.Invoke();
    }

    internal (string? Title, string? Path, string? Progress, string? Id, string[] Log) Take()
    {
        lock (log)
        {
            var messages = (title, path, progress, id, log.ToArray());
            title = path = progress = id = null;
            pending = false;
            log.Clear();
            return messages;
        }
    }
}
