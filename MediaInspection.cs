using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace YtDlpDesktop;

internal sealed record MediaReport(string Summary, string Details);

internal sealed class MediaInspection : IDisposable
{
    private readonly record struct Key(string File, long Size, long Modified, string Tool);
    private readonly Dictionary<Key, Task<MediaReport>> entries = new();
    private readonly CancellationTokenSource lifetime = new();
    private readonly SemaphoreSlim slots = new(2);
    private readonly Func<string, string, CancellationToken, Task<MediaReport>> inspect;

    internal MediaInspection(Func<string, string, CancellationToken, Task<MediaReport>>? reader = null)
        => inspect = reader ?? InspectAsync;

    // The queue and detail dialog call this on the UI thread. Share unfinished reads too.
    internal Task<MediaReport> ReadAsync(string file, string tool)
    {
        var info = new FileInfo(file);
        var key = new Key(info.FullName, info.Length, info.LastWriteTimeUtc.Ticks, tool);
        if (entries.TryGetValue(key, out var task) && !task.IsFaulted && !task.IsCanceled)
            return task;
        while (entries.Count >= 64)
        {
            var old = entries.FirstOrDefault(pair => pair.Value.IsCompleted);
            if (old.Value is null) throw new IOException("Too many pending file inspections.");
            entries.Remove(old.Key);
        }
        var token = lifetime.Token;
        return entries[key] = Task.Run(async () =>
        {
            await slots.WaitAsync(token);
            try { return await inspect(key.File, tool, token); }
            finally { slots.Release(); }
        }, token);
    }

    public void Dispose()
    {
        lifetime.Cancel();
        lifetime.Dispose();
        entries.Clear();
    }

    private static async Task<MediaReport> InspectAsync(string path, string tool, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(12));
        var start = new ProcessStartInfo(tool)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true,
            RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8,
            WorkingDirectory = Path.GetDirectoryName(tool)!
        };
        start.ArgumentList.Add("--Output=JSON");
        start.ArgumentList.Add(path);
        using var data = new MemoryStream();
        int code = await Tools.RunAsync(start, _ => { }, timeout.Token, readOutput: async stream =>
        {
            var buffer = new byte[16384];
            int count;
            while ((count = await stream.ReadAsync(buffer, timeout.Token)) > 0)
            {
                if (data.Length + count > 2_000_000) throw new IOException("Media report is too large.");
                data.Write(buffer, 0, count);
            }
        });
        if (code != 0) throw new IOException("MediaInfo could not inspect this file.");
        return Parse(Encoding.UTF8.GetString(data.ToArray()).TrimStart('\uFEFF'), new FileInfo(path).Length);
    }

    internal static MediaReport Parse(string json, long size)
    {
        using var document = JsonDocument.Parse(json);
        var tracks = document.RootElement.GetProperty("media").GetProperty("track");
        var lines = new List<string>();
        var details = new StringBuilder();
        static string Get(JsonElement track, string key) =>
            track.TryGetProperty(key, out var value) ? value.ToString() : "";
        static string Join(params string[] parts) => string.Join(" · ", parts.Where(p => p.Length > 0));
        static string Unit(string value, string unit) => value.Length == 0 ? "" : value + unit;
        static string Rate(string value) => double.TryParse(value, CultureInfo.InvariantCulture, out double bits)
            ? $"{bits / 1000:N0} kb/s" : "";
        foreach (var track in tracks.EnumerateArray())
        {
            string kind = Get(track, "@type");
            string format = Get(track, "Format");
            details.AppendLine(kind.ToUpperInvariant());
            foreach (var prop in track.EnumerateObject())
                if (!prop.Name.StartsWith('@'))
                    details.AppendLine($"{prop.Name}    {prop.Value}");
            details.AppendLine();
            if (kind == "General")
            {
                string duration = "";
                if (double.TryParse(Get(track, "Duration"), CultureInfo.InvariantCulture, out double seconds)
                    && seconds is >= 0 and < 1e9)
                {
                    var t = TimeSpan.FromSeconds(seconds);
                    duration = $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}";
                }
                lines.Add(Join(format, $"{size / 1048576d:N2} MiB", duration, Rate(Get(track, "OverallBitRate"))));
            }
            if (kind == "Video" && lines.Count < 4)
            {
                string width = Get(track, "Width"), height = Get(track, "Height");
                lines.Add(Join(format, width != "" && height != "" ? $"{width} × {height}" : "",
                    Unit(Get(track, "FrameRate"), " fps"), Get(track, "HDR_Format"), Rate(Get(track, "BitRate"))));
            }
            if (kind == "Audio" && lines.Count < 4)
                lines.Add(Join(format, Unit(Get(track, "Channels"), " ch"), Unit(Get(track, "SamplingRate"), " Hz"),
                    Rate(Get(track, "BitRate")), Get(track, "Language")));
        }
        if (lines.Count == 0) throw new IOException("No media tracks found.");
        string summary = string.Join(Environment.NewLine, lines);
        return new(summary[..Math.Min(450, summary.Length)], details.ToString());
    }
}
