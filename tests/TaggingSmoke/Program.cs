using System.Diagnostics;
using System.Drawing.Imaging;
using System.Text.Json;
using YtDlpDesktop;

if (args.Length == 0 && Environment.GetEnvironmentVariable("RUNNER_ENVIRONMENT") == "github-hosted"
    && Environment.GetEnvironmentVariable("GITHUB_HEAD_REF") == "optional-tool-setup")
{
    var originalPath = Environment.GetEnvironmentVariable("PATH");
    Environment.SetEnvironmentVariable("PATH", Environment.SystemDirectory);
    using var deadline = new System.Threading.Timer(_ => Environment.FailFast("Setup timed out"), null, 125000, -1);
    var thread = new Thread(TestDesktop);
    thread.SetApartmentState(ApartmentState.STA);
    thread.Start();
    thread.Join();
    Environment.SetEnvironmentVariable("PATH", originalPath);
    await TestOutput();
}

static IEnumerable<Control> Children(Control parent)
{
    foreach (Control child in parent.Controls)
    {
        yield return child;
        foreach (var nested in Children(child))
            yield return nested;
    }
}

static void TestDesktop()
{
    Application.SetHighDpiMode(HighDpiMode.SystemAware);
    Application.EnableVisualStyles();
    Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
    if (!ToolSetupWindow.ShouldPrompt)
        throw new Exception("Missing initial prompt");
    using (var setup = new ToolSetupWindow())
    {
        setup.Show();
        Application.DoEvents();
        var checks = Children(setup).OfType<CheckBox>().ToArray();
        if (checks.Count(c => c.Checked) != 3)
            throw new Exception("Unexpected installed tool");
        checks[0].Checked = false;
        Children(setup).OfType<Button>().Single(b => b.Text == "Download selected");
        Children(setup).OfType<Button>().Single(b => b.Text == "Decline").PerformClick();
        if (setup.Visible || ToolSetupWindow.ShouldPrompt || Directory.Exists(Tools.InstallDirectory))
            throw new Exception("Decline failed");
        Console.WriteLine("VERIFY declined and saved preference");
    }
    using var main = new MainWindow();
    main.Show();
    Application.DoEvents();
    var quality = Children(main).OfType<ComboBox>().Single(c => c.AccessibleName == "Quality");
    quality.SelectedIndex = 3;
    main.Size = main.MinimumSize;
    foreach (var state in new[] { FormWindowState.Normal, FormWindowState.Maximized })
    {
        main.WindowState = state;
        Application.DoEvents();
        foreach (var box in Children(main).OfType<ComboBox>().Where(c => c.Visible))
        {
            int usable = box.Width - box.LogicalToDeviceUnits(32);
            foreach (var item in box.Items)
            {
                int needed = TextRenderer.MeasureText(item.ToString(), box.Font, Size.Empty,
                    TextFormatFlags.NoPadding | TextFormatFlags.SingleLine).Width;
                if (needed > usable)
                    throw new Exception($"{item} needs {needed} of {usable} px");
            }
            Console.WriteLine($"VERIFY {state} {box.Text} fits {usable} px");
        }
    }
    using var dialog = new ToolSetupWindow();
    dialog.Show(main);
    dialog.FormClosing += (_, e) => Console.WriteLine("VERIFY closing " + e.CloseReason + " " + e.Cancel);
    Application.DoEvents();
    Button Find(string name) => Children(dialog).OfType<Button>().Single(b => b.Text == name);
    Find("Download all tools").PerformClick();
    Find("Cancel").PerformClick();
    while (!Find("Download all tools").Enabled)
    {
        Application.DoEvents();
        Thread.Sleep(20);
    }
    if (!dialog.Visible || Directory.Exists(Tools.InstallDirectory))
        throw new Exception("Cancellation failed");
    Console.WriteLine("VERIFY cancelled setup");
    Find("Download all tools").PerformClick();
    string last = "";
    while (dialog.Visible)
    {
        Application.DoEvents();
        string status = string.Join(" ", Children(dialog).OfType<Label>().Select(l => l.Text));
        if (status != last)
            Console.WriteLine("VERIFY " + status);
        last = status;
        if (status.Contains("cancelled") || status.Contains("interrupted"))
            throw new Exception(status);
        Thread.Sleep(30);
    }
    Tools.RefreshDiscovery();
    foreach (var name in new[] { "yt-dlp", "ffmpeg", "ffprobe", "deno" })
    {
        if (Tools.Executable(name) != Path.Combine(Tools.InstallDirectory, name + ".exe"))
            throw new Exception("Missing " + name);
        Console.WriteLine("VERIFY detected " + name);
    }
    main.Close();
}

static async Task TestOutput()
{
    var source = Directory.CreateTempSubdirectory();
    await RunAsync("ffmpeg", "-v", "error", "-f", "lavfi", "-i", "color=blue:s=1920x1080:r=10:d=2",
        "-f", "lavfi", "-i", "sine=duration=2", "-c:v", "libx264", "-preset", "ultrafast", "-c:a", "aac",
        "-f", "hls", "-hls_time", "2", Path.Combine(source.FullName, "clip.m3u8"));
    File.WriteAllText(Path.Combine(source.FullName, "master.m3u8"),
        "#EXTM3U\n#EXT-X-STREAM-INF:BANDWIDTH=1000000,RESOLUTION=1920x1080\nclip.m3u8\n");
    using var server = Process.Start(new ProcessStartInfo("python")
    {
        UseShellExecute = false, WorkingDirectory = source.FullName,
        Arguments = "-m http.server 18945 --bind 127.0.0.1"
    })!;
    try
    {
        await Task.Delay(1500);
        foreach (string format in new[] { "mp4", "mp3" })
        {
            string dest = Directory.CreateTempSubdirectory().FullName;
            var options = new DownloadOptions(DownloadEngine.Video, dest, format)
                { Container = format, Audio = format == "mp3", Height = format == "mp4" ? "1080" : null };
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            int result = await Tools.DownloadMediaAsync(new Uri("http://127.0.0.1:18945/master.m3u8"), options, Console.WriteLine, timeout.Token);
            if (result != 0)
                throw new Exception("Failed " + format);
            string file = Directory.GetFiles(dest, "*." + format).Single();
            string info = await RunAsync("ffprobe", "-v", "error", "-show_entries", "stream=codec_name,height", file);
            Console.WriteLine("VERIFY " + format + " " + info);
            if (!info.Contains(format == "mp4" ? "height=1080" : "codec_name=mp3"))
                throw new Exception("Invalid output");
        }
    }
    finally { if (!server.HasExited) server.Kill(true); }
}

if (args.Contains("--play-and-exit") && Environment.GetEnvironmentVariable("YTDLP_TEST_PLAYER_OUTPUT") is string playerLog)
{
    using var input = Console.OpenStandardInput();
    byte[] buffer = new byte[8192];
    long total = 0;
    int count;
    while ((count = await input.ReadAsync(buffer)) > 0)
        total += count;
    File.WriteAllText(playerLog, total.ToString());
    return;
}

const string source = """
    {"title":"Example Artist - Example Song (Official Audio)","release_date":"20250401"}
    """;
MusicTags parsed = MusicLookup.ReadSource(source);
if (parsed.Title != "Example Song" || parsed.Artist != "Example Artist" || parsed.Year != "2025")
    throw new InvalidOperationException("The source title, artist, and year were not parsed.");
const string radio = "https://www.youtube.com/watch?v=RctnuYJ0vuE&list=RDRctnuYJ0vuE&start_radio=1";
string? videoId = Tools.YouTubeVideoId(new Uri(radio));
if (videoId != "RctnuYJ0vuE" || Tools.YouTubeVideoId(new Uri("https://www.youtube.com/playlist?list=RD123")) is not null)
    throw new InvalidOperationException("Could not identify a single YouTube video in a radio link.");

const string catalog = """
    {"id":"abcdefghijk","track":"Example Song","artists":["Example Artist"],"album":"Example Album",
    "thumbnails":[{"width":1200,"height":1200,"url":"https://example.com/untrusted"},
    {"width":640,"height":640,"url":"https://lh3.googleusercontent.com/album-art"},
    {"width":1280,"height":720,"url":"https://i.ytimg.com/video-thumbnail"}]}
    """;
var catalogMatch = MusicLookup.ReadYouTubeMusicMatch(catalog, requireCatalogTags: true);
if (catalogMatch?.Tags is not { Artist: "Example Artist", Album: "Example Album",
    Cover: { YouTubeMusicArtwork: "https://lh3.googleusercontent.com/album-art", YouTubeVideoId: "abcdefghijk" } })
    throw new InvalidOperationException("YouTube Music catalog tags or artwork were not identified.");
const string flat = """{"id":"abcdefghijk","title":"Example Song","uploader":"Example Artist"}""";
if (MusicLookup.ReadYouTubeMusicMatch(flat, requireCatalogTags: true) is not null
    || MusicLookup.ReadYouTubeMusicMatch(flat, requireCatalogTags: false)?.Tags.Artist != "Example Artist")
    throw new InvalidOperationException("Search suggestions and automatic YouTube Music matches need different evidence.");
var supplemented = catalogMatch.Tags.WithFallback(new MusicTags("Alternate title", Album: "Wrong album", Track: "4"));
if (supplemented.Title != "Example Song" || supplemented.Album != "Example Album" || supplemented.Track != "4")
    throw new InvalidOperationException("Fallback tags should only fill missing fields.");

var work = Directory.CreateTempSubdirectory("yt-dlp-tagging-smoke-");
try
{
    if (args.Contains("--streamlink"))
    {
        await LiveSmoke.RunAsync(work.FullName);
        return;
    }
    var presets = new MusicTagPresets(Path.Combine(work.FullName, "presets"));
    var savedTags = new MusicTags("Smoke", "Cowbell Cult", Album: "Cowbell Cult, Vol. 1",
        Cover: new CoverChoice(YouTubeVideoId: videoId));
    presets.Save(new Uri(radio), savedTags);
    var shortLink = new Uri($"https://youtu.be/{videoId}");
    if (presets.Load(shortLink) != savedTags || presets.Load(new Uri("https://youtu.be/abcdefghijk")) is not null)
        throw new InvalidOperationException("Saved tags were not matched to the correct video.");
    var revised = savedTags with { Artist = "Cowbell Cult, Joehdah", Cover = null };
    presets.Save(shortLink, revised);
    if (presets.Load(new Uri(radio)) != revised)
        throw new InvalidOperationException("A new save did not replace the previous tags.");
    var otherLink = new Uri("https://soundcloud.com/artist/track");
    var otherTags = new MusicTags("Another song", "Another artist");
    presets.Save(otherLink, otherTags);
    var presetFolder = Path.Combine(work.FullName, "presets");
    File.WriteAllText(Path.Combine(presetFolder, "broken.json"), "{");
    foreach (string path in Directory.EnumerateFiles(presetFolder, "*.json"))
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(-1));
    presets.Save(otherLink, otherTags);
    if (!presets.History().Select(entry => entry.Tags).SequenceEqual(new[] { otherTags, revised }))
        throw new InvalidOperationException("Tag history must include all saved links, newest first, and skip corrupt files.");
    var original = presets.History().Single(entry => entry.Tags == revised);
    presets.Save(otherLink, revised);
    var edited = revised with { Title = "Corrected title", Cover = savedTags.Cover };
    presets.Update(original, edited);
    if (presets.Load(shortLink) != edited || presets.Load(otherLink) != revised || presets.History().Length != 2)
        throw new InvalidOperationException("Editing a saved entry must update its original link and preserve other entries.");

    string existing = Path.Combine(work.FullName, $"Smoke [{videoId}].mp3");
    string index = Path.Combine(work.FullName, "tag-index");
    File.WriteAllBytes(existing, [1]);
    if (MusicTagWriter.FindAudio(null, work.FullName, "mp3", videoId, index) != existing)
        throw new InvalidOperationException("The existing audio file was not found by video ID.");
    var song = new MusicTags("Smoke", "Cowbell Cult");
    string clean = MusicTagWriter.RenameAudio(existing, song, videoId, index);
    if (!File.Exists(clean) || Path.GetFileName(clean) != "Cowbell Cult - Smoke.mp3"
        || MusicTagWriter.FindAudio(null, work.FullName, "mp3", videoId, index) != clean)
        throw new InvalidOperationException("The renamed file could not be reused.");
    const string otherVideo = "abcdefghijk";
    string collision = Path.Combine(work.FullName, $"Smoke [{otherVideo}].mp3");
    File.WriteAllBytes(collision, [2]);
    string other = MusicTagWriter.RenameAudio(collision, song, otherVideo, index);
    if (Path.GetFileName(other) != "Cowbell Cult - Smoke (2).mp3" || File.ReadAllBytes(clean)[0] != 1
        || MusicTagWriter.FindAudio(null, work.FullName, "mp3", otherVideo, index) != other)
        throw new InvalidOperationException("A second recording did not get its own filename.");
    File.WriteAllBytes(clean, [3, 4]);
    if (MusicTagWriter.FindAudio(null, work.FullName, "mp3", videoId, index) is not null)
        throw new InvalidOperationException("A replacement file was incorrectly treated as the original recording.");
    File.WriteAllBytes(existing, [1]);
    File.WriteAllBytes(Path.Combine(work.FullName, $"Another title [{videoId}].mp3"), [1]);
    if (MusicTagWriter.FindAudio(null, work.FullName, "mp3", videoId, index) is not null)
        throw new InvalidOperationException("An ambiguous audio file was selected for tagging.");
    string cover = Path.Combine(work.FullName, "cover.png");
    using (var image = new Bitmap(64, 64))
    {
        using var drawing = Graphics.FromImage(image);
        drawing.Clear(Color.MediumAquamarine);
        image.Save(cover, ImageFormat.Png);
    }
    var tags = new MusicTags("Test Song café", "Track Artist", "Album Artist", "Test Album", "7", "2025",
        "Jazz", new CoverChoice(LocalPath: cover));
    foreach (var (format, encoder) in new[] { ("mp3", "libmp3lame"), ("m4a", "aac"), ("flac", "flac"), ("opus", "libopus") })
    {
        string file = Path.Combine(work.FullName, $"track.{format}");
        await RunAsync("ffmpeg", "-v", "error", "-f", "lavfi", "-i", "sine=frequency=440:duration=0.3", "-c:a", encoder, file);
        string AudioHash() => RunAsync("ffmpeg", "-v", "error", "-i", file, "-map", "0:a", "-c", "copy",
            "-f", "hash", "-hash", "sha256", "-").GetAwaiter().GetResult();
        string before = AudioHash();
        string? note = await MusicTagWriter.WriteAsync(file, work.FullName, tags, Console.WriteLine, CancellationToken.None);
        if (note is not null || before != AudioHash())
            throw new InvalidOperationException($"{format}: missing cover or changed audio packets");

        using var probe = JsonDocument.Parse(await RunAsync("ffprobe", "-v", "error", "-show_format", "-show_streams", "-of", "json", file));
        var streams = probe.RootElement.GetProperty("streams").EnumerateArray().ToArray();
        var audio = streams.Single(stream => stream.GetProperty("codec_type").GetString() == "audio");
        var actual = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (var objectWithTags in new[] { probe.RootElement.GetProperty("format"), audio })
            if (objectWithTags.TryGetProperty("tags", out var data))
                foreach (var entry in data.EnumerateObject())
                    actual[entry.Name] = entry.Value.GetString();
        foreach (var (key, expected) in tags.Fields())
        {
            string? value = actual.GetValueOrDefault(key);
            if (key == "track")
                value ??= actual.GetValueOrDefault("tracknumber");
            if (value != expected)
                throw new InvalidOperationException($"{format}: expected {key}={expected}, got {value ?? "(missing)"}.");
        }
        if (!streams.Any(stream => stream.GetProperty("disposition").GetProperty("attached_pic").GetInt32() == 1))
            throw new InvalidOperationException($"{format}: FFprobe did not find embedded artwork.");
        Console.WriteLine($"{format}: all tags and embedded artwork verified, audio packets unchanged.");
    }
}
finally { work.Delete(recursive: true); }

static async Task<string> RunAsync(string name, params string[] args)
{
    using var run = new Process
    {
        StartInfo = new ProcessStartInfo(Tools.Executable(name) ?? throw new FileNotFoundException(name))
        {
            UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = System.Text.Encoding.UTF8
        }
    };
    foreach (string arg in args)
        run.StartInfo.ArgumentList.Add(arg);
    run.Start();
    Task<string> output = run.StandardOutput.ReadToEndAsync();
    Task<string> error = run.StandardError.ReadToEndAsync();
    await run.WaitForExitAsync();
    if (run.ExitCode != 0)
        throw new InvalidOperationException($"{name}: {await error}");
    return await output;
}
