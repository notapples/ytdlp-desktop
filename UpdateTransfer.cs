using System.Diagnostics;
using System.Net.Http;
using System.Security.Cryptography;

namespace YtDlpDesktop;

internal sealed record UpdateProgress(string Message, int Percent = 0);

internal static partial class AppUpdate
{
    private static async Task DownloadAsync(AppRelease asset, string path, string label,
        IProgress<UpdateProgress> progress, CancellationToken token)
    {
        for (int attempt = 1; ; attempt++)
        {
            token.ThrowIfCancellationRequested();
            progress.Report(new($"Starting {label} (attempt {attempt}/3)…"));
            try
            {
                using var response = await Http.GetAsync(asset.Download, HttpCompletionOption.ResponseHeadersRead, token);
                response.EnsureSuccessStatusCode();
                await using var source = await response.Content.ReadAsStreamAsync(token);
                await using var output = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 65536, true);
                using var stall = CancellationTokenSource.CreateLinkedTokenSource(token);
                var clock = Stopwatch.StartNew();
                byte[] buffer = new byte[65536];
                long total = 0, last = -250;
                while (true)
                {
                    stall.CancelAfter(TimeSpan.FromSeconds(20));
                    int count = await source.ReadAsync(buffer.AsMemory(), stall.Token);
                    stall.CancelAfter(Timeout.Infinite);
                    if (count == 0) break;
                    total += count;
                    if (total > asset.Size) throw new InvalidDataException("Update exceeded expected size.");
                    await output.WriteAsync(buffer.AsMemory(0, count), token);
                    if (clock.ElapsedMilliseconds - last < 250 && total < asset.Size) continue;
                    last = clock.ElapsedMilliseconds;
                    int percent = (int)(total * 100 / asset.Size);
                    double speed = total / Math.Max(0.001, clock.Elapsed.TotalSeconds);
                    string rate = speed >= 1048576 ? $"{speed / 1048576:F1} MB/s" : $"{speed / 1024:F1} KB/s";
                    double seconds = Math.Ceiling((asset.Size - total) / speed);
                    progress.Report(new($"{label} · {percent}% · {rate} · about {seconds:0}s left", percent));
                }
                if (total != asset.Size) throw new EndOfStreamException("Incomplete update.");
                return;
            }
            catch (Exception e) when (!token.IsCancellationRequested &&
                (e is OperationCanceledException or IOException ||
                 e is HttpRequestException h && (h.StatusCode is null || (int)h.StatusCode >= 500 || (int)h.StatusCode is 408 or 429)))
            {
                if (attempt == 3) throw new IOException("Update interrupted after three attempts. Try again later.", e);
                progress.Report(new("Download interrupted or stalled. Retrying…"));
                await Task.Delay(TimeSpan.FromSeconds(attempt * 2), token);
            }
        }
    }

    internal static void ApplyDelta(Stream basis, Stream patch, Stream destination, CancellationToken token)
    {
        using var reader = new BinaryReader(patch, System.Text.Encoding.UTF8, leaveOpen: true);
        if (!reader.ReadBytes(4).AsSpan().SequenceEqual("YTD1"u8))
            throw new InvalidDataException("Unrecognized patch.");
        int length = reader.ReadInt32();
        if (length is <= 0 or > (int)MaxExecutable) throw new InvalidDataException("Invalid patch size.");
        byte[] expected = reader.ReadBytes(32);
        byte[] buffer = new byte[65536];
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        for (int pos = 0; pos < length; pos += buffer.Length)
        {
            token.ThrowIfCancellationRequested();
            int count = Math.Min(buffer.Length, length - pos);
            int offset = reader.ReadInt32();
            if (offset < -1 || (offset >= 0 && offset > basis.Length - count))
                throw new InvalidDataException("Patch does not match installation.");
            if (offset >= 0) basis.Position = offset;
            (offset == -1 ? patch : basis).ReadExactly(buffer.AsSpan(0, count));
            hash.AppendData(buffer, 0, count);
            destination.Write(buffer, 0, count);
        }
        if (patch.ReadByte() != -1 || !hash.GetHashAndReset().AsSpan().SequenceEqual(expected))
            throw new InvalidDataException("Rebuilt executable failed verification.");
    }

    private static async Task<bool> TryDeltaAsync(AppRelease delta, string target, string package, string staged,
        IProgress<UpdateProgress> progress, CancellationToken token)
    {
        try
        {
            await DownloadAsync(delta, package, "Patch", progress, token);
            progress.Report(new("Verifying patch and rebuilding app…", 100));
            await Task.Run(() =>
            {
                using var patch = File.OpenRead(package);
                if (!Convert.ToHexString(SHA256.HashData(patch)).Equals(delta.Digest, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Patch digest mismatch.");
                patch.Position = 0;
                using var basis = File.OpenRead(target);
                using var output = File.Create(staged);
                ApplyDelta(basis, patch, output, token);
            }, token);
            CheckVersion(staged, delta);
            return true;
        }
        catch (Exception e) when (e is IOException or InvalidDataException or HttpRequestException or System.ComponentModel.Win32Exception)
        {
            token.ThrowIfCancellationRequested();
            File.Delete(staged);
            progress.Report(new("Patch unavailable or incompatible. Switching to the full ZIP…"));
            return false;
        }
    }
}
