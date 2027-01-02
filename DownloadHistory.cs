using System.Security.Cryptography;
using System.Text;

namespace YtDlpDesktop;

// Accessed on the queue's UI thread. Store fingerprints only, since links
// may include private query strings. No filesystem work on paste or restore.
internal sealed class DownloadHistory
{
    private readonly string path;
    private readonly HashSet<string> completed = new(StringComparer.Ordinal);
    private readonly HashSet<string> legacy = new(StringComparer.Ordinal);
    internal bool StorageError { get; private set; }

    internal DownloadHistory(string directory)
    {
        path = Path.Combine(directory, "download-history.txt");
        try
        {
            if (File.Exists(path))
            {
                foreach (string line in File.ReadLines(path))
                {
                    if (line.Length == 64 && line.All(Uri.IsHexDigit))
                        completed.Add(line);
                    else if (line.StartsWith("audio:", StringComparison.Ordinal) && line.Length == 70)
                        legacy.Add(line[6..]);
                }
            }
            else
            {
                // Earlier releases indexed successfully tagged files by folder, extension and ID.
                // Snapshot only the filenames, so a later Clear won't reimport these entries.
                string audio = Path.Combine(directory, "tagged-audio");
                if (!Directory.Exists(audio)) return;
                foreach (string file in Directory.EnumerateFiles(audio, "*.json"))
                {
                    string key = Path.GetFileNameWithoutExtension(file);
                    if (key.Length == 64 && key.All(Uri.IsHexDigit))
                        legacy.Add(key);
                }
                if (legacy.Count != 0)
                    File.WriteAllLines(path, legacy.Select(key => "audio:" + key));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { StorageError = true; }
    }

    internal static string Identity(Uri uri)
    {
        if (Tools.PlaylistId(uri) is string playlist)
            return "playlist:" + playlist;
        if (Tools.YouTubeVideoId(uri) is string video)
            return "youtube:" + video;
        return Tools.SpotifyQuery(uri);
    }

    private static string Fingerprint(Uri uri) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Identity(uri))));

    internal bool Contains(Uri uri, string folder)
    {
        if (completed.Contains(Fingerprint(uri))) return true;
        if (legacy.Count == 0 || Tools.IsPlaylist(uri) || Tools.YouTubeVideoId(uri) is not string video)
            return false;
        foreach (string extension in new[] { ".mp3", ".m4a", ".opus", ".flac", ".wav" })
            if (legacy.Contains(MusicTagWriter.IndexKey(folder, extension, video)))
                return true;
        return false;
    }

    internal void Record(DownloadJob job)
    {
        if (job.State != JobState.Complete || job.Options.Engine == DownloadEngine.Live) return;
        string key = Fingerprint(job.Uri);
        if (!completed.Add(key)) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.AppendAllLines(path, [key]);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { StorageError = true; }
    }

    internal void Clear()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "");
        completed.Clear();
        legacy.Clear();
        StorageError = false;
    }
}
