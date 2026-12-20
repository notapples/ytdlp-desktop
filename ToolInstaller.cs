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

    internal static readonly Package[] Packages =
    [
        new("yt-dlp", "yt-dlp/yt-dlp", "yt-dlp.exe", "yt-dlp"),
        new("FFmpeg + FFprobe", "GyanD/codexffmpeg", "ffmpeg-{tag}-essentials_build.zip", "ffmpeg", "ffprobe"),
        new("Deno", "denoland/deno", "deno-x86_64-pc-windows-msvc.zip", "deno"),
        Aria, Media
    ];

    private static readonly HttpClient Http = new() { MaxResponseContentBufferSize = 8 * 1024 * 1024 };

    static ToolInstaller() => Http.DefaultRequestHeaders.UserAgent.ParseAdd("YtDlpDesktop/" + AppUpdate.Current);

    internal static async Task InstallAsync(Package package, CancellationToken cancellation)
    {
        string[] missing = package.Names.Where(name => Tools.Executable(name) is null).ToArray();
        if (missing.Length == 0)
            return;

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(TimeSpan.FromMinutes(10));
        var token = timeout.Token;
        var (url, filename, digest, size) = await ResolveAsync(package, token);
        await InstallFilesAsync(missing, url, filename, digest, size, token);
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

    private static async Task InstallFilesAsync(string[] missing, string url, string filename,
        string digest, long size, CancellationToken token)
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
                    byte[] buffer = new byte[81920];
                    int count;
                    while ((count = await input.ReadAsync(buffer, token)) > 0)
                    {
                        if (output.Position + count > 64 * 1024 * 1024)
                            throw new IOException("Optional download exceeds 64 MB.");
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

            token.ThrowIfCancellationRequested();
            foreach (string name in missing)
                File.Move(Path.Combine(stage, name + ".exe"), Path.Combine(folder, name + ".exe"));
        }
        finally
        {
            Tools.RefreshDiscovery();
            try { Directory.Delete(stage, recursive: true); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
    }
}
