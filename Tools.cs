using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace YtDlpDesktop;

internal static class Tools
{
    private const string YtDlpRelease = "https://github.com/yt-dlp/yt-dlp/releases/latest/download/";
    private const string DenoRelease = "https://github.com/denoland/deno/releases/latest/download/";
    private const string FfmpegRelease = "https://www.gyan.dev/ffmpeg/builds/ffmpeg-release-essentials.zip";
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(10) };
    private static readonly string DirectoryPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "YtDlpDesktop", "tools");

    internal static string YtDlp => Path.Combine(DirectoryPath, "yt-dlp.exe");
    private static string Deno => Path.Combine(DirectoryPath, "deno.exe");
    private static string Ffmpeg => Path.Combine(DirectoryPath, "ffmpeg.exe");
    private static string Ffprobe => Path.Combine(DirectoryPath, "ffprobe.exe");
    internal static bool Ready => File.Exists(YtDlp) && File.Exists(Deno)
        && File.Exists(Ffmpeg) && File.Exists(Ffprobe);

    internal static async Task SetUpAsync(Action<string> report, CancellationToken token)
    {
        Directory.CreateDirectory(DirectoryPath);
        string staging = Directory.CreateTempSubdirectory("ytdlp-desktop-").FullName;
        try
        {
            if (!File.Exists(Deno))
            {
                const string archive = "deno-x86_64-pc-windows-msvc.zip";
                report("Downloading Deno.");
                string zip = await DownloadAsync(DenoRelease + archive, DenoRelease + archive + ".sha256sum",
                    staging, token);
                await ExtractAsync(zip, staging, ["deno.exe"], token);
                File.Move(Path.Combine(staging, "deno.exe"), Deno, overwrite: true);
            }

            if (!File.Exists(Ffmpeg) || !File.Exists(Ffprobe))
            {
                report("Downloading FFmpeg.");
                string zip = await DownloadAsync(FfmpegRelease, FfmpegRelease + ".sha256", staging, token);
                await ExtractAsync(zip, staging, ["ffmpeg.exe", "ffprobe.exe"], token);
                File.Move(Path.Combine(staging, "ffmpeg.exe"), Ffmpeg, overwrite: true);
                File.Move(Path.Combine(staging, "ffprobe.exe"), Ffprobe, overwrite: true);
            }

            report("Downloading yt-dlp.");
            string downloader = await DownloadAsync(YtDlpRelease + "yt-dlp.exe", YtDlpRelease + "SHA2-256SUMS",
                staging, token);
            File.Move(downloader, YtDlp, overwrite: true);
        }
        finally
        {
            try { Directory.Delete(staging, recursive: true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    internal static async Task<int> DownloadMediaAsync(Uri url, string folder, int? height,
        bool audio, bool playlist, Action<string> report, CancellationToken token)
    {
        var start = new ProcessStartInfo(YtDlp)
        {
            WorkingDirectory = folder,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        string[] arguments =
        [
            "--ignore-config", "--no-cache-dir", "--no-colors", "--encoding", "utf-8",
            "--newline", "--progress-delta", "0.4", "--windows-filenames", "--trim-filenames", "160",
            "--ffmpeg-location", DirectoryPath, "--js-runtimes", $"deno:{Deno}",
            "--output", "%(title)s [%(id)s].%(ext)s",
            "--progress-template", "download:DESKTOP_PROGRESS|%(progress._percent_str)s|%(progress._speed_str)s|%(progress._eta_str)s",
            playlist ? "--yes-playlist" : "--no-playlist"
        ];
        foreach (string argument in arguments)
            start.ArgumentList.Add(argument);

        if (audio)
        {
            start.ArgumentList.Add("--extract-audio");
            start.ArgumentList.Add("--audio-format");
            start.ArgumentList.Add("mp3");
            start.ArgumentList.Add("--audio-quality");
            start.ArgumentList.Add("0");
        }
        else if (height is int maxHeight)
        {
            start.ArgumentList.Add("--format");
            start.ArgumentList.Add($"bv[height<={maxHeight}]+ba/b[height<={maxHeight}]");
        }

        start.ArgumentList.Add("--");
        start.ArgumentList.Add(url.AbsoluteUri);

        using var process = new Process { StartInfo = start };
        process.OutputDataReceived += (_, entry) => { if (entry.Data is string line) report(line); };
        process.ErrorDataReceived += (_, entry) => { if (entry.Data is string line) report(line); };
        token.ThrowIfCancellationRequested();
        process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        using var stop = token.Register(() =>
        {
            try { process.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) { }
            catch (System.ComponentModel.Win32Exception exception) { report(exception.Message); }
        });
        await process.WaitForExitAsync();
        token.ThrowIfCancellationRequested();
        return process.ExitCode;
    }

    private static async Task<string> DownloadAsync(string url, string checksumsUrl, string staging,
        CancellationToken token)
    {
        string name = Path.GetFileName(new Uri(url).AbsolutePath);
        string path = Path.Combine(staging, name);
        string checksums = await Http.GetStringAsync(checksumsUrl, token);
        string? expected = null;
        foreach (string line in checksums.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            string[] fields = line.Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (fields.Length == 1 || (fields.Length > 1 && fields[1].TrimStart('*') == name))
            {
                expected = fields[0];
                break;
            }
        }
        if (expected?.Length != 64 || !expected.All(Uri.IsHexDigit))
            throw new IOException($"No SHA-256 checksum was found for {name}.");

        using var response = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, token);
        response.EnsureSuccessStatusCode();
        await using (var output = File.Create(path))
            await response.Content.CopyToAsync(output, token);
        await using var file = File.OpenRead(path);
        string actual = Convert.ToHexString(await SHA256.HashDataAsync(file, token));
        if (!actual.Equals(expected, StringComparison.OrdinalIgnoreCase))
            throw new IOException($"The checksum for {name} did not match. Try setup again.");
        return path;
    }

    private static async Task ExtractAsync(string archive, string staging, string[] names,
        CancellationToken token)
    {
        using var zip = ZipFile.OpenRead(archive);
        foreach (string name in names)
        {
            var entry = zip.Entries.SingleOrDefault(item => item.Name == name)
                ?? throw new IOException($"The archive is missing {name}.");
            await using var source = entry.Open();
            await using var target = File.Create(Path.Combine(staging, name));
            await source.CopyToAsync(target, token);
        }
    }
}
