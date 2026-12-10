using System.Text.Json;

namespace YtDlpDesktop;

internal sealed record RecordingEntry(Uri Link, DownloadOptions Options, JobState State, string Detail,
    string? FilePath, string[] Activity)
{
    internal DownloadJob ToJob()
    {
        var job = new DownloadJob(Link, Options) { State = State, Detail = Detail, FilePath = FilePath };
        foreach (string line in Activity)
            job.AppendActivity(line);
        return job;
    }
}

internal sealed class RecordingHistory(string path)
{
    internal IEnumerable<DownloadJob> Load()
    {
        try
        {
            using var file = File.OpenRead(path);
            return (JsonSerializer.Deserialize<RecordingEntry[]>(file) ?? []).Select(entry => entry.ToJob()).ToArray();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            return [];
        }
    }

    internal void Save(IEnumerable<DownloadJob> jobs)
    {
        string staging = path + "." + Guid.NewGuid().ToString("N");
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using (var file = File.Create(staging))
                JsonSerializer.Serialize(file, jobs.Where(job => job.Options.Engine == DownloadEngine.Live
                    && !job.Options.WatchLive && job.State is JobState.Complete or JobState.Stopped or JobState.Failed)
                    .TakeLast(100).Select(job => new RecordingEntry(job.Uri, job.Options, job.State, job.Detail,
                        job.FilePath, job.Activity.TakeLast(12).ToArray())).ToArray());
            File.Move(staging, path, overwrite: true);
        }
        finally
        {
            try { File.Delete(staging); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
    }
}
