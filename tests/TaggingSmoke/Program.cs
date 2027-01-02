using System.Diagnostics;
using System.Drawing.Imaging;
using System.Text.Json;
using YtDlpDesktop;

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

if (!args.Contains("--streamlink"))
{
    HistorySmoke.Verify();
    ClipSmoke.Verify();
    UpdateSmoke.Verify();
    var releases = ReleaseHistory.Read();
    if (releases.Length == 0 || releases[0].Version.ToString() != AppUpdate.Current.ToString(3)
        || releases.Select(entry => entry.Version).Distinct().Count() != releases.Length
        || releases.Any(entry => string.IsNullOrWhiteSpace(entry.Notes)))
        throw new InvalidOperationException("Include unique release notes for the current version.");
    var markerFolder = Directory.CreateTempSubdirectory();
    try
    {
        bool Launch(int build, bool existing, bool restarted) =>
            ReleaseHistory.RecordLaunch(markerFolder.FullName, new Version(0, 7, build, 0), existing, restarted);
        if (Launch(14, false, false) || Launch(14, true, false) || !Launch(15, true, true)
            || Launch(15, true, true) || Launch(14, true, false) || Launch(15, true, false)
            || !Launch(17, true, false))
            throw new InvalidOperationException("Incorrect update notice after launch or rollback.");
        File.Delete(Path.Combine(markerFolder.FullName, "last-version"));
        if (!Launch(15, true, false) || Launch(15, true, false))
            throw new InvalidOperationException("Missing migration from an untracked installation.");
    }
    finally { markerFolder.Delete(true); }
    const string trackLink = "https://open.spotify.com/track/0123456789012345678901";
    if (SpotifyCatalog.Canonical("https://open.spotify.com/intl-us/artist/0123456789012345678901?si=test", "artist")
        != "https://open.spotify.com/artist/0123456789012345678901")
        throw new InvalidOperationException("Artist share URL normalization failed.");
    var artistCatalog = SpotifyCatalog.Parse(JsonSerializer.Serialize(new[] {
        new { url = trackLink, name = "First", album_name = "Album" },
        new { url = trackLink + "?si=share", name = "Duplicate", album_name = "Album" }
    }));
    if (artistCatalog.Length != 1 || artistCatalog[0].Link != trackLink || artistCatalog[0].Name != "First")
        throw new InvalidOperationException("Spotify artistCatalog export failed.");
    try { SpotifyCatalog.Parse("[]"); throw new InvalidOperationException("Accepted empty catalog."); }
    catch (InvalidDataException) { }
    if (MainWindow.DefaultFormatIndex(DownloadEngine.Video) != 1 || MainWindow.DefaultFormatIndex(DownloadEngine.Music) != 0)
        throw new InvalidOperationException("Automatic format defaults changed.");
    OptionsSmoke.Verify();
}

await VerifyConcurrencyAsync();

static async Task VerifyConcurrencyAsync()
{
    var defaults = new DesktopSettings(".", 1, 0, false, false, "en.*", false, false);
    if (defaults.DownloadLimit() != 5 || (defaults with { SimultaneousDownloads = 99 }).DownloadLimit() != 10
        || (defaults with { SimultaneousDownloads = 0 }).DownloadLimit() != 1)
        throw new InvalidOperationException("Invalid queue settings.");
    foreach (int limit in new[] { 1, 5, 10 })
    foreach (bool stopEarly in new[] { false, true })
    {
        var batch = Enumerable.Range(0, 65).Select(i => new DownloadJob(new Uri($"https://example.org/{i}"),
            new DownloadOptions(DownloadEngine.Video, ".", "MP3"))).ToList();
        using var stop = new CancellationTokenSource();
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int running = 0, started = 0;
        var run = DownloadQueue.RunAsync(batch, limit, _ => true, async job =>
        {
            Interlocked.Increment(ref started);
            if (Interlocked.Increment(ref running) > limit)
                throw new InvalidOperationException("Too many active downloads.");
            await gate.Task;
            await Task.Yield();
            job.State = stop.IsCancellationRequested ? JobState.Stopped :
                job == batch[0] ? JobState.Failed : JobState.Complete;
            Interlocked.Decrement(ref running);
        }, stop.Token);
        if (started != limit) throw new InvalidOperationException("Queue did not fill all slots.");
        if (stopEarly) stop.Cancel();
        gate.SetResult();
        await run.WaitAsync(TimeSpan.FromSeconds(15));
        if (running != 0 || started != (stopEarly ? limit : 65)
            || batch.Count(j => j.State == JobState.Queued) != (stopEarly ? 65 - limit : 0)
            || batch.Count(j => j.State == JobState.Complete) != (stopEarly ? 0 : 64))
            throw new InvalidOperationException("Queue lost, repeated or incorrectly stopped work.");
    }
    Console.WriteLine("65-job queue: concurrency, failure recovery and cancellation passed at 1, 5 and 10.");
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

if (Tools.IsPlaylist(new Uri(radio))
    || !Tools.IsPlaylist(new Uri("https://www.youtube.com/playlist?list=PL123"))
    || !Tools.IsPlaylist(new Uri("https://music.youtube.com/watch?v=abcdefghijk&list=PL123"))
    || Tools.IsPlaylist(new Uri("https://example.org/playlist?list=PL123")))
    throw new InvalidOperationException("Playlist detection changed.");
if (Tools.SpotifyQuery(new Uri("https://open.spotify.com/intl-us/track/abc123?si=share")) != "https://open.spotify.com/track/abc123")
    throw new InvalidOperationException("Spotify shared URL normalization failed.");
var spotStart = new ProcessStartInfo();
Tools.AddSpotifyQuery(spotStart, new Uri("https://open.spotify.com/playlist/abc?si=123"));
if (!spotStart.ArgumentList.SequenceEqual(new[] { "download", "https://open.spotify.com/playlist/abc" }))
    throw new InvalidOperationException("spotDL positional arguments are out of order.");
int bufferSignals = 0;
var burst = new MessageBuffer(() => bufferSignals++);
for (int i = 0; i < 2000; i++) burst.Add($"line {i}");
if (bufferSignals != 1 || burst.Take().Log.Length != 64 || burst.Take().Log.Length != 0)
    throw new InvalidOperationException("Output bursts must wake the UI once and drain completely.");
burst.Add("ERROR: HTTP Error 403: Forbidden");
if (bufferSignals != 2) throw new InvalidOperationException("Output did not wake after draining.");
var deniedJob = new DownloadJob(new Uri("https://example.invalid/test"),
    new DownloadOptions(DownloadEngine.Video, ".", "MP4"));
deniedJob.AppendActivity(burst.Take().Log.Single());
if (!MainWindow.ExplainFailure(deniedJob, 1).Contains("403"))
    throw new InvalidOperationException("Missing HTTP failure detail.");

var musicFailure = new DownloadJob(new Uri("https://open.spotify.com/track/abc123"),
    new DownloadOptions(DownloadEngine.Music, ".", "MP3"));
musicFailure.AppendActivity("HTTP Error 429: Too Many Requests");
if (!MainWindow.ExplainFailure(musicFailure, 1).Contains("Wait"))
    throw new InvalidOperationException("Missing rate limit guidance.");
var mp3Start = new ProcessStartInfo();
var audioOptions = new DownloadOptions(DownloadEngine.Video, ".", "MP3")
    { Playlist = true, Audio = true, Container = "mp3" };
var listUri = new Uri("https://www.youtube.com/playlist?list=PL123");
Tools.AddDownloadArguments(mp3Start, listUri, audioOptions);
var sampleUri = new Uri("https://youtube.com/watch?v=TpJ5mU_82-w");
foreach (var (link, options, expectSong) in new[]
{
    (sampleUri, audioOptions with { Playlist = false }, true),
    (listUri, audioOptions, true),
    (sampleUri, audioOptions with { Audio = false, Container = "mp4" }, false),
    (sampleUri, audioOptions with { Playlist = false, Tags = new MusicTags("Game Over VIP") }, false),
    (new Uri("https://example.org/video"), audioOptions, false),
    (new Uri("https://example.org/photos"), new DownloadOptions(DownloadEngine.Gallery, ".", "Gallery"), false)
})
{
    var command = new ProcessStartInfo();
    bool finish = Tools.AddDownloadArguments(command, link, options);
    var argv = command.ArgumentList.ToArray();
    int marker = Array.FindIndex(argv, x => x.StartsWith("after_move:DESKTOP_SONG|", StringComparison.Ordinal));
    if (Array.IndexOf(argv, "--") != argv.Length - 2 || !Uri.TryCreate(argv[^1], UriKind.Absolute, out _)
        || (options.Tags is null && argv[^1] != link.AbsoluteUri) || finish != expectSong
        || (marker >= 0) != expectSong || (finish && (marker < 1 || argv[marker - 1] != "--print")))
        throw new InvalidOperationException("Malformed downloader arguments: " + string.Join(" ", argv));
}
foreach (string flag in new[] { "--yes-playlist", "--embed-thumbnail", "--embed-metadata", "--extract-audio" })
    if (!mp3Start.ArgumentList.Contains(flag))
        throw new InvalidOperationException("Missing MP3 argument " + flag);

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
    presets.Delete(original);
    if (presets.Load(shortLink) is not null || presets.Load(otherLink) != revised || presets.History().Length != 1)
        throw new InvalidOperationException("Deleting saved tags must preserve other links.");
    presets.Delete(presets.History().Single());
    if (presets.History().Length != 0 || !File.Exists(Path.Combine(presetFolder, "broken.json")))
        throw new InvalidOperationException("Deleting the last entry must leave unrelated files alone.");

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
    if (Environment.GetEnvironmentVariable("YTDLP_TEST_REAL_CLI") == "1")
    {
        string root = Directory.CreateDirectory(Path.Combine(work.FullName, "Audio fixture")).FullName;
        string sourceAudio = Path.Combine(root, "source.wav");
        await RunAsync("ffmpeg", "-v", "error", "-f", "lavfi", "-i", "sine=duration=1", sourceAudio);
        string info = Path.Combine(root, "entry.info.json");
        File.WriteAllText(info, JsonSerializer.Serialize(new {
            id = "TpJ5mU_82-w", title = "Example Artist - Game Over VIP (Official Audio)",
            url = new Uri(sourceAudio).AbsoluteUri, ext = "wav", vcodec = "none", acodec = "pcm_s16le",
            thumbnail = new Uri(cover).AbsoluteUri, extractor = "generic", extractor_key = "Generic",
            webpage_url = sampleUri.AbsoluteUri
        }));
        var single = audioOptions with { Folder = root, Playlist = false };
        var cli = Tools.CreateEngineProcess(DownloadEngine.Video, root);
        bool finish = Tools.AddDownloadArguments(cli, sampleUri, single);
        // Replace only the positional input with a local fixture. Never contact YouTube in CI.
        cli.ArgumentList.RemoveAt(cli.ArgumentList.Count - 1);
        cli.ArgumentList.RemoveAt(cli.ArgumentList.Count - 1);
        cli.ArgumentList.Add("--enable-file-urls");
        cli.ArgumentList.Add("--load-info-json");
        cli.ArgumentList.Add(info);
        var log = new System.Collections.Concurrent.ConcurrentQueue<string>();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        int exit = await Tools.RunDownloadAsync(cli, single, finish, log.Enqueue, timeout.Token);
        string final = Path.Combine(root, "Game Over VIP.mp3");
        if (exit != 0 || !File.Exists(final) || log.LastOrDefault(x => x.StartsWith("DESKTOP_FILE|")) !=
            "DESKTOP_FILE|" + JsonSerializer.Serialize(final) || log.Any(x => x.Contains("not a valid URL")))
            throw new InvalidOperationException("yt-dlp processing failed: " + string.Join(Environment.NewLine, log));
        using var check = JsonDocument.Parse(await RunAsync("ffprobe", "-v", "error", "-show_format", "-show_streams", "-of", "json", final));
        var fields = check.RootElement.GetProperty("format").GetProperty("tags");
        if (fields.GetProperty("title").GetString() != "Game Over VIP" || fields.GetProperty("artist").GetString() != "Example Artist"
            || !check.RootElement.GetProperty("streams").EnumerateArray().Any(x => x.GetProperty("disposition").GetProperty("attached_pic").GetInt32() == 1))
            throw new InvalidOperationException("Expected song tags and embedded artwork.");
        Console.WriteLine("Real yt-dlp fixture passed: exit 0, clean filename, final path, artist, title and cover.");
    }
    var tags = new MusicTags("Test Song café", "Track Artist", "Album Artist", "Test Album", "7", "2025",
        "Jazz", new CoverChoice(LocalPath: cover));
    foreach (var (format, encoder) in new[] { ("mp3", "libmp3lame"), ("m4a", "aac"), ("flac", "flac"), ("opus", "libopus") })
    {
        string file = Path.Combine(work.FullName, $"track.{format}");
        await RunAsync("ffmpeg", "-v", "error", "-f", "lavfi", "-i", "sine=frequency=440:duration=0.3", "-c:a", encoder, file);
        if (format == "mp3") await OptionalToolsSmoke.VerifyAsync(file);
        string AudioHash() => RunAsync("ffmpeg", "-v", "error", "-i", file, "-map", "0:a", "-c", "copy",
            "-f", "hash", "-hash", "sha256", "-").GetAwaiter().GetResult();
        string before = AudioHash();
        string? note = await MusicTagWriter.WriteAsync(file, work.FullName, tags, Console.WriteLine, CancellationToken.None);
        if (note is not null || before != AudioHash())
            throw new InvalidOperationException($"{format}: missing cover or changed audio packets");

        if (format == "mp3")
        {
            string songJson = JsonSerializer.Serialize(new { filepath = file, id = "abc123def45",
                title = "Track Artist — Test Song café (Official Audio) [HD]", uploader = "Random channel" });
            await Tools.FinishSongAsync(songJson, new DownloadOptions(DownloadEngine.Video, work.FullName, "MP3")
                { Container = "mp3", Audio = true }, Console.WriteLine, CancellationToken.None);
            file = Path.Combine(work.FullName, "Test Song café.mp3");
            if (!File.Exists(file) || before != AudioHash())
                throw new InvalidOperationException("Auto naming failed or changed the audio.");
        }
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
