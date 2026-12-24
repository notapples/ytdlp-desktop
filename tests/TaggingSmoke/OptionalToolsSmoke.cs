using System.Diagnostics;
using YtDlpDesktop;

internal static class OptionalToolsSmoke
{
    internal static async Task VerifyAsync(string file)
    {
        foreach (var engine in new[] { ToolInstaller.Spot, ToolInstaller.Stream })
            if (!engine.Optional || !ToolInstaller.Packages.Contains(engine) || engine.Sha256?.Length != 64)
                throw new Exception("Optional engine setup changed.");

        using (var fixture = new PortableFixture())
        {
            fixture.Verify();
        }

        const string json = """
            {"media":{"track":[{"@type":"General","Format":"MPEG-4","Duration":"121.0"},
             {"@type":"Video","Format":"AVC","Width":"1920","Height":"1080","FrameRate":"60.0","HDR_Format":"HDR10"},
             {"@type":"Audio","Format":"AAC","Channels":"2","BitRate":"192000"}]}}
            """;
        int scans = 0;
        using var cache = new MediaInspection(async (_, _, token) =>
        {
            Interlocked.Increment(ref scans);
            await Task.Delay(20, token);
            return MediaInspection.Parse(json, 1024);
        });
        string copy = file + ".test";
        File.Copy(file, copy);
        var first = cache.ReadAsync(copy, "mediainfo");
        var second = cache.ReadAsync(copy, "mediainfo");
        var report = await first;
        if (first != second || first != cache.ReadAsync(copy, "mediainfo") || scans != 1 ||
            !report.Summary.Contains("1920 × 1080") || !report.Summary.Contains("HDR10") ||
            !report.Summary.Contains("192 kb/s") || !report.Details.Contains("Channels"))
            throw new InvalidOperationException("Bad media preview or duplicate file scan.");
        File.AppendAllText(copy, "x");
        await cache.ReadAsync(copy, "mediainfo");
        File.SetLastWriteTimeUtc(copy, DateTime.UtcNow.AddMinutes(-5));
        await cache.ReadAsync(copy, "mediainfo");
        if (scans != 3) throw new InvalidOperationException("Stale media cache.");
        File.Delete(copy);

        static string[] Args(int count)
        {
            var start = new ProcessStartInfo();
            Tools.AddVideoArguments(start, new DownloadOptions(DownloadEngine.Video, ".", "MP4")
            {
                AriaConnections = count, Container = "mp4", Metadata = true,
                Segments = new SegmentProfile(SegmentMode.Remove, SegmentKind.Sponsor)
            });
            return start.ArgumentList.ToArray();
        }
        var links = Tools.LinkedPaths();
        try
        {
            Tools.Link("aria2c", file);
            string[] active = Args(4);
            if (Args(0).Contains("--downloader") || Args(99).Contains("--downloader") ||
                !active.Contains("http:" + file) || !active.Contains("aria2c:-x4 -s4 -j1") ||
                !active.Contains("--sponsorblock-remove") || !active.Contains("--embed-metadata"))
                throw new InvalidOperationException("Incorrect aria2 routing.");
        }
        finally { Tools.LoadLinks(links); }

        bool optional = Environment.GetEnvironmentVariable("YTDLP_VERIFY_OPTIONAL_TOOLS") == "1";
        bool hostedPush = Environment.GetEnvironmentVariable("RUNNER_ENVIRONMENT") == "github-hosted"
            && Environment.GetEnvironmentVariable("GITHUB_EVENT_NAME") == "push";
        if (!optional && !hostedPush) return;
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(6));
        foreach (var engine in new[] { ToolInstaller.Spot, ToolInstaller.Stream })
        {
            await ToolInstaller.InstallAsync(engine, timeout.Token);
            string path = Tools.Executable(engine.Names.Single())
                ?? throw new InvalidOperationException($"{engine.Label} was not discovered after setup.");
            var info = new ProcessStartInfo(path) { UseShellExecute = false };
            info.ArgumentList.Add("--version");
            using var check = Process.Start(info)!;
            await check.WaitForExitAsync(timeout.Token);
            if (check.ExitCode != 0) throw new InvalidOperationException($"{engine.Label} failed to launch.");
            Console.WriteLine($"Verified {engine.Label} at {path}");
        }
        if (!optional) return;
        foreach (var package in new[] { ToolInstaller.Media, ToolInstaller.Aria })
            await ToolInstaller.InstallAsync(package, timeout.Token);
        using var real = new MediaInspection();
        var inspection = await real.ReadAsync(file, Tools.Executable("mediainfo")!);
        if (!inspection.Details.Contains("AUDIO")) throw new InvalidOperationException("MediaInfo missed audio.");
        var version = new ProcessStartInfo(Tools.Executable("aria2c")!) { UseShellExecute = false };
        version.ArgumentList.Add("--version");
        using var process = Process.Start(version)!;
        await process.WaitForExitAsync(timeout.Token);
        if (process.ExitCode != 0) throw new InvalidOperationException("aria2 failed to start.");
        await VerifyTransferAsync(file, timeout.Token);
    }

    private static async Task VerifyTransferAsync(string file, CancellationToken token)
    {
        await ToolInstaller.InstallAsync(ToolInstaller.Packages.Single(p => p.Label == "yt-dlp"), token);
        using var socket = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        socket.Start();
        int port = ((System.Net.IPEndPoint)socket.LocalEndpoint).Port;
        socket.Stop();
        string local = $"http://127.0.0.1:{port}/";
        using var server = new System.Net.HttpListener();
        server.Prefixes.Add(local);
        server.Start();
        var bytes = File.ReadAllBytes(file);
        async Task Serve()
        {
            while (server.IsListening)
            {
                System.Net.HttpListenerContext request;
                try { request = await server.GetContextAsync(); }
                catch (Exception) when (!server.IsListening) { return; }
                using var reply = request.Response;
                reply.ContentType = "audio/mpeg";
                reply.ContentLength64 = bytes.Length;
                if (request.Request.HttpMethod != "HEAD")
                    try { await reply.OutputStream.WriteAsync(bytes, token); }
                    catch (System.Net.HttpListenerException) { }
            }
        }
        var serve = Serve();
        try
        {
            string folder = Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(file)!, "direct test")).FullName;
            var start = Tools.CreateEngineProcess(DownloadEngine.Video, folder);
            Tools.AddVideoArguments(start, new DownloadOptions(DownloadEngine.Video, folder, "Best") { AriaConnections = 4 });
            start.ArgumentList.Add("--verbose");
            start.ArgumentList.Add("--");
            start.ArgumentList.Add(local + "direct.mp3");
            var messages = new System.Collections.Concurrent.ConcurrentQueue<string>();
            int code = await Tools.RunAsync(start, messages.Enqueue, token);
            if (code != 0 || !messages.Any(line => line.Contains("Invoking aria2c", StringComparison.OrdinalIgnoreCase))
                || !File.ReadAllBytes(Directory.GetFiles(folder, "*.mp3").Single()).SequenceEqual(bytes))
                throw new InvalidOperationException("Direct aria2 transfer failed. " + string.Join("\n", messages.TakeLast(12)));
        }
        finally { server.Stop(); await serve; }
    }


    private sealed class PortableFixture : IDisposable
    {
        private readonly DirectoryInfo temp = Directory.CreateTempSubdirectory();

        internal void Verify()
        {
            string zip = Path.Combine(temp.FullName, "fixture.zip");
            using (var archive = System.IO.Compression.ZipFile.Open(zip, System.IO.Compression.ZipArchiveMode.Create))
                foreach (string path in new[] { "bin/streamlink.exe", "lib/runtime.dat" })
                {
                    using var output = archive.CreateEntry(ToolInstaller.StreamRoot + "/" + path).Open();
                    output.WriteByte(42);
                }
            ToolInstaller.InstallPortable(zip, temp.FullName, temp.FullName, CancellationToken.None);
            foreach (string path in new[] { "bin/streamlink.exe", "lib/runtime.dat" })
                if (!File.Exists(Path.Combine(temp.FullName, "streamlink", path)))
                    throw new Exception("Incomplete portable installation.");
        }

        public void Dispose() => temp.Delete(true);
    }
}
