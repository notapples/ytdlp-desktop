using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;

namespace YtDlpDesktop;

internal static class ToolInstaller
{
    internal sealed record Package(string Label, string Repository, string Asset, params string[] Names)
    {
        internal string? Url { get; init; }
        internal string? Sha256 { get; init; }
        internal bool Optional => Url is not null;
    }

    // Windows x64 archive digests from ScoopInstaller/Main (aria2 and mediainfo).
    internal static readonly Package Aria = new("aria2", "aria2/aria2", "aria2.zip", "aria2c")
    {
        Url = "https://github.com/aria2/aria2/releases/download/release-1.37.0/aria2-1.37.0-win-64bit-build1.zip",
        Sha256 = "67d015301eef0b612191212d564c5bb0a14b5b9c4796b76454276a4d28d9b288"
    };
    internal static readonly Package Media = new("MediaInfo CLI", "MediaArea", "mediainfo.zip", "mediainfo")
    {
        Url = "https://mediaarea.net/download/binary/mediainfo/26.12/MediaInfo_CLI_26.12_Windows_x64.zip",
        Sha256 = "a293fb47f22d1bdb9226ac13217f7862358951fed6da088ce68898e864270f17"
    };

    // Pinned Windows packages from ScoopInstaller/Main (spotdl) and Extras (streamlink).
    internal static readonly Package Spot = new("spotDL", "spotDL/spotify-downloader", "spotdl.exe", "spotdl")
    {
        Url = "https://github.com/spotDL/spotify-downloader/releases/download/v4.6.0/spotdl-4.6.0-win32.exe",
        Sha256 = "e674030c3337cd74120a3a086887ce1a5195765cfc17e1971a2807e0a398b505"
    };
    internal const string StreamRoot = "streamlink-8.6.3-1-py315-x86_64";
    internal static readonly Package Stream = new("Streamlink", "streamlink/windows-builds", StreamRoot + ".zip", "streamlink")
    {
        Url = "https://github.com/streamlink/windows-builds/releases/download/8.6.3-1/streamlink-8.6.3-1-py315-x86_64.zip",
        Sha256 = "3b1f1470d4b135080a8107ca2917379ca3ff5acadbcdc215568b79eea1450497"
    };

    internal static readonly Package[] Packages =
    [
        new("yt-dlp", "yt-dlp/yt-dlp", "yt-dlp.exe", "yt-dlp"),
        new("FFmpeg + FFprobe", "GyanD/codexffmpeg", "ffmpeg-{tag}-essentials_build.zip", "ffmpeg", "ffprobe"),
        new("Deno", "denoland/deno", "deno-x86_64-pc-windows-msvc.zip", "deno"),
        Aria, Media, Spot, Stream
    ];

    private static readonly HttpClient Http = new() { MaxResponseContentBufferSize = 8 * 1024 * 1024 };

    static ToolInstaller() => Http.DefaultRequestHeaders.UserAgent.ParseAdd("YtDlpDesktop/" + AppUpdate.Current);

    // Resolve from the installer manifest only, never from PATH or a custom link.
    internal static string? ManagedFile(string name)
    {
        string? entry = Packages.Where(p => p != Stream).SelectMany(p => p.Names)
            .FirstOrDefault(n => n.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (entry is null) return null;
        var file = new FileInfo(Path.Combine(Tools.InstallDirectory, entry + ".exe"));
        if (!file.Exists || file.Attributes.HasFlag(FileAttributes.ReparsePoint)) return null;
        for (var dir = file.Directory; dir != null; dir = dir.Parent)
            if (dir.Attributes.HasFlag(FileAttributes.ReparsePoint)) return null;
        return file.FullName;
    }

    internal static void DeleteManaged(string name, string confirmedPath)
    {
        if (ManagedFile(name) is not string file || file != confirmedPath)
            throw new IOException("The installed file changed. Reopen Tool paths and try again.");
        File.Delete(file);
        if (Tools.LinkedPaths().TryGetValue(name, out var link) &&
            file.Equals(link, StringComparison.OrdinalIgnoreCase)) Tools.Unlink(name);
        Tools.RefreshDiscovery();
    }

    internal static async Task InstallAsync(Package package, CancellationToken cancellation)
    {
        string[] missing = package.Names.Where(name => Tools.FindInstalled(name) is null).ToArray();
        if (missing.Length == 0)
            return;

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(TimeSpan.FromMinutes(10));
        var token = timeout.Token;
        var (url, filename, digest, size) = await ResolveAsync(package, token);
        await InstallFilesAsync(missing, url, filename, digest, size, token);
        foreach (string name in missing) Tools.Enable(name);
    }

    internal static Package? PackageFor(string name) =>
        Packages.SingleOrDefault(p => p.Names.Contains(name, StringComparer.OrdinalIgnoreCase));

    internal static string ManagedPath(string name) =>
        name.Equals("Streamlink", StringComparison.OrdinalIgnoreCase)
            ? Path.Combine(Tools.InstallDirectory, "streamlink", "bin", "streamlink.exe")
            : Path.Combine(Tools.InstallDirectory, name.ToLowerInvariant() + ".exe");

    // A row action only replaces the selected tool, even for the shared FFmpeg archive.
    internal static async Task<bool> InstallOrUpdateAsync(string name, CancellationToken cancellation)
    {
        var package = PackageFor(name) ?? throw new ArgumentException("Unknown tool.", nameof(name));
        string target = ManagedPath(name);
        bool disabled = Tools.IsDisabled(name);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(TimeSpan.FromMinutes(10));
        var token = timeout.Token;
        var (url, filename, digest, size) = await ResolveAsync(package, token);
        bool current = false;
        if (File.Exists(target))
        {
            if (package == Stream)
            {
                string marker = Path.Combine(Tools.InstallDirectory, "streamlink", ".package-sha256");
                current = File.Exists(marker) && await File.ReadAllTextAsync(marker, token) == digest;
            }
            else
            {
                if (ManagedFile(name) is null)
                    throw new IOException("Cannot update a redirected tool path.");
                if (filename.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                {
                    await using var file = File.OpenRead(target);
                    current = Convert.ToHexString(await SHA256.HashDataAsync(file, token))
                        .Equals(digest[7..], StringComparison.OrdinalIgnoreCase);
                }
            }
        }
        if (!current)
            current = !await InstallFilesAsync([name.ToLowerInvariant()], url, filename, digest, size, token, replace: true);
        Tools.Link(name, target);
        if (disabled) Tools.Disable(name);
        return !current;
    }

    private static async Task<(string, string, string, long)> ResolveAsync(Package package, CancellationToken token)
    {
        if (package.Url is string pinned && package.Sha256 is string sha)
            return (pinned, package.Asset, "sha256:" + sha, 0);
        string api = $"https://api.github.com/repos/{package.Repository}/releases/latest";
        using var release = JsonDocument.Parse(await Http.GetByteArrayAsync(api, token));
        string tag = release.RootElement.GetProperty("tag_name").GetString()!;
        string filename = package.Asset.Replace("{tag}", tag);
        var asset = release.RootElement.GetProperty("assets").EnumerateArray()
            .FirstOrDefault(item => item.GetProperty("name").GetString() == filename);
        string url = $"https://github.com/{package.Repository}/releases/download/{tag}/{filename}";
        if (asset.ValueKind != JsonValueKind.Object || asset.GetProperty("browser_download_url").GetString() != url
            || !asset.TryGetProperty("digest", out var hash) || hash.GetString() is not string digest
            || !digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)
            || !asset.GetProperty("size").TryGetInt64(out long size) || size is <= 0 or > 300_000_000)
            throw new IOException("No verifiable Windows x64 download was found.");

        return (url, filename, digest, size);
    }

    private static async Task<bool> InstallFilesAsync(string[] missing, string url, string filename,
        string digest, long size, CancellationToken token, bool replace = false)
    {
        string folder = Directory.CreateDirectory(Tools.InstallDirectory).FullName;
        string stage = Directory.CreateDirectory(Path.Combine(folder, ".setup-" + Guid.NewGuid().ToString("N"))).FullName;
        try
        {
            string download = Path.Combine(stage, "package");
            using var response = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, token);
            response.EnsureSuccessStatusCode();
            await using (var input = await response.Content.ReadAsStreamAsync(token))
            await using (var output = File.Create(download))
            {
                if (size > 0)
                    await AppUpdate.CopyBoundedAsync(input, output, size, token);
                else
                {
                    int limit = filename == Stream.Asset || filename == Spot.Asset ? 192 : 64;
                    byte[] buffer = new byte[81920];
                    int count;
                    while ((count = await input.ReadAsync(buffer, token)) > 0)
                    {
                        if (output.Position + count > limit * 1024 * 1024)
                            throw new IOException($"Optional download exceeds {limit} MB.");
                        await output.WriteAsync(buffer.AsMemory(0, count), token);
                    }
                }
            }

            await using (var file = File.OpenRead(download))
            {
                string actual = Convert.ToHexString(await SHA256.HashDataAsync(file, token));
                if (!actual.Equals(digest[7..], StringComparison.OrdinalIgnoreCase))
                    throw new IOException("SHA-256 verification failed.");
            }

            if (filename == Stream.Asset)
            {
                await Task.Run(() => InstallPortable(download, stage, folder, token, replace), token);
                return true;
            }

            if (filename.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            {
                using var archive = ZipFile.OpenRead(download);
                foreach (string name in missing)
                {
                    string exe = name + ".exe";
                    var entry = archive.Entries.SingleOrDefault(item => item.Name.Equals(exe, StringComparison.OrdinalIgnoreCase));
                    if (entry is null || entry.Length is <= 0 or > 512_000_000)
                        throw new IOException($"Invalid or missing {exe} in download.");
                    await using var source = entry.Open();
                    await using var target = File.Create(Path.Combine(stage, exe));
                    await AppUpdate.CopyBoundedAsync(source, target, entry.Length, token);
                }
            }
            else
                File.Move(download, Path.Combine(stage, filename));

            if (replace && missing.Length == 1 && ManagedFile(missing[0]) is string installed
                && filename.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            {
                await using var oldFile = File.OpenRead(installed);
                await using var newFile = File.OpenRead(Path.Combine(stage, missing[0] + ".exe"));
                if (oldFile.Length == newFile.Length)
                {
                    byte[] oldHash = await SHA256.HashDataAsync(oldFile, token);
                    byte[] newHash = await SHA256.HashDataAsync(newFile, token);
                    if (oldHash.SequenceEqual(newHash)) return false;
                }
            }

            token.ThrowIfCancellationRequested();
            foreach (string name in missing)
                File.Move(Path.Combine(stage, name + ".exe"), Path.Combine(folder, name + ".exe"), overwrite: replace);
            return true;
        }
        finally
        {
            Tools.RefreshDiscovery();
            try { Directory.Delete(stage, recursive: true); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
    }

    // Keep embedded Python and libraries together. Publish only the complete verified tree.
    internal static void InstallPortable(string download, string stage, string folder, CancellationToken token, bool replace = false)
    {
        using var archive = ZipFile.OpenRead(download);
        long remaining = 768L * 1024 * 1024;
        foreach (var entry in archive.Entries)
        {
            token.ThrowIfCancellationRequested();
            if (!entry.FullName.StartsWith(StreamRoot + "/", StringComparison.Ordinal)
                || (remaining -= entry.Length) < 0)
                throw new IOException("Unexpected Streamlink archive layout or size.");
        }
        string unpack = Path.Combine(stage, "unpack");
        archive.ExtractToDirectory(unpack);
        string root = Path.Combine(unpack, StreamRoot);
        var exe = new FileInfo(Path.Combine(root, "bin", "streamlink.exe"));
        if (!exe.Exists || exe.Length == 0)
            throw new IOException("Missing portable Streamlink executable.");
        token.ThrowIfCancellationRequested();
        File.WriteAllText(Path.Combine(root, ".package-sha256"), "sha256:" + Stream.Sha256);
        string destination = Path.Combine(folder, "streamlink");
        if (!replace || !Directory.Exists(destination))
        {
            Directory.Move(root, destination);
            return;
        }

        if (File.GetAttributes(destination).HasFlag(FileAttributes.ReparsePoint)
            || !File.Exists(Path.Combine(destination, "bin", "streamlink.exe")))
            throw new IOException("Unexpected Streamlink folder. Check the tool path and try again.");
        // Keep the backup outside stage so a failed rollback never deletes it.
        string backup = destination + ".old-" + Guid.NewGuid().ToString("N");
        Directory.Move(destination, backup);
        try { Directory.Move(root, destination); }
        catch
        {
            Directory.Move(backup, destination);
            throw;
        }
        try { Directory.Delete(backup, recursive: true); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }
}
