using System.Diagnostics;
using YtDlpDesktop;

internal static class ClipSmoke
{
    internal static void Verify()
    {
        var first = ClipRange.Parse("0:00", "1:00");
        if (first != new ClipRange(0, 60) || ClipRange.Parse(" 61 ", "1:02:03") != new ClipRange(61, 3723))
            throw new Exception("Bad time conversion");
        foreach (var bad in new[] { "", "0", "-2", "1:60", "12:", "1:2:3:4", "999999999:59:59", "1.2", "5" })
            if (ClipRange.Parse("5", bad) != null) throw new Exception("Accepted " + bad);
        var options = new DownloadOptions(DownloadEngine.Video, ".", "MP4") { Container = "mp4" };
        var url = new Uri("https://example.org/example.mp4");
        var full = new ProcessStartInfo();
        Tools.AddDownloadArguments(full, url, options);
        if (full.ArgumentList.Contains("--download-sections")) throw new Exception("Unexpected clip");
        foreach (bool audio in new[] { false, true })
        {
            var start = new ProcessStartInfo();
            var job = options with { Clip = first, Audio = audio, Container = audio ? "mp3" : "mp4", AriaConnections = 4 };
            Tools.AddDownloadArguments(start, url, job);
            var list = start.ArgumentList;
            if (list.IndexOf("--download-sections") < 0 || list[list.IndexOf("--download-sections")+1] != "*0-60"
                || list[^2] != "--" || list[^1] != url.AbsoluteUri || list.Contains("--downloader")
                || !list.Any(s => s.Contains("-clip-0-60")) || list.Contains("--extract-audio") != audio
                || job == options || !job.Summary.Contains(first.Label))
                throw new Exception("Clip arguments or identity incorrect");
        }
    }
}
