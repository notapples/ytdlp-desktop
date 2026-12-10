using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace YtDlpDesktop;

internal static class LiveStreams
{
    internal static async Task<string[]> QualitiesAsync(Uri url, CancellationToken token)
    {
        await CheckUrlAsync(url, token);
        var start = CreateProcess(Path.GetTempPath(), "--json", "--", StreamUrl(url));
        string? result = null;
        int code = await Tools.RunAsync(start, _ => { }, token, readOutput: async stream =>
        {
            using var reader = new StreamReader(stream, Encoding.UTF8);
            result = await reader.ReadToEndAsync(token);
        });
        try
        {
            if (result is not null)
            {
                using var document = JsonDocument.Parse(result);
                if (document.RootElement.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.String)
                    throw new IOException(Explain(error.GetString(), code));
                if (code == 0 && document.RootElement.TryGetProperty("streams", out var streams)
                    && streams.ValueKind == JsonValueKind.Object)
                {
                    var names = streams.EnumerateObject().Select(stream => stream.Name)
                        .Where(name => name is not ("best" or "worst")).ToArray();
                    if (names.Length > 0)
                        return ["best", .. names, "worst"];
                }
            }
        }
        catch (JsonException) { }
        throw new IOException(code == 0 ? Explain("No playable streams found", code) : Explain(null, code));
    }

    internal static async Task WatchAsync(Uri url, string quality, Action<string> report, CancellationToken token)
    {
        string vlc = Tools.Executable("VLC") ?? throw new FileNotFoundException("VLC is missing. Locate vlc.exe in Settings → Tool paths.");
        await RunStreamAsync(url, quality, Path.GetTempPath(),
            ["--player", vlc, "--player-no-close", "--player-args", "--no-one-instance --play-and-exit {playerinput}"], report, token);
    }

    internal static async Task RecordAsync(Uri url, DownloadOptions options, Action<string> report, CancellationToken token)
    {
        if (options.RemuxRecording && Tools.Executable("ffmpeg") is null)
            throw new FileNotFoundException("FFmpeg is missing. Locate it in Tool paths or turn off MP4 remuxing.");
        string host = string.Concat(url.IdnHost.Take(100).Select(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' ? c : '_'));
        string id = Guid.NewGuid().ToString("N")[..8];
        string path = Path.Combine(options.Folder, $"{host} - {DateTime.Now:yyyy-MM-dd HH-mm-ss} - {id}.ts");
        long bytes = 0;
        var elapsed = new Stopwatch();
        bool stopped = false;
        bool created = false;
        try
        {
            await using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read,
                65536, FileOptions.Asynchronous);
            created = true;
            report("DESKTOP_FILE|" + JsonSerializer.Serialize(path));
            try
            {
                await RunStreamAsync(url, options.StreamQuality, options.Folder, ["--stdout"], report, token, async stream =>
                {
                    var buffer = new byte[65536];
                    using var finished = new CancellationTokenSource();
                    var progress = ReportProgressAsync();
                    try
                    {
                        int read;
                        while ((read = await stream.ReadAsync(buffer)) != 0)
                        {
                            await file.WriteAsync(buffer.AsMemory(0, read));
                            elapsed.Start();
                            Interlocked.Add(ref bytes, read);
                        }
                    }
                    finally
                    {
                        finished.Cancel();
                        await progress;
                    }

                    async Task ReportProgressAsync()
                    {
                        long previous = 0;
                        TimeSpan last = TimeSpan.Zero;
                        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
                        try
                        {
                            while (await timer.WaitForNextTickAsync(finished.Token))
                            {
                                long total = Interlocked.Read(ref bytes);
                                if (total == 0)
                                    continue;
                                TimeSpan duration = elapsed.Elapsed;
                                double speed = (total - previous) / Math.Max(0.01, (duration - last).TotalSeconds);
                                report($"Recording · {FormatDuration(duration)} · {Size(total)} · {Size(speed)}/s");
                                previous = total;
                                last = duration;
                            }
                        }
                        catch (OperationCanceledException) when (finished.IsCancellationRequested) { }
                    }
                });
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { stopped = true; }
        }
        finally
        {
            if (bytes > 0)
                report($"Recorded {FormatDuration(elapsed.Elapsed)} · {Size(bytes)}");
            else if (created && File.Exists(path) && new FileInfo(path).Length == 0)
                File.Delete(path);
        }

        if (bytes == 0 && !stopped)
            throw new IOException("Streamlink ended before receiving any media. The stream may have gone offline.");
        if (bytes > 0 && options.RemuxRecording)
        {
            using var remux = new CancellationTokenSource(TimeSpan.FromSeconds(90));
            try { await RemuxAsync(path, options.Folder, report, remux.Token); }
            catch (OperationCanceledException) when (remux.IsCancellationRequested)
            { report("MP4 remux timed out. The original recording was kept."); }
        }
        token.ThrowIfCancellationRequested();
    }

    private static async Task RemuxAsync(string source, string folder, Action<string> report, CancellationToken token)
    {
        string target = Path.ChangeExtension(source, ".mp4");
        string staging = target + ".part";
        report("Remuxing the recording to MP4.");
        try
        {
            int code = await Tools.RunFfmpegAsync(folder,
                ["-nostdin", "-hide_banner", "-loglevel", "error", "-n", "-i", source, "-map", "0:v?", "-map", "0:a?",
                    "-c", "copy", "-movflags", "+faststart", "-f", "mp4", staging], report, token);
            if (code != 0 || new FileInfo(staging).Length == 0)
                throw new IOException("FFmpeg could not remux the recording.");
            File.Move(staging, target);
            report("DESKTOP_FILE|" + JsonSerializer.Serialize(target));
            File.Delete(source);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            report($"MP4 conversion could not finish. A recording was kept. {error.Message}");
        }
        finally
        {
            try { File.Delete(staging); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
    }

    private static async Task CheckUrlAsync(Uri url, CancellationToken token)
    {
        var start = CreateProcess(Path.GetTempPath(), "--can-handle-url", StreamUrl(url));
        if (await Tools.RunAsync(start, _ => { }, token) == 1)
            throw new IOException("Streamlink does not support this URL. Paste the direct livestream or channel link.");
    }

    private static async Task RunStreamAsync(Uri url, string quality, string folder, string[] options,
        Action<string> report, CancellationToken token, Func<Stream, Task>? readOutput = null)
    {
        var start = CreateProcess(folder, [.. options, "--", StreamUrl(url), quality]);
        string? lastError = null;
        int code = await Tools.RunAsync(start, line =>
        {
            if (line.Contains("error", StringComparison.OrdinalIgnoreCase))
                lastError = line;
            report(line);
        }, token, readOutput: readOutput);
        if (code != 0)
            throw new IOException(Explain(lastError, code));
    }

    private static ProcessStartInfo CreateProcess(string folder, params string[] arguments)
    {
        var start = Tools.CreateEngineProcess(DownloadEngine.Live, folder);
        start.ArgumentList.Add("--no-config");
        if (Tools.Executable("ffmpeg") is string ffmpeg)
        {
            start.ArgumentList.Add("--ffmpeg-ffmpeg");
            start.ArgumentList.Add(ffmpeg);
        }
        foreach (string argument in arguments)
            start.ArgumentList.Add(argument);
        return start;
    }

    private static string StreamUrl(Uri url) => url.AbsolutePath.EndsWith(".m3u8", StringComparison.OrdinalIgnoreCase)
        ? "hls://" + url.AbsoluteUri : url.AbsoluteUri;

    internal static string Explain(string? error, int code)
    {
        string message = error ?? "";
        if (message.Contains("No plugin", StringComparison.OrdinalIgnoreCase))
            return "Streamlink does not support this URL. Paste the direct livestream or channel link.";
        if (message.Contains("No playable streams", StringComparison.OrdinalIgnoreCase)
            || message.Contains("offline", StringComparison.OrdinalIgnoreCase))
            return "No playable streams are available. The channel may be offline.";
        if (message.Contains("ffmpeg", StringComparison.OrdinalIgnoreCase)
            && (message.Contains("not found", StringComparison.OrdinalIgnoreCase)
                || message.Contains("required", StringComparison.OrdinalIgnoreCase)))
            return "This stream needs FFmpeg. Locate ffmpeg.exe in Settings → Tool paths.";
        if (message.Contains("Available streams", StringComparison.OrdinalIgnoreCase))
            return "That quality is unavailable. Use Find qualities or select Best available.";
        return message.Length > 0 ? message : $"Streamlink exited with code {code}. Check the link and try again.";
    }

    private static string FormatDuration(TimeSpan duration) =>
        $"{(int)duration.TotalHours:00}:{duration.Minutes:00}:{duration.Seconds:00}";

    private static string Size(double bytes) => bytes >= 1048576
        ? (bytes / 1048576).ToString("0.0", CultureInfo.CurrentCulture) + " MiB"
        : (bytes / 1024).ToString("0.0", CultureInfo.CurrentCulture) + " KiB";
}
