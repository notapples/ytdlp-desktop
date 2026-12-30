using System.Diagnostics;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;

namespace YtDlpDesktop;

internal sealed record AppRelease(Version Version, Uri Download, string Digest, long Size, AppRelease? Delta = null);

internal static partial class AppUpdate
{
    private const string Repository = "notapples/ytdlp-desktop";
    private const string Package = "YtDlpDesktop-win-x64.zip";
    private const string Executable = "YtDlpDesktop.exe";
    private const string StagePrefix = ".yt-dlp-desktop-update-";
    private const long MaxArchive = 128 * 1024 * 1024;
    private const long MaxExecutable = 256 * 1024 * 1024;
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(25), MaxResponseContentBufferSize = 2 * 1024 * 1024 };

    static AppUpdate() => Http.DefaultRequestHeaders.UserAgent.ParseAdd("YtDlpDesktop/" + Current.ToString(3));

    internal static Version Current { get; } = typeof(AppUpdate).Assembly.GetName().Version ?? new Version(0, 0, 0, 0);

    internal static async Task<AppRelease?> CheckAsync(CancellationToken token)
    {
        using var response = await Http.GetAsync($"https://api.github.com/repos/{Repository}/releases/latest", token);
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(token);
        using var data = await JsonDocument.ParseAsync(stream, cancellationToken: token);
        return ParseRelease(data.RootElement, Current);
    }

    internal static AppRelease? ParseRelease(JsonElement release, Version current)
    {
        if (!release.TryGetProperty("tag_name", out var number) || number.GetString() is not string tag
            || !tag.StartsWith('v') || !Version.TryParse(tag[1..], out Version? parsed) || parsed.Build < 0
            || tag != "v" + parsed.ToString(3))
            throw new IOException("GitHub returned an unrecognized release version.");
        var version = new Version(parsed.Major, parsed.Minor, parsed.Build, 0);
        if (version <= current || IsTrue(release, "draft") || IsTrue(release, "prerelease"))
            return null;

        if (!release.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array)
            throw new IOException("Missing Windows release assets.");
        var full = FindAsset(Package) ?? throw new IOException("The latest release does not have a verifiable Windows ZIP.");
        var patch = FindAsset($"YtDlpDesktop-from-v{current.ToString(3)}.delta");
        return patch != null && patch.Size < full.Size ? full with { Delta = patch } : full;

        AppRelease? FindAsset(string filename)
        {
            var expected = new Uri($"https://github.com/{Repository}/releases/download/{tag}/{filename}");
            foreach (var asset in assets.EnumerateArray())
            {
                if (!asset.TryGetProperty("name", out var name) || name.GetString() != filename)
                    continue;
                if (asset.TryGetProperty("browser_download_url", out var url) && url.GetString() == expected.AbsoluteUri
                    && asset.TryGetProperty("digest", out var sha) && sha.GetString() is string digest
                    && digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)
                    && digest.Length == 71 && digest[7..].All(Uri.IsHexDigit)
                    && asset.TryGetProperty("size", out var size) && size.TryGetInt64(out long length)
                    && length is > 0 and <= MaxArchive)
                    return new AppRelease(version, expected, digest[7..], length);
            }
            return null;
        }
    }

    private static bool IsTrue(JsonElement element, string name) =>
        element.TryGetProperty(name, out var item) && item.ValueKind == JsonValueKind.True;

    internal static async Task PrepareAndLaunchAsync(AppRelease release, IProgress<UpdateProgress> progress, CancellationToken token)
    {
        string target = Application.ExecutablePath;
        string id = Guid.NewGuid().ToString("N");
        string folder = StageFolder(target, id);
        Directory.CreateDirectory(folder);
        bool launched = false;
        try
        {
            string zip = Path.Combine(folder, "download.zip");
            string staged = Path.Combine(folder, Executable);
            if (release.Delta is not AppRelease delta || !await TryDeltaAsync(delta, target, zip, staged, progress, token))
            {
                await DownloadAsync(release, zip, "Full update", progress, token);
                progress.Report(new("Verifying and extracting the update…", 100));
                await VerifyAndExtractAsync(zip, staged, release, token);
            }
            File.Delete(zip);
            token.ThrowIfCancellationRequested();
            using var current = Process.GetCurrentProcess();
            Launch(staged, "--apply-update", target, id, Identity(current.Id), Identity(current.StartTime.ToUniversalTime().Ticks));
            launched = true;
        }
        finally
        {
            if (!launched)
                CleanStage(folder);
        }
    }

    internal static async Task VerifyAndExtractAsync(string zip, string destination, AppRelease release, CancellationToken token)
    {
        await using var stream = File.OpenRead(zip);
        if (stream.Length != release.Size || stream.Length > MaxArchive)
            throw new IOException("The update download is incomplete or has an unexpected size.");
        string hash = Convert.ToHexString(await SHA256.HashDataAsync(stream, token));
        if (!string.Equals(hash, release.Digest, StringComparison.OrdinalIgnoreCase))
            throw new IOException("The downloaded update failed its SHA-256 check.");
        stream.Position = 0;
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true))
        {
            if (archive.Entries.Count != 1 || archive.GetEntry(Executable) is not ZipArchiveEntry entry
                || entry.Length is <= 0 or > MaxExecutable)
                throw new IOException("The update ZIP does not contain the expected Windows executable.");
            await using var source = entry.Open();
            await using var target = File.Create(destination);
            await CopyBoundedAsync(source, target, entry.Length, token);
        }
        CheckVersion(destination, release);
    }

    private static void CheckVersion(string destination, AppRelease release)
    {
        var info = FileVersionInfo.GetVersionInfo(destination);
        var found = new Version(info.FileMajorPart, info.FileMinorPart, info.FileBuildPart, info.FilePrivatePart);
        if (found != release.Version)
            throw new IOException("The version inside the update ZIP does not match the GitHub release.");
    }

    internal static async Task CopyBoundedAsync(Stream source, Stream output, long length, CancellationToken token)
    {
        var buffer = new byte[64 * 1024];
        long copied = 0;
        int count;
        while ((count = await source.ReadAsync(buffer.AsMemory(), token)) != 0)
        {
            copied += count;
            if (copied > length)
                throw new IOException("The download contains more data than expected.");
            await output.WriteAsync(buffer.AsMemory(0, count), token);
        }
        if (copied != length)
            throw new IOException("The download ended early.");
    }

    internal static void Apply(string[] args)
    {
        if (args.Length != 5 || !Path.IsPathFullyQualified(args[1])
            || !Guid.TryParseExact(args[2], "N", out _) || !int.TryParse(args[3], out int parentId) || parentId < 1
            || !long.TryParse(args[4], out long parentStarted))
            return;

        string target = Path.GetFullPath(args[1]);
        string folder = StageFolder(target, args[2]);
        string self = Path.Combine(folder, Executable);
        if (!string.Equals(Application.ExecutablePath, self, StringComparison.OrdinalIgnoreCase) || !File.Exists(target))
            return;

        string replacement = Path.Combine(folder, "next.exe");
        string backup = Path.Combine(folder, "previous.exe");
        bool replaced = false;
        bool originalClosed = false;
        try
        {
            using var original = FindProcess(parentId);
            if (original is not null && !original.HasExited && original.StartTime.ToUniversalTime().Ticks == parentStarted
                && !original.WaitForExit(40_000))
                throw new IOException("The original app did not close in time.");
            originalClosed = true;
            File.Copy(self, replacement);
            File.Replace(replacement, target, backup);
            replaced = true;
            using var current = Process.GetCurrentProcess();
            Launch(target, "--finish-update", args[2], Identity(current.Id));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception
            or InvalidOperationException or PlatformNotSupportedException)
        {
            string detail = error.Message;
            bool recoveryRequired = false;
            if (replaced)
            {
                try { File.Replace(backup, target, null); }
                catch (Exception restore) when (restore is IOException or UnauthorizedAccessException)
                {
                    recoveryRequired = true;
                    detail += $" The previous executable is at {backup}.";
                }
            }
            MessageBox.Show(detail, "yt-dlp Desktop update failed", MessageBoxButtons.OK, MessageBoxIcon.Error);
            if (originalClosed && !recoveryRequired)
            {
                try { Launch(target, "--finish-update", args[2], Identity(Environment.ProcessId)); }
                catch (Exception restart) when (restart is IOException or System.ComponentModel.Win32Exception or InvalidOperationException) { }
            }
        }
    }

    internal static async Task FinishAsync(string[] args)
    {
        if (args.Length != 3 || !Guid.TryParseExact(args[1], "N", out _) || !int.TryParse(args[2], out int helperId) || helperId < 1)
            return;
        try
        {
            using var helper = FindProcess(helperId);
            if (helper is not null)
                await helper.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(15));
            CleanStage(StageFolder(Application.ExecutablePath, args[1]));
        }
        catch (Exception error) when (error is TimeoutException or InvalidOperationException or System.ComponentModel.Win32Exception) { }
    }

    private static Process? FindProcess(int id)
    {
        try { return Process.GetProcessById(id); }
        catch (ArgumentException) { return null; }
    }

    private static void Launch(string file, params string[] arguments)
    {
        var start = new ProcessStartInfo(file) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(file)! };
        foreach (string argument in arguments)
            start.ArgumentList.Add(argument);
        using var process = Process.Start(start) ?? throw new IOException("The app could not restart.");
    }

    private static string StageFolder(string executable, string id) =>
        Path.Combine(Path.GetDirectoryName(executable)!, StagePrefix + id);

    private static string Identity(long value) => value.ToString(System.Globalization.CultureInfo.InvariantCulture);

    private static void CleanStage(string folder)
    {
        foreach (string filename in new[] { "download.zip", Executable, "next.exe", "previous.exe" })
        {
            try { File.Delete(Path.Combine(folder, filename)); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
        try { Directory.Delete(folder); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }
}
