using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using YtDlpDesktop;

internal static class LiveSmoke
{
    internal static async Task RunAsync(string folder)
    {
        if (!Tools.IsReady(DownloadEngine.Live))
            throw new InvalidOperationException("Streamlink is required for the livestream smoke test.");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(75));
        string segment = Path.Combine(folder, "test.ts");
        int code = await Tools.RunFfmpegAsync(folder,
            ["-hide_banner", "-loglevel", "error", "-f", "lavfi", "-i", "sine=frequency=440", "-t", "2",
                "-c:a", "aac", "-f", "mpegts", segment], Console.WriteLine, timeout.Token);
        Require(code == 0, "Could not generate HLS media.");

        var socket = new TcpListener(IPAddress.Loopback, 0);
        socket.Start();
        int port = ((IPEndPoint)socket.LocalEndpoint).Port;
        socket.Stop();
        string local = $"http://127.0.0.1:{port}/";
        using var listener = new HttpListener();
        listener.Prefixes.Add(local);
        listener.Start();
        var server = ServeAsync(listener, File.ReadAllBytes(segment));
        try
        {
            Uri vod = new(local + "master.m3u8");
            var qualities = await LiveStreams.QualitiesAsync(vod, timeout.Token);
            Require(qualities.Contains("best") && qualities.Contains("720p"), "The HLS quality list was not parsed.");
            await ExpectFailureAsync(() => LiveStreams.QualitiesAsync(new Uri(local + "unrecognized"), timeout.Token),
                "does not support");
            Require(LiveStreams.Explain("No playable streams found on this URL", 1).Contains("offline"),
                "Offline error mapping failed.");

            var options = new DownloadOptions(DownloadEngine.Live, folder, "Recording") { RemuxRecording = true };
            var messages = new ConcurrentQueue<string>();
            await LiveStreams.RecordAsync(vod, options, messages.Enqueue, timeout.Token);
            string finished = ReportedFile(messages);
            Require(Path.GetExtension(finished) == ".mp4" && new FileInfo(finished).Length > 0, "Remuxed recording missing.");
            messages.Clear();

            using var stop = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token);
            try
            {
                await LiveStreams.RecordAsync(new Uri(local + "live.m3u8"), options with { RemuxRecording = false }, line =>
                {
                    messages.Enqueue(line);
                    if (line.StartsWith("Recording ·", StringComparison.Ordinal))
                        stop.Cancel();
                }, stop.Token);
                throw new InvalidOperationException("Live recording did not stop on cancellation.");
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested && !timeout.IsCancellationRequested) { }
            string partial = ReportedFile(messages);
            Require(new FileInfo(partial).Length > 0, "Stopping lost the recording.");

            var history = new RecordingHistory(Path.Combine(folder, "recording-history.json"));
            var stopped = new DownloadJob(vod, options) { FilePath = partial, State = JobState.Stopped, Detail = "Recording kept." };
            stopped.AppendActivity("Recorded a partial stream.");
            history.Save([stopped, new DownloadJob(vod, options with { WatchLive = true }) { State = JobState.Complete }]);
            var restored = history.Load().Single();
            Require(restored.FilePath == partial && restored.State == JobState.Stopped && restored.Activity.Any(),
                "Recording history did not restore the stopped recording.");

            string playerLog = Path.Combine(folder, "player.log");
            Tools.Link("VLC", Environment.ProcessPath!);
            Environment.SetEnvironmentVariable("YTDLP_TEST_PLAYER_OUTPUT", playerLog);
            try
            {
                string[] files = Directory.GetFiles(folder, "*.ts");
                await LiveStreams.WatchAsync(vod, "best", Console.WriteLine, timeout.Token);
                for (int attempt = 0; attempt < 30 && !File.Exists(playerLog); attempt++)
                    await Task.Delay(100, timeout.Token);
                Require(long.TryParse(File.ReadAllText(playerLog), out long played) && played > 0
                    && Directory.GetFiles(folder, "*.ts").SequenceEqual(files), "Player did not receive a streamed recording.");
            }
            finally
            {
                Tools.Unlink("VLC");
                Environment.SetEnvironmentVariable("YTDLP_TEST_PLAYER_OUTPUT", null);
            }
            Console.WriteLine("Streamlink quality lookup, recording, remux, cancellation, playback pipe, and history verified.");
        }
        finally
        {
            listener.Stop();
            try { await server; }
            catch (Exception error) when (error is HttpListenerException or ObjectDisposedException) { }
        }
    }

    private static async Task ServeAsync(HttpListener listener, byte[] segment)
    {
        try
        {
            while (listener.IsListening)
            {
                var context = await listener.GetContextAsync();
                try
                {
                    string? path = context.Request.Url?.AbsolutePath;
                    const string media = "#EXTM3U\n#EXT-X-VERSION:3\n#EXT-X-TARGETDURATION:2\n#EXT-X-MEDIA-SEQUENCE:0\n#EXTINF:2,\ntest.ts\n";
                    string? playlist = path switch
                    {
                        "/master.m3u8" => "#EXTM3U\n#EXT-X-STREAM-INF:BANDWIDTH=128000,RESOLUTION=1280x720\nvideo.m3u8\n",
                        "/video.m3u8" => media + "#EXT-X-ENDLIST\n",
                        "/live.m3u8" => media,
                        _ => null
                    };
                    byte[] body = path == "/test.ts" ? segment : playlist is null ? [] : Encoding.UTF8.GetBytes(playlist);
                    context.Response.StatusCode = body.Length > 0 ? 200 : 404;
                    context.Response.ContentType = path == "/test.ts" ? "video/mp2t" : "application/vnd.apple.mpegurl";
                    context.Response.ContentLength64 = body.Length;
                    await context.Response.OutputStream.WriteAsync(body);
                }
                catch (IOException) { }
                finally { context.Response.Close(); }
            }
        }
        catch (ObjectDisposedException) { }
    }

    private static string ReportedFile(IEnumerable<string> messages) => JsonSerializer.Deserialize<string>(
        messages.Last(line => line.StartsWith("DESKTOP_FILE|", StringComparison.Ordinal))[13..])!;

    private static async Task ExpectFailureAsync(Func<Task> run, string reason)
    {
        try { await run(); }
        catch (IOException error) when (error.Message.Contains(reason, StringComparison.OrdinalIgnoreCase)) { return; }
        throw new InvalidOperationException("Did not report the expected Streamlink error: " + reason);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }
}
