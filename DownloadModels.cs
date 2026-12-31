using System.Text.Json;

namespace YtDlpDesktop;

internal enum DownloadEngine { Video, Music, Gallery, Live }
internal enum JobState { Queued, Downloading, Complete, Failed, Stopped }

internal sealed record EngineChoice(DownloadEngine Value, string Label)
{
    public override string ToString() => Label;
}

internal sealed record DownloadOptions(DownloadEngine Engine, string Folder, string FormatLabel)
{
    public int AriaConnections { get; init; }
    public SegmentProfile? Segments { get; init; }
    public ClipRange? Clip { get; init; }
    public string VariantSuffix => Clip?.Suffix ?? Segments?.Suffix ?? "";
    public string Summary => $"{Tools.Label(Engine)} · {FormatLabel}" +
        (Clip is null ? "" : $" · Clip {Clip.Label}") +
        (Segments is null ? "" : $" · SponsorBlock · {Segments.Label}");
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
    public MusicTags? Tags { get; init; }
    public string StreamQuality { get; init; } = "best";
    public bool WatchLive { get; init; }
    public bool RemuxRecording { get; init; }
}

internal sealed class DownloadJob(Uri uri, DownloadOptions options)
{
    public Uri Uri { get; } = uri;
    public DownloadOptions Options { get; } = options;
    public string? FilePath { get; set; }
    public string? MediaId { get; set; }
    public string Title { get; set; } = uri.Host + uri.AbsolutePath;
    public JobState State { get; set; }
    public string Detail { get; set; } = options.Summary;
    public int Percent { get; set; }
    private Queue<string>? activity;
    public IEnumerable<string> Activity => activity is null ? [] : activity;

    public void ClearActivity() => activity = null;

    public void AppendActivity(string line)
    {
        activity ??= new Queue<string>(16);
        if (activity.Count == 64)
            activity.Dequeue();
        activity.Enqueue(line.Length <= 600 ? line : line[..600]);
    }

    public void FinishActivity()
    {
        if (activity is null)
            return;
        while (activity.Count > 12)
            activity.Dequeue();
        activity.TrimExcess();
    }
}

internal sealed record FormatPreference(int Format = 0, int Quality = 0);

internal sealed record DesktopSettings(string Folder, int Format, int Quality, bool Playlist, bool Captions,
    string Languages, bool Thumbnail, bool Metadata)
{
    private static readonly string FilePath = Path.Combine(Tools.DataDirectory, "settings.json");
    public int Engine { get; init; }
    public int? Mode { get; init; }
    public int Provider { get; init; }
    public bool Cover { get; init; }
    public bool Lyrics { get; init; }
    public SegmentProfile VideoSegments { get; init; } = new(SegmentMode.Off, SegmentKind.Sponsor);
    public SegmentProfile AudioSegments { get; init; } = new(SegmentMode.Off, SegmentKind.NonMusic);
    public int AriaConnections { get; init; }
    public bool GalleryMetadata { get; init; }
    public bool RemuxRecording { get; init; }
    public int SimultaneousDownloads { get; init; } = 5;
    public int DownloadLimit() => Math.Clamp(SimultaneousDownloads, 1, 10);
    public bool CheckUpdatesOnStartup { get; init; }
    public string? PlaylistItems { get; init; }
    public string? GalleryRange { get; init; }
    public Dictionary<DownloadEngine, FormatPreference>? Profiles { get; init; }
    public string[]? DisabledTools { get; init; }
    public Dictionary<string, string>? EnginePaths { get; init; }

    public static DesktopSettings Load()
    {
        try
        {
            using var file = File.OpenRead(FilePath);
            if (JsonSerializer.Deserialize<DesktopSettings>(file) is DesktopSettings saved
                && Path.IsPathFullyQualified(saved.Folder ?? ""))
                return saved;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException) { }
        return new DesktopSettings(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"),
            1, 0, false, false, "en.*", false, false);
    }

    public void Save()
    {
        string staging = Path.Combine(Tools.DataDirectory, $"{Guid.NewGuid():N}.tmp");
        try
        {
            Directory.CreateDirectory(Tools.DataDirectory);
            using (var file = File.Create(staging))
                JsonSerializer.Serialize(file, this);
            File.Move(staging, FilePath, overwrite: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            try { File.Delete(staging); }
            catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException) { }
        }
    }
}

internal static class DownloadQueue
{
    // Keep claims and UI updates on the caller's synchronization context.
    // Only the external processes run concurrently.
    internal static async Task RunAsync(List<DownloadJob> jobs, int limit, Func<DownloadJob, bool> ready,
        Func<DownloadJob, Task> execute, CancellationToken token)
    {
        var pending = new List<Task>();
        try
        {
            while (!token.IsCancellationRequested)
            {
                pending.RemoveAll(task => task.IsCompletedSuccessfully);
                if (pending.Count < Math.Clamp(limit, 1, 10)
                    && jobs.FirstOrDefault(job => job.State == JobState.Queued && ready(job)) is { } next)
                {
                    next.State = JobState.Downloading;
                    pending.Add(execute(next));
                    continue;
                }
                if (pending.Count == 0)
                    break;
                var finished = await Task.WhenAny(pending);
                pending.Remove(finished);
                await finished;
            }
        }
        finally
        {
            await Task.WhenAll(pending);
        }
    }
}
