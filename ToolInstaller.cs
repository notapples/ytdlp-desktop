using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;

namespace YtDlpDesktop;

internal static class ToolInstaller
{
    internal sealed record Package(string Label, string Repository, string Asset, params string[] Names);

    internal static readonly Package[] Packages =
    [
        new("yt-dlp", "yt-dlp/yt-dlp", "yt-dlp.exe", "yt-dlp"),
        new("FFmpeg + FFprobe", "GyanD/codexffmpeg", "ffmpeg-{tag}-essentials_build.zip", "ffmpeg", "ffprobe"),
        new("Deno", "denoland/deno", "deno-x86_64-pc-windows-msvc.zip", "deno")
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

        string folder = Directory.CreateDirectory(Tools.InstallDirectory).FullName;
        string stage = Directory.CreateDirectory(Path.Combine(folder, ".setup-" + Guid.NewGuid().ToString("N"))).FullName;
        try
        {
            string download = Path.Combine(stage, "package");
            using var response = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, token);
            response.EnsureSuccessStatusCode();
            await using (var input = await response.Content.ReadAsStreamAsync(token))
            await using (var output = File.Create(download))
                await AppUpdate.CopyBoundedAsync(input, output, size, token);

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
                    var entry = archive.Entries.SingleOrDefault(item => item.Name == exe);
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
