using System.Security.Cryptography;
using System.Text.Json;
using YtDlpDesktop;

internal static class UpdateSmoke
{
    internal static void Verify()
    {
        byte[] basis = new byte[65540];
        new Random(7).NextBytes(basis);
        byte[] expected = [.. basis.AsSpan(4).ToArray(), 1, 2, 3];
        using var patch = new MemoryStream();
        using var writer = new BinaryWriter(patch);
        writer.Write("YTD1"u8);
        writer.Write(expected.Length);
        writer.Write(SHA256.HashData(expected));
        writer.Write(4);
        writer.Write(-1);
        writer.Write(new byte[] { 1, 2, 3 });
        patch.Position = 0;
        using var output = new MemoryStream();
        AppUpdate.ApplyDelta(new MemoryStream(basis), patch, output, default);
        if (!output.ToArray().SequenceEqual(expected)) throw new Exception("Incorrect patch output.");
        basis[5] ^= 1;
        patch.Position = 0;
        try
        {
            AppUpdate.ApplyDelta(new MemoryStream(basis), patch, Stream.Null, default);
            throw new Exception("Accepted wrong base executable.");
        }
        catch (InvalidDataException) { }

        object Asset(string name, int size) => new
        {
            name, size, digest = "sha256:" + new string('a', 64),
            browser_download_url = "https://github.com/notapples/ytdlp-desktop/releases/download/v1.0.2/" + name
        };
        var release = JsonSerializer.SerializeToElement(new
        {
            tag_name = "v1.0.2",
            assets = new[] { Asset("YtDlpDesktop-win-x64.zip", 1000), Asset("YtDlpDesktop-from-v1.0.1.delta", 100) }
        });
        if (AppUpdate.ParseRelease(release, new Version(1, 0, 1))?.Delta?.Size != 100 ||
            AppUpdate.ParseRelease(release, new Version(1, 0, 0))?.Delta != null)
            throw new Exception("Incorrect version-specific patch selection.");
    }
}
