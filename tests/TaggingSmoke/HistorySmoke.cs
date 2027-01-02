using YtDlpDesktop;

internal static class HistorySmoke
{
    internal static void Verify()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            string folder = root.FullName;
            var history = new DownloadHistory(folder);
            var options = new DownloadOptions(DownloadEngine.Video, folder, "MP4");
            var url = new Uri("https://youtu.be/AbCde341Z_X?si=private");
            var watch = new Uri("https://music.youtube.com/watch?v=AbCde341Z_X&t=13");
            var playlist = new Uri(watch + "&list=PL7");
            var job = new DownloadJob(url, options);
            foreach (var state in new[] { JobState.Queued, JobState.Downloading, JobState.Failed, JobState.Stopped })
            {
                job.State = state;
                history.Record(job);
            }
            history.Record(new(url, options with { Engine = DownloadEngine.Live }) { State = JobState.Complete });
            if (history.Contains(watch, folder)) throw new Exception("Unfinished download or live stream remembered.");
            job.State = JobState.Complete;
            history.Record(job);
            history.Record(job);
            var lines = File.ReadAllLines(Path.Combine(folder, "download-history.txt"));
            if (lines.Length != 1 || lines[0].Length != 64 || !lines[0].All(Uri.IsHexDigit))
                throw new Exception("History must store only one fingerprint.");
            history = new DownloadHistory(folder);
            if (!history.Contains(watch, folder) || !history.Contains(new("https://youtube.com/shorts/AbCde341Z_X"), folder)
                || history.Contains(new("https://youtu.be/abcde341Z_X"), folder) || history.Contains(playlist, folder))
                throw new Exception("Video identity or persistence failed.");
            history.Record(new(playlist, options) { State = JobState.Complete });
            if (!history.Contains(new("https://youtube.com/playlist?list=PL7"), folder))
                throw new Exception("Playlist identity failed.");
            history.Record(new(new("https://open.spotify.com/intl-us/track/abc?si=xyz"), options with { Engine = DownloadEngine.Music })
                { State = JobState.Complete });
            if (!history.Contains(new("https://open.spotify.com/track/abc"), folder))
                throw new Exception("Spotify share link mismatch.");
            history.Record(new(new("https://example.org/path?id=1"), options) { State = JobState.Complete });
            if (!history.Contains(new("https://example.org/path?id=1"), folder)
                || history.Contains(new("https://example.org/path?id=2"), folder))
                throw new Exception("Different links incorrectly merged.");
            history.Clear();
            if (new DownloadHistory(folder).Contains(watch, folder)) throw new Exception("Clear did not persist.");

            string before = Directory.CreateDirectory(Path.Combine(folder, "before")).FullName;
            string audioIndex = Directory.CreateDirectory(Path.Combine(before, "tagged-audio")).FullName;
            File.WriteAllText(Path.Combine(audioIndex, MusicTagWriter.IndexKey(folder, ".mp3", "AbCde341Z_X") + ".json"), "{}");
            history = new DownloadHistory(before);
            if (!history.Contains(watch, folder) || history.Contains(playlist, folder) || history.Contains(watch, before))
                throw new Exception("Older audio record matched incorrectly.");
            history.Clear();
            if (new DownloadHistory(before).Contains(watch, folder)) throw new Exception("Cleared legacy records returned.");

            var locked = new DownloadHistory(Path.Combine(folder, "download-history.txt"));
            locked.Record(job);
            if (!locked.StorageError || !locked.Contains(watch, folder)) throw new Exception("History I/O fallback failed.");
        }
        finally { root.Delete(true); }
        Console.WriteLine("Download history checks passed.");
    }
}
