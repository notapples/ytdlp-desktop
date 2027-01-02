using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;

namespace YtDlpDesktop;

internal static class Tools
{
    internal static readonly string DataDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "YtDlpDesktop");
    internal static readonly string InstallDirectory = Path.Combine(DataDirectory, "tools");
    private static readonly Dictionary<string, string> Linked = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, string?> Detected = new(StringComparer.OrdinalIgnoreCase);
    internal static readonly EngineChoice[] Engines =
    [
        new(DownloadEngine.Video, "yt-dlp"), new(DownloadEngine.Music, "spotDL"), new(DownloadEngine.Gallery, "gallery-dl"),
        new(DownloadEngine.Live, "Streamlink")
    ];
    internal static readonly string[] CompanionNames = ["ffmpeg", "ffprobe", "deno"];
    internal static readonly string[] ToolNames = [.. Engines.Select(engine => engine.Label), .. CompanionNames, "VLC", "aria2c", "mediainfo"];

    internal static string Label(DownloadEngine engine) => Engines[(int)engine].Label;
    internal static string? Executable(DownloadEngine engine) => Executable(Label(engine));
    internal static bool IsReady(DownloadEngine engine) => Executable(engine) is not null;
    private static readonly HashSet<string> Disabled = new(StringComparer.OrdinalIgnoreCase);
    internal static bool IsDisabled(string name) => Disabled.Contains(name);
    internal static string[] DisabledNames() => Disabled.ToArray();
    internal static void Disable(string name) => Disabled.Add(name);
    internal static void Enable(string name) => Disabled.Remove(name);
    internal static void Link(string name, string path)
    {
        Enable(name);
        Linked[name] = path;
    }
    internal static void Unlink(string name) => Linked.Remove(name);
    internal static bool IsLinked(string name) => Linked.ContainsKey(name);
    internal static Dictionary<string, string> LinkedPaths() => new(Linked, StringComparer.OrdinalIgnoreCase);

    internal static void LoadLinks(Dictionary<string, string>? paths, string[]? disabled = null)
    {
        Disabled.Clear();
        Disabled.UnionWith(ToolNames.Intersect(disabled ?? [], StringComparer.OrdinalIgnoreCase));
        Linked.Clear();
        if (paths is null)
            return;
        foreach (var pair in paths)
            if (ToolNames.Contains(pair.Key, StringComparer.OrdinalIgnoreCase)
                && pair.Value is string path && Path.IsPathFullyQualified(path))
                Linked[pair.Key] = path;
    }

    internal static void RefreshDiscovery() => Detected.Clear();

    internal static string? Executable(string name) => IsDisabled(name) ? null : FindInstalled(name);

    internal static string? FindInstalled(string name)
    {
        if (Linked.TryGetValue(name, out string? path) && File.Exists(path))
            return path;
        if (Detected.TryGetValue(name, out path) && (path is null || File.Exists(path)))
            return path;
        string filename = name.ToLowerInvariant() + ".exe";
        string[] search = Environment.GetEnvironmentVariable("PATH")?.Split(Path.PathSeparator) ?? [];
        IEnumerable<string> candidates = new[] { AppContext.BaseDirectory }.Concat(search).Append(InstallDirectory);
        if (name.Equals("Streamlink", StringComparison.OrdinalIgnoreCase))
        {
            candidates = candidates.Append(Path.Combine(InstallDirectory, "streamlink", "bin"));
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            candidates = candidates.Concat(new[] { Environment.GetEnvironmentVariable("PIPX_BIN_DIR"),
                Environment.GetEnvironmentVariable("PIPX_GLOBAL_BIN_DIR"), Path.Combine(home, ".local", "bin") }.OfType<string>());
            candidates = candidates.Concat(new[] { Environment.GetEnvironmentVariable("PIPX_HOME"),
                Environment.GetEnvironmentVariable("PIPX_GLOBAL_HOME"), Path.Combine(local, "pipx", "pipx"),
                Path.Combine(home, "pipx"), Path.Combine(home, ".local", "pipx") }.OfType<string>()
                .Where(directory => !string.IsNullOrWhiteSpace(directory))
                .Select(directory => Path.Combine(directory, "venvs", "streamlink", "Scripts")));
        }
        if (name.Equals("VLC", StringComparison.OrdinalIgnoreCase))
            candidates = candidates.Concat(new[] { Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86) }
                .Where(directory => directory.Length > 0).Select(directory => Path.Combine(directory, "VideoLAN", "VLC")));
        foreach (string entry in candidates)
        {
            string directory = Environment.ExpandEnvironmentVariables(entry.Trim().Trim('"'));
            if (!Path.IsPathFullyQualified(directory))
                continue;
            string candidate = Path.Combine(directory, filename);
            if (File.Exists(candidate))
                return Detected[name] = candidate;
        }
        return Detected[name] = null;
    }

    internal static async Task<int> DownloadMediaAsync(Uri url, DownloadOptions options,
        Action<string> report, CancellationToken token)
    {
        var start = CreateEngineProcess(options.Engine, options.Folder);
        bool finishSongs = AddDownloadArguments(start, url, options);
        return await RunDownloadAsync(start, options, finishSongs, report, token);
    }

    internal static bool AddDownloadArguments(ProcessStartInfo start, Uri url, DownloadOptions options)
    {
        switch (options.Engine)
        {
            case DownloadEngine.Live:
                throw new ArgumentException("Use the livestream runner for Streamlink jobs.", nameof(options));
            case DownloadEngine.Music:
                AddSpotifyQuery(start, url);
                AddOption(start, "--format", options.Container!);
                if (Executable("ffmpeg") is string ffmpeg)
                    AddOption(start, "--ffmpeg", ffmpeg);
                AddOption(start, "--output", "{artists} - {title}.{output-ext}");
                if (options.AudioQuality is string bitrate)
                    AddOption(start, "--bitrate", bitrate + "k");
                if (options.Provider is string provider)
                    AddOption(start, "--audio", provider);
                if (options.Lyrics)
                {
                    AddOption(start, "--lyrics", "synced");
                    start.ArgumentList.Add("--generate-lrc");
                }
                break;
            case DownloadEngine.Gallery:
                AddOption(start, "--destination", options.Folder);
                start.ArgumentList.Add("--windows-filenames");
                start.ArgumentList.Add("--no-colors");
                start.ArgumentList.Add("--no-input");
                if (options.GalleryRange is string range)
                    AddOption(start, "--range", range);
                if (options.Metadata)
                    start.ArgumentList.Add("--write-metadata");
                break;
            default:
                AddVideoArguments(start, options);
                break;
        }
        bool finishSongs = options.Engine == DownloadEngine.Video && options.Audio && options.Tags is null && IsYouTube(url);
        if (finishSongs)
            AddOption(start, "--print", "after_move:DESKTOP_SONG|%(.{filepath,id,title,track,artist,artists,creator,uploader,album,album_artist,album_artists,track_number,release_year,release_date,genre,genres})j");

        // Everything following the option terminator is interpreted as a URL.
        if (options.Engine != DownloadEngine.Music)
        {
            start.ArgumentList.Add("--");
            start.ArgumentList.Add(options.Tags is not null ? SingleTrackUrl(url).AbsoluteUri : url.AbsoluteUri);
        }
        return finishSongs;
    }

    internal static async Task<int> RunDownloadAsync(ProcessStartInfo start, DownloadOptions options,
        bool finishSongs, Action<string> report, CancellationToken token)
    {
        if (finishSongs)
        {
            return await RunAsync(start, report, token, readOutput: async stream =>
            {
                using var reader = new StreamReader(stream, Encoding.UTF8, true, 4096, leaveOpen: true);
                while (await reader.ReadLineAsync(token) is string line)
                {
                    const string marker = "DESKTOP_SONG|";
                    if (!line.StartsWith(marker, StringComparison.Ordinal))
                    {
                        report(line);
                        continue;
                    }
                    try
                    {
                        await FinishSongAsync(line[marker.Length..], options, report, token);
                    }
                    catch (Exception error) when (error is not OperationCanceledException)
                    {
                        report("Could not finish music tags or filename. Audio kept. " + error.Message);
                    }
                }
            });
        }
        return await RunAsync(start, report, token);
    }

    internal static void AddSpotifyQuery(ProcessStartInfo start, Uri url)
    {
        // Keep both positional arguments together before variadic provider switches.
        start.ArgumentList.Add("download");
        start.ArgumentList.Add(SpotifyQuery(url));
    }

    internal static string SpotifyQuery(Uri uri)
    {
        if (!uri.Host.Equals("open.spotify.com", StringComparison.OrdinalIgnoreCase))
            return uri.AbsoluteUri;
        string[] parts = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length >= 2 && parts[^2] is "track" or "album" or "playlist" or "artist"
            && parts[^1].All(char.IsAsciiLetterOrDigit))
            return $"https://open.spotify.com/{parts[^2]}/{parts[^1]}";
        return uri.AbsoluteUri;
    }

    internal static bool IsYouTube(Uri uri) => uri.Host is "youtube.com" or "youtu.be"
        || uri.Host.EndsWith(".youtube.com", StringComparison.OrdinalIgnoreCase);

    internal static bool IsPlaylist(Uri uri) => PlaylistId(uri) is not null;

    internal static string? PlaylistId(Uri uri) => !IsYouTube(uri) ? null :
        uri.Query.TrimStart('?').Split('&').FirstOrDefault(field => field.StartsWith("list=", StringComparison.Ordinal)
            && field.Length > 5 && (uri.AbsolutePath.TrimEnd('/') == "/playlist"
                || !field.StartsWith("list=RD", StringComparison.Ordinal)))?[5..];

    internal static async Task FinishSongAsync(string json, DownloadOptions options, Action<string> report,
        CancellationToken token)
    {
        using var doc = JsonDocument.Parse(json);
        string file = Path.GetFullPath(doc.RootElement.GetProperty("filepath").GetString()!);
        if (!string.Equals(Path.GetDirectoryName(file), Path.TrimEndingDirectorySeparator(Path.GetFullPath(options.Folder)),
                StringComparison.OrdinalIgnoreCase) || !File.Exists(file)
            || !Path.GetExtension(file).Equals("." + options.Container, StringComparison.OrdinalIgnoreCase))
            return;
        string? id = doc.RootElement.GetProperty("id").GetString();
        var tags = MusicLookup.ReadSource(json);
        if (options.Container == "mp3")
        {
            try
            {
                string? note = await MusicTagWriter.WriteAsync(file, options.Folder, tags, report, token);
                if (note is not null) report(note);
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                report("Kept original audio tags. " + error.Message);
            }
        }
        string renamed = MusicTagWriter.RenameAudio(file, tags with { Artist = "" }, id + options.VariantSuffix);
        report("DESKTOP_FILE|" + JsonSerializer.Serialize(renamed));
    }

    internal static Task<int> RunEngineAsync(DownloadEngine engine, string folder, IEnumerable<string> arguments,
        string? input, Action<string> report, CancellationToken token)
    {
        var start = CreateEngineProcess(engine, folder);
        foreach (string argument in arguments)
            start.ArgumentList.Add(argument);
        return RunAsync(start, report, token, input);
    }

    internal static async Task<MusicTags> ReadMusicSourceAsync(Uri url, CancellationToken token)
    {
        string[] lines = await ReadMusicJsonAsync(SingleTrackUrl(url), search: false, token);
        return MusicLookup.ReadSource(lines[0]);
    }

    internal static async Task<string[]> ReadMusicJsonAsync(Uri url, bool search, CancellationToken token)
    {
        var start = CreateEngineProcess(DownloadEngine.Video, Path.GetTempPath());
        foreach (string arg in new[] { "--ignore-config", "--no-cache-dir", "--skip-download",
            "--playlist-items", search ? "1:8" : "1", "--no-colors", "--encoding", "utf-8", "--dump-json" })
            start.ArgumentList.Add(arg);
        start.ArgumentList.Add(search ? "--flat-playlist" : "--no-playlist");
        if (url.Host == "music.youtube.com" && !search)
            AddOption(start, "--extractor-args", "youtube:player_client=default,web_music");
        if (Executable("deno") is string deno)
            AddOption(start, "--js-runtimes", $"deno:{deno}");
        start.ArgumentList.Add("--");
        start.ArgumentList.Add(url.AbsoluteUri);
        var lines = new List<string>();
        int code = await RunAsync(start, line =>
        {
            if (line.StartsWith('{') && line.Length <= 2_000_000)
                lock (lines)
                {
                    if (lines.Count < 8)
                        lines.Add(line);
                }
        }, token);
        if (code != 0 && lines.Count == 0 || !search && lines.Count == 0)
            throw new IOException("The site did not return track details. Try again or enter them manually.");
        return lines.ToArray();
    }

    internal static Task<int> RunFfmpegAsync(string folder, IEnumerable<string> arguments, Action<string> report,
        CancellationToken token)
    {
        var start = CreateProcess(Executable("ffmpeg") ?? throw new FileNotFoundException(
            "Locate your FFmpeg executable in Tool paths."), folder);
        foreach (string argument in arguments)
            start.ArgumentList.Add(argument);
        return RunAsync(start, report, token);
    }

    internal static string? YouTubeVideoId(Uri url)
    {
        string? id = url.Host.ToLowerInvariant() switch
        {
            "youtu.be" => url.AbsolutePath.Trim('/'),
            "youtube.com" or "www.youtube.com" or "music.youtube.com" or "m.youtube.com" =>
                url.AbsolutePath == "/watch" ? url.Query.TrimStart('?').Split('&')
                    .FirstOrDefault(param => param.StartsWith("v=", StringComparison.Ordinal))?[2..] :
                url.AbsolutePath.StartsWith("/shorts/", StringComparison.Ordinal) ? url.AbsolutePath[8..].Trim('/') : null,
            _ => null
        };
        return IsYouTubeVideoId(id) ? id : null;
    }

    internal static bool IsYouTubeVideoId(string? id) =>
        id is { Length: 11 } && id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    private static Uri SingleTrackUrl(Uri url) => YouTubeVideoId(url) is string id
        ? new Uri($"https://www.youtube.com/watch?v={id}") : url;

    internal static async Task CheckCompanionsAsync(string folder, Action<string> report, CancellationToken token)
    {
        foreach (string name in CompanionNames)
        {
            if (Executable(name) is not string path)
            {
                report($"{name}: not found. Use Tool paths to locate it.");
                continue;
            }
            var start = CreateProcess(path, folder);
            start.ArgumentList.Add(name == "deno" ? "--version" : "-version");
            int firstLine = 0;
            int code = await RunAsync(start, line =>
            {
                if (Interlocked.Exchange(ref firstLine, 1) == 0)
                    report(line);
            }, token);
            if (code != 0)
                report($"{name} exited with code {code}.");
        }
    }

    internal static ProcessStartInfo CreateEngineProcess(DownloadEngine engine, string folder) =>
        CreateProcess(Executable(engine) ?? throw new FileNotFoundException(
            $"Locate {Label(engine)} in Tool paths before running it."), folder);

    private static ProcessStartInfo CreateProcess(string executable, string folder)
    {
        var start = new ProcessStartInfo(executable)
        {
            WorkingDirectory = folder,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        var directories = CompanionNames.Select(Executable).OfType<string>().Select(Path.GetDirectoryName)
            .Where(directory => directory is not null).Distinct(StringComparer.OrdinalIgnoreCase);
        start.Environment["PATH"] = string.Join(Path.PathSeparator, directories.Append(start.Environment["PATH"]));
        start.Environment["PYTHONIOENCODING"] = "UTF-8";
        start.Environment["NO_COLOR"] = "1";
        return start;
    }

    internal static void AddVideoArguments(ProcessStartInfo start, DownloadOptions options)
    {
        string[] arguments =
        [
            "--ignore-config", "--no-cache-dir", "--no-colors", "--encoding", "utf-8",
            "--newline", "--progress", "--no-quiet", "--progress-delta", "0.4",
            "--windows-filenames", "--trim-filenames", "160", "--paths", options.Folder,
            "--output", $"%(title)s [%(id)s{options.VariantSuffix}].%(ext)s",
            "--progress-template", "download:DESKTOP_PROGRESS|%(progress._percent_str)s|%(progress._speed_str)s|%(progress._eta_str)s",
            "--print", "before_dl:DESKTOP_TITLE|%(title)j",
            "--print", "after_move:DESKTOP_FILE|%(filepath)j",
            "--no-simulate", options.Playlist ? "--yes-playlist" : "--no-playlist"
        ];
        foreach (string argument in arguments)
            start.ArgumentList.Add(argument);

        if (options.Clip is { } clip)
        {
            AddOption(start, "--download-sections", $"*{clip.Start}-{clip.End}");
            start.ArgumentList.Add("--force-keyframes-at-cuts");
        }
        else if (options.AriaConnections is 2 or 4 or 8 or 16 && Executable("aria2c") is string aria)
        {
            int connections = options.AriaConnections;
            AddOption(start, "--downloader", "http:" + aria);
            AddOption(start, "--downloader-args", $"aria2c:-x{connections} -s{connections} -j1");
        }

        if (options.Segments is { } segments)
        {
            if (segments.Mode == SegmentMode.Chapters)
            {
                AddOption(start, "--sponsorblock-mark", segments.Codes);
                start.ArgumentList.Add("--embed-chapters");
            }
            else if (segments.Mode == SegmentMode.Remove)
                AddOption(start, "--sponsorblock-remove", segments.Codes);
        }

        if (options.Tags is not null)
        {
            AddOption(start, "--playlist-items", "1");
            AddOption(start, "--print", "video:DESKTOP_ID|%(id)j");
        }

        if (Executable("ffmpeg") is string ffmpeg && Executable("ffprobe") is string ffprobe
            && string.Equals(Path.GetDirectoryName(ffmpeg), Path.GetDirectoryName(ffprobe), StringComparison.OrdinalIgnoreCase))
            AddOption(start, "--ffmpeg-location", Path.GetDirectoryName(ffmpeg)!);
        if (Executable("deno") is string deno)
            AddOption(start, "--js-runtimes", $"deno:{deno}");

        if (options.Audio)
        {
            start.ArgumentList.Add("--extract-audio");
            AddOption(start, "--audio-format", options.Container!);
            AddOption(start, "--audio-quality", options.AudioQuality is string bitrate ? bitrate + "K" : "0");
        }
        else
        {
            string height = options.Height is string maxHeight ? $"[height<={maxHeight}]" : "";
            if (options.Container == "webm")
                AddOption(start, "--format", $"bv[ext=webm]{height}+ba[ext=webm]/b[ext=webm]{height}");
            else if (height.Length > 0)
                AddOption(start, "--format", $"bv{height}+ba/b{height}");
            if (options.Container is string container)
            {
                AddOption(start, "--merge-output-format", container);
                AddOption(start, "--remux-video", container);
                if (container == "mp4")
                    AddOption(start, "--format-sort", "vcodec:h264,acodec:aac");
            }
        }
        if (options.Playlist && options.PlaylistItems is { Length: > 0 } items)
            AddOption(start, "--playlist-items", items);
        if (options.Captions)
        {
            start.ArgumentList.Add("--write-subs");
            start.ArgumentList.Add("--write-auto-subs");
            AddOption(start, "--sub-langs", options.Languages);
            AddOption(start, "--convert-subs", "srt");
        }
        if (options.Thumbnail)
            start.ArgumentList.Add("--write-thumbnail");
        if (options.Cover || options.Container == "mp3")
            start.ArgumentList.Add("--embed-thumbnail");
        if (options.Metadata || options.Container == "mp3")
            start.ArgumentList.Add("--embed-metadata");
    }

    internal static async Task<int> RunAsync(ProcessStartInfo start, Action<string> report, CancellationToken token,
        string? input = null, Func<Stream, Task>? readOutput = null)
    {
        using var process = new Process { StartInfo = start };
        process.OutputDataReceived += (_, entry) => { if (entry.Data is string line) report(line); };
        process.ErrorDataReceived += (_, entry) => { if (entry.Data is string line) report(line); };
        token.ThrowIfCancellationRequested();
        process.Start();
        if (readOutput is null)
            process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        void Stop()
        {
            try { process.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) { }
            catch (System.ComponentModel.Win32Exception exception) { report(exception.Message); }
        }
        using var stop = token.Register(Stop);
        try
        {
            if (!string.IsNullOrEmpty(input))
                await process.StandardInput.WriteLineAsync(input.AsMemory(), token);
            await process.StandardInput.FlushAsync(token);
        }
        catch (IOException) { }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        finally
        {
            try { process.StandardInput.Close(); }
            catch (IOException) { }
        }
        try
        {
            if (readOutput is not null)
                await readOutput(process.StandardOutput.BaseStream);
        }
        catch
        {
            Stop();
            await process.WaitForExitAsync();
            throw;
        }
        await process.WaitForExitAsync();
        token.ThrowIfCancellationRequested();
        return process.ExitCode;
    }

    private static void AddOption(ProcessStartInfo start, string option, string value)
    {
        start.ArgumentList.Add(option);
        start.ArgumentList.Add(value);
    }
}
