using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace YtDlpDesktop;

public partial class MainWindow : Window
{
    private sealed record Choice(string Label, string? Value = null, bool IsAudio = false)
    {
        public override string ToString() => Label;
    }

    private static readonly Choice[] Formats =
    [
        new("Best available video"), new("MP4 video", "mp4"), new("WebM video", "webm"), new("MKV video", "mkv"),
        new("MP3 audio", "mp3", true), new("M4A audio", "m4a", true),
        new("Opus audio", "opus", true), new("FLAC audio", "flac", true), new("WAV audio", "wav", true)
    ];
    private static readonly Choice[] MusicFormats =
    [
        new("MP3", "mp3", true), new("M4A", "m4a", true), new("Opus", "opus", true),
        new("FLAC", "flac", true), new("WAV", "wav", true), new("Ogg Vorbis", "ogg", true)
    ];
    private static readonly Choice[] Qualities =
    [
        new("Best available"), new("Up to 2160p (4K)", "2160"), new("Up to 1440p", "1440"),
        new("Up to 1080p", "1080"), new("Up to 720p", "720"),
        new("Up to 480p", "480"), new("Up to 360p", "360"), new("Up to 240p", "240"), new("Up to 144p", "144")
    ];
    private static readonly Choice[] AudioQualities =
    [
        new("Best available"), new("320 kbps", "320"), new("256 kbps", "256"), new("192 kbps", "192"),
        new("128 kbps", "128"), new("96 kbps", "96"), new("64 kbps", "64")
    ];
    private static readonly Choice[] Providers =
    [
        new("Default"), new("YouTube Music", "youtube-music"), new("YouTube", "youtube"),
        new("SoundCloud", "soundcloud"), new("Bandcamp", "bandcamp")
    ];
    private readonly ObservableCollection<DownloadJob> queue = [];
    private CancellationTokenSource? operation;
    private DownloadJob? running;
    private bool closeWhenFinished;

    public MainWindow()
    {
        InitializeComponent();
        QueueList.ItemsSource = queue;
        var settings = DesktopSettings.Load();
        Tools.LoadLinks(settings.EnginePaths);
        EngineBox.ItemsSource = Tools.Engines;
        ProviderBox.ItemsSource = Providers;
        EngineBox.SelectedIndex = Math.Clamp(settings.Engine, 0, Tools.Engines.Length - 1);
        FormatBox.SelectedIndex = Math.Clamp(settings.Format, 0, FormatBox.Items.Count - 1);
        QualityBox.SelectedIndex = Math.Clamp(settings.Quality, 0, QualityBox.Items.Count - 1);
        ProviderBox.SelectedIndex = Math.Clamp(settings.Provider, 0, Providers.Length - 1);
        FolderBox.Text = settings.Folder;
        CaptionsBox.IsChecked = settings.Captions;
        LanguageBox.Text = settings.Languages;
        LanguageBox.IsEnabled = settings.Captions;
        PlaylistBox.IsChecked = settings.Playlist;
        PlaylistItemsBox.IsEnabled = settings.Playlist;
        ThumbnailBox.IsChecked = settings.Thumbnail;
        CoverBox.IsChecked = settings.Cover;
        MetadataBox.IsChecked = settings.Metadata;
        LyricsBox.IsChecked = settings.Lyrics;
        GalleryMetadataBox.IsChecked = settings.GalleryMetadata;
        Status(Tools.IsReady(SelectedEngine) ? "Ready to add links." : "Open Tool paths to locate your installed executables.");
        Refresh();
    }

    private DownloadEngine SelectedEngine => (EngineBox.SelectedItem as EngineChoice)?.Value ?? DownloadEngine.Video;

    private void Add_Click(object sender, RoutedEventArgs e) => AddLinks();

    private void AddLinks()
    {
        if (!TryGetOptions(out DownloadOptions? options) || options is null)
            return;

        string[] lines = LinkInput.Text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (lines.Length == 0)
        {
            Status("Paste a link to add it to the queue.");
            LinkInput.Focus();
            return;
        }

        var invalid = new List<string>();
        int added = 0;
        int duplicates = 0;
        foreach (string line in lines)
        {
            if (!Uri.TryCreate(line, UriKind.Absolute, out Uri? uri)
                || uri.Scheme is not ("https" or "http") || uri.Host.Length == 0 || uri.UserInfo.Length > 0)
            {
                invalid.Add(line);
                continue;
            }
            if (queue.Any(job => job.Address == uri.AbsoluteUri && job.Options == options
                && job.State is "Queued" or "Downloading"))
            {
                duplicates++;
                continue;
            }
            queue.Add(new DownloadJob(uri, options));
            added++;
        }
        LinkInput.Text = string.Join(Environment.NewLine, invalid);
        if (QueueList.SelectedItem is null && queue.Count > 0)
            QueueList.SelectedIndex = 0;
        string message = $"{added} added";
        if (duplicates > 0)
            message += $" · {duplicates} already queued";
        if (invalid.Count > 0)
            message += $" · {invalid.Count} invalid (enter full HTTPS or HTTP links)";
        Status(message);
        Refresh();
    }

    private bool TryGetOptions(out DownloadOptions? result)
    {
        result = null;
        var format = (Choice)FormatBox.SelectedItem;
        var quality = (Choice)QualityBox.SelectedItem;
        if (SelectedEngine == DownloadEngine.Music)
        {
            result = new DownloadOptions(SelectedEngine, FolderBox.Text, format.Label)
            {
                Container = format.Value, AudioQuality = quality.Value,
                Provider = (ProviderBox.SelectedItem as Choice)?.Value, Lyrics = LyricsBox.IsChecked == true
            };
            return true;
        }
        if (SelectedEngine == DownloadEngine.Gallery)
        {
            string range = GalleryRangeBox.Text.Trim().Replace(" ", "");
            if (!IsRange(range, '-', allowOpenEnd: false))
            {
                Status("Use image numbers or ranges, such as 1-10,15.");
                return false;
            }
            result = new DownloadOptions(SelectedEngine, FolderBox.Text, "Image gallery")
            {
                GalleryRange = range.Length > 0 ? range : null, Metadata = GalleryMetadataBox.IsChecked == true
            };
            return true;
        }
        string playlistItems = PlaylistItemsBox.Text.Trim();
        bool playlist = PlaylistBox.IsChecked == true;
        if (playlist && !IsRange(playlistItems, ':', allowOpenEnd: true))
        {
            Status("Use playlist item numbers like 1,3,5:8, or 5: to start at item 5.");
            return false;
        }
        string languages = LanguageBox.Text.Trim().Replace(" ", "");
        if (languages.Length == 0)
            languages = "en.*";
        else if (CaptionsBox.IsChecked == true && !Regex.IsMatch(languages, @"^[\w-]+(?:\.\*)?(?:,[\w-]+(?:\.\*)?)*$",
            RegexOptions.CultureInvariant | RegexOptions.NonBacktracking))
        {
            Status("Use comma-separated caption language codes, such as en,es.");
            return false;
        }
        result = new DownloadOptions(SelectedEngine, FolderBox.Text, format.Label)
        {
            Container = format.Value, Audio = format.IsAudio,
            Height = format.IsAudio ? null : quality.Value, AudioQuality = format.IsAudio ? quality.Value : null,
            Playlist = playlist, PlaylistItems = playlist && playlistItems.Length > 0 ? playlistItems : null,
            Captions = CaptionsBox.IsChecked == true, Languages = languages, Thumbnail = ThumbnailBox.IsChecked == true,
            Cover = CoverBox.IsEnabled && CoverBox.IsChecked == true, Metadata = MetadataBox.IsChecked == true
        };
        return true;
    }

    private static bool IsRange(string value, char separator, bool allowOpenEnd)
    {
        if (value.Length == 0)
            return true;
        foreach (string item in value.Split(','))
        {
            string[] ends = item.Split(separator);
            if (ends.Length > 2 || !int.TryParse(ends[0], NumberStyles.None, CultureInfo.InvariantCulture, out int first) || first < 1)
                return false;
            if (ends.Length == 2 && !(allowOpenEnd && ends[1].Length == 0)
                && (!int.TryParse(ends[1], NumberStyles.None, CultureInfo.InvariantCulture, out int last) || last < first))
                return false;
        }
        return true;
    }

    private async void Start_Click(object sender, RoutedEventArgs e)
    {
        if (operation is not null)
            return;
        using var cancellation = new CancellationTokenSource();
        operation = cancellation;
        Refresh();
        try
        {
            while (!cancellation.IsCancellationRequested && queue.FirstOrDefault(job => job.State == "Queued") is DownloadJob job)
            {
                running = job;
                job.State = "Downloading";
                job.Activity.Clear();
                job.FilePath = null;
                job.Percent = 0;
                job.Detail = "Fetching media information…";
                QueueList.SelectedItem = job;
                QueueList.ScrollIntoView(job);
                Refresh();
                try
                {
                    if (!Tools.IsReady(job.Options.Engine))
                    {
                        job.State = "Failed";
                        job.Detail = $"Locate {Tools.Label(job.Options.Engine)} in Tool paths, then retry.";
                        continue;
                    }
                    Directory.CreateDirectory(job.Options.Folder);
                    int code = await Tools.DownloadMediaAsync(job.Uri, job.Options, line =>
                        Dispatcher.BeginInvoke(new Action(() => Report(job, line))), cancellation.Token);
                    if (code != 0)
                    {
                        job.State = "Failed";
                        job.Detail = $"{Tools.Label(job.Options.Engine)} exited with code {code}. Open Activity for details.";
                        continue;
                    }
                    job.State = "Complete";
                    job.Percent = 100;
                    job.Detail = job.FilePath is string path ? Path.GetFileName(path) : "Saved to the chosen folder.";
                }
                catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
                {
                    job.State = "Stopped";
                    job.Detail = "Retry to resume where yt-dlp can.";
                }
                catch (Exception exception) when (IsOperationError(exception))
                {
                    job.State = "Failed";
                    job.Detail = exception.Message;
                    job.AppendActivity(exception.Message);
                }
            }
            Status(cancellation.IsCancellationRequested ? "Queue stopped. Remaining links are still queued." : "Queue finished.");
        }
        finally
        {
            EndOperation();
        }
    }

    private void Report(DownloadJob job, string line)
    {
        if (line.StartsWith("DESKTOP_TITLE|", StringComparison.Ordinal))
        {
            if (ReadJsonString(line[14..]) is string title && title.Length > 0)
                job.Title = title;
            return;
        }
        if (line.StartsWith("DESKTOP_FILE|", StringComparison.Ordinal))
        {
            if (ReadJsonString(line[13..]) is string path && Path.IsPathFullyQualified(path))
                job.FilePath = path;
            return;
        }
        if (line.StartsWith("DESKTOP_PROGRESS|", StringComparison.Ordinal))
        {
            if (job.State != "Downloading")
                return;
            string[] fields = line.Split('|');
            if (fields.Length != 4)
                return;
            if (double.TryParse(fields[1].Trim().TrimEnd('%'), NumberStyles.Float, CultureInfo.InvariantCulture, out double value)
                && double.IsFinite(value))
                job.Percent = Math.Clamp(value, 0, 100);
            string[] details = fields.Skip(1).Select(field => field.Trim())
                .Where(field => field.Length > 0 && field is not ("NA" or "Unknown")).ToArray();
            if (details.Length > 0)
                job.Detail = string.Join("  ·  ", details);
            return;
        }
        job.AppendActivity(line);
        if (job.State != "Downloading")
            return;
        if (job.Options.Engine != DownloadEngine.Video && !string.IsNullOrWhiteSpace(line))
            job.Detail = line.Length <= 180 ? line : line[..180];
        else if (line.StartsWith("[Merger]", StringComparison.Ordinal) || line.StartsWith("[ExtractAudio]", StringComparison.Ordinal))
            job.Detail = "Finishing the media file…";
    }

    private static string? ReadJsonString(string value)
    {
        try { return JsonSerializer.Deserialize<string>(value); }
        catch (JsonException) { return null; }
    }

    private void EndOperation()
    {
        running = null;
        operation = null;
        Refresh();
        if (closeWhenFinished)
            Close();
    }

    private void Refresh()
    {
        bool ready = Tools.IsReady(SelectedEngine);
        bool idle = operation is null;
        ToolsBadge.Text = ready ? "Engine found" : "Engine missing";
        ToolPathsButton.IsEnabled = idle;
        StartButton.IsEnabled = idle && queue.Any(job => job.State == "Queued" && Tools.IsReady(job.Options.Engine));
        CancelButton.IsEnabled = !idle && operation?.IsCancellationRequested == false;
        ClearButton.IsEnabled = queue.Any(job => job.State is "Complete" or "Failed" or "Stopped");
        var selected = QueueList.SelectedItem as DownloadJob;
        RetryButton.IsEnabled = selected?.State is "Failed" or "Stopped";
        RemoveButton.IsEnabled = selected is not null && selected != running;
        DetailsButton.IsEnabled = selected is not null;
        OpenButton.IsEnabled = selected?.State == "Complete";
        EmptyQueue.Visibility = queue.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        QueueCount.Text = $"{queue.Count(job => job.State == "Queued")} queued · {queue.Count(job => job.State == "Complete")} complete";
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        operation?.Cancel();
        Status("Stopping…");
        Refresh();
    }

    private void Retry_Click(object sender, RoutedEventArgs e)
    {
        if (QueueList.SelectedItem is not DownloadJob job || job.State is not ("Stopped" or "Failed"))
            return;
        job.State = "Queued";
        job.Detail = job.Options.Summary;
        job.Percent = 0;
        Status("Link queued for retry.");
        Refresh();
    }

    private void Remove_Click(object sender, RoutedEventArgs e)
    {
        if (QueueList.SelectedItem is DownloadJob job && job != running)
            queue.Remove(job);
        Refresh();
    }

    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        foreach (DownloadJob job in queue.Where(job => job.State is "Complete" or "Failed" or "Stopped").ToArray())
            queue.Remove(job);
        Refresh();
    }

    private void Queue_SelectionChanged(object sender, SelectionChangedEventArgs e) => Refresh();

    private void Open_Click(object sender, RoutedEventArgs e)
    {
        if (QueueList.SelectedItem is not DownloadJob job)
            return;
        if (job.FilePath is not string path || !File.Exists(path))
        {
            OpenPath(job.Options.Folder);
            return;
        }
        var explorer = new ProcessStartInfo(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"));
        explorer.ArgumentList.Add($"/select,{path}");
        try { Process.Start(explorer)?.Dispose(); }
        catch (Exception exception) when (IsOperationError(exception)) { Status(exception.Message); }
    }

    private void Details_Click(object sender, RoutedEventArgs e)
    {
        if (QueueList.SelectedItem is not DownloadJob job)
            return;
        string[] lines = job.Activity.ToArray();
        var viewer = new Window
        {
            Owner = this, Title = "Download activity",
            Width = 780, Height = 450, MinWidth = 400, MinHeight = 260,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = Background, Foreground = Foreground
        };
        viewer.Content = new TextBox
        {
            Margin = new Thickness(16), IsReadOnly = true, TextWrapping = TextWrapping.Wrap,
            Text = lines.Length == 0 ? "No activity recorded yet." : string.Join(Environment.NewLine, lines),
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, FontFamily = new FontFamily("Consolas"),
            Background = (Brush)FindResource("Field"), Foreground = Foreground,
            Padding = new Thickness(12), VerticalContentAlignment = VerticalAlignment.Top
        };
        viewer.ShowDialog();
    }

    private void Paste_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (Clipboard.ContainsText())
                AppendLinks(Clipboard.GetText());
            else
                Status("No text found on the clipboard.");
        }
        catch (ExternalException exception) { Status(exception.Message); }
    }

    private void AppendLinks(string text)
    {
        if (!string.IsNullOrWhiteSpace(text))
            LinkInput.Text = string.Join(Environment.NewLine, new[] { LinkInput.Text.Trim(), text.Trim() }
                .Where(value => value.Length > 0));
        LinkInput.Focus();
        LinkInput.CaretIndex = LinkInput.Text.Length;
    }

    private void Links_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.UnicodeText) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void Links_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.UnicodeText) is string text)
            AppendLinks(text);
        e.Handled = true;
    }

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        var picker = new OpenFolderDialog { Title = "Choose a download folder", InitialDirectory = FolderBox.Text };
        if (picker.ShowDialog(this) == true)
            FolderBox.Text = picker.FolderName;
    }

    private void Folder_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(FolderBox.Text);
            OpenPath(FolderBox.Text);
        }
        catch (Exception exception) when (IsOperationError(exception)) { Status(exception.Message); }
    }

    private void OpenPath(string path)
    {
        try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })?.Dispose(); }
        catch (Exception exception) when (IsOperationError(exception)) { Status(exception.Message); }
    }

    private void Format_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (QualityBox is null || FormatBox.SelectedItem is not Choice format)
            return;
        var choices = format.IsAudio ? AudioQualities : Qualities;
        bool fixedQuality = format.Value is "wav" or "flac";
        QualityLabel.Text = format.IsAudio ? "Audio bitrate" : "Video resolution";
        QualityBox.IsEnabled = !fixedQuality;
        CoverBox.IsEnabled = format.Value is "mp4" or "mkv" or "mp3" or "m4a" or "opus" or "flac";
        if (fixedQuality || QualityBox.ItemsSource != choices)
        {
            QualityBox.ItemsSource = choices;
            QualityBox.SelectedIndex = 0;
        }
    }

    private void Engine_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (FormatPanel is null)
            return;
        DownloadEngine engine = SelectedEngine;
        FormatPanel.Visibility = engine == DownloadEngine.Gallery ? Visibility.Collapsed : Visibility.Visible;
        VideoOptions.Visibility = engine == DownloadEngine.Video ? Visibility.Visible : Visibility.Collapsed;
        MusicOptions.Visibility = engine == DownloadEngine.Music ? Visibility.Visible : Visibility.Collapsed;
        GalleryOptions.Visibility = engine == DownloadEngine.Gallery ? Visibility.Visible : Visibility.Collapsed;
        FormatBox.ItemsSource = engine == DownloadEngine.Music ? MusicFormats : Formats;
        FormatBox.SelectedIndex = 0;
        Refresh();
    }

    private void ToolPaths_Click(object sender, RoutedEventArgs e)
    {
        if (operation is not null)
            return;
        new ToolPathsWindow(this).ShowDialog();
        Status(Tools.IsReady(SelectedEngine) ? "Ready to add links." : $"Locate {Tools.Label(SelectedEngine)} in Tool paths.");
        Refresh();
    }

    private void Advanced_Click(object sender, RoutedEventArgs e)
    {
        if (operation is not null)
        {
            Status("Stop the active operation before opening Advanced options.");
            return;
        }
        new EngineWindow(this, SelectedEngine, FolderBox.Text).ShowDialog();
    }

    private void Playlist_Changed(object sender, RoutedEventArgs e)
    {
        if (PlaylistItemsBox is not null)
            PlaylistItemsBox.IsEnabled = PlaylistBox.IsChecked == true;
    }

    private void Captions_Changed(object sender, RoutedEventArgs e)
    {
        if (LanguageBox is not null)
            LanguageBox.IsEnabled = CaptionsBox.IsChecked == true;
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (operation is not null)
        {
            e.Cancel = true;
            closeWhenFinished = true;
            operation.Cancel();
            return;
        }
        new DesktopSettings(FolderBox.Text, FormatBox.SelectedIndex, QualityBox.SelectedIndex, PlaylistBox.IsChecked == true,
            CaptionsBox.IsChecked == true, LanguageBox.Text, ThumbnailBox.IsChecked == true, MetadataBox.IsChecked == true)
        {
            Engine = EngineBox.SelectedIndex, Provider = ProviderBox.SelectedIndex,
            Cover = CoverBox.IsChecked == true, Lyrics = LyricsBox.IsChecked == true,
            GalleryMetadata = GalleryMetadataBox.IsChecked == true, EnginePaths = Tools.LinkedPaths()
        }.Save();
    }

    private void Status(string text) => StatusText.Text = text;

    private static bool IsOperationError(Exception exception) => exception is IOException or UnauthorizedAccessException
        or OperationCanceledException or Win32Exception;
}

internal enum DownloadEngine { Video, Music, Gallery }

internal sealed record EngineChoice(DownloadEngine Value, string Label)
{
    public override string ToString() => Label;
}

internal sealed record DownloadOptions(DownloadEngine Engine, string Folder, string FormatLabel)
{
    public string Summary => $"{Tools.Label(Engine)} · {FormatLabel}";
    public string? Container { get; init; }
    public bool Audio { get; init; }
    public string? AudioQuality { get; init; }
    public string? Height { get; init; }
    public bool Playlist { get; init; }
    public string? PlaylistItems { get; init; }
    public bool Captions { get; init; }
    public string Languages { get; init; } = "en.*";
    public bool Thumbnail { get; init; }
    public bool Cover { get; init; }
    public bool Metadata { get; init; }
    public string? Provider { get; init; }
    public bool Lyrics { get; init; }
    public string? GalleryRange { get; init; }
}

internal sealed class DownloadJob(Uri uri, DownloadOptions options) : INotifyPropertyChanged
{
    private string title = uri.Host + uri.AbsolutePath;
    private string state = "Queued";
    private string detail = options.Summary;
    private double percent;

    public Uri Uri { get; } = uri;
    public string Address => Uri.AbsoluteUri;
    public DownloadOptions Options { get; } = options;
    public string? FilePath { get; set; }
    public Queue<string> Activity { get; } = new();

    public string Title { get => title; set => Set(ref title, value); }
    public string State { get => state; set => Set(ref state, value); }
    public string Detail { get => detail; set => Set(ref detail, value); }
    public double Percent { get => percent; set => Set(ref percent, value); }

    public event PropertyChangedEventHandler? PropertyChanged;

    public void AppendActivity(string line)
    {
        if (Activity.Count == 300)
            Activity.Dequeue();
        Activity.Enqueue(line);
    }

    private void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
            return;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}

internal sealed record DesktopSettings(string Folder, int Format, int Quality, bool Playlist, bool Captions,
    string Languages, bool Thumbnail, bool Metadata)
{
    private static readonly string FilePath = Path.Combine(Tools.DataDirectory, "settings.json");
    public int Engine { get; init; }
    public int Provider { get; init; }
    public bool Cover { get; init; }
    public bool Lyrics { get; init; }
    public bool GalleryMetadata { get; init; }
    public Dictionary<string, string>? EnginePaths { get; init; }

    public static DesktopSettings Load()
    {
        try
        {
            if (File.Exists(FilePath) && JsonSerializer.Deserialize<DesktopSettings>(File.ReadAllText(FilePath)) is DesktopSettings saved
                && !string.IsNullOrWhiteSpace(saved.Folder))
                return saved;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException) { }
        return new DesktopSettings(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"),
            0, 0, false, false, "en.*", false, false);
    }

    public void Save()
    {
        string staging = Path.Combine(Tools.DataDirectory, $"{Guid.NewGuid():N}.tmp");
        try
        {
            Directory.CreateDirectory(Tools.DataDirectory);
            File.WriteAllText(staging, JsonSerializer.Serialize(this));
            File.Move(staging, FilePath, overwrite: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            try { File.Delete(staging); }
            catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException) { }
        }
    }
}
