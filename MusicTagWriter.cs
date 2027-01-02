using System.Buffers.Binary;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace YtDlpDesktop;

internal static class MusicTagWriter
{
    internal static bool Supports(string? format) => format is "mp3" or "m4a" or "flac" or "opus";

    internal static string? FindAudio(string? reported, string folder, string? format, string? mediaId, string? indexFolder = null)
    {
        if (!Supports(format))
            return null;
        string extension = "." + format;
        if (reported is not null && Path.GetExtension(reported).Equals(extension, StringComparison.OrdinalIgnoreCase)
            && File.Exists(reported))
            return reported;
        if (string.IsNullOrEmpty(mediaId))
            return null;
        string index = IndexPath(folder, extension, mediaId, indexFolder);
        try
        {
            var saved = JsonSerializer.Deserialize<TaggedFile>(File.ReadAllText(index));
            if (saved is not null && Path.GetFileName(saved.Name) == saved.Name
                && Path.GetExtension(saved.Name).Equals(extension, StringComparison.OrdinalIgnoreCase))
            {
                var match = new FileInfo(Path.Combine(folder, saved.Name));
                if (match.Exists && match.Length == saved.Size && match.LastWriteTimeUtc.Ticks == saved.Modified)
                    return match.FullName;
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException) { }
        string suffix = $" [{mediaId}]{extension}";
        string[] matches = Directory.EnumerateFiles(folder)
            .Where(path => Path.GetFileName(path).EndsWith(suffix, StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
        return matches.Length == 1 ? matches[0] : null;
    }

    internal static string RenameAudio(string file, MusicTags tags, string? mediaId, string? indexFolder = null)
    {
        if (tags.Title.Length == 0)
            return file;
        string label = tags.Artist.Length > 0 ? $"{tags.Artist} - {tags.Title}" : tags.Title;
        var invalid = Path.GetInvalidFileNameChars();
        label = string.Concat(label.Select(character => invalid.Contains(character) ? '_' : character)).Trim(' ', '.');
        if (label.Length == 0)
            return file;
        if (label.Length > 110)
            label = label[..110].TrimEnd(' ', '.');
        string folder = Path.GetDirectoryName(file)!;
        string extension = Path.GetExtension(file);
        for (int attempt = 1; attempt <= 99; attempt++)
        {
            string suffix = attempt == 1 ? "" : $" ({attempt})";
            string renamed = Path.Combine(folder, $"{label}{suffix}{extension}");
            if (string.Equals(file, renamed, StringComparison.OrdinalIgnoreCase))
                break;
            try
            {
                File.Move(file, renamed);
                file = renamed;
                break;
            }
            catch (IOException) when (File.Exists(renamed)) { }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { break; }
        }
        if (!string.IsNullOrEmpty(mediaId))
            RememberAudio(file, IndexPath(folder, extension, mediaId, indexFolder));
        return file;
    }

    private sealed record TaggedFile(string Name, long Size, long Modified);

    private static string IndexPath(string folder, string extension, string mediaId, string? indexFolder)
    {
        indexFolder ??= Path.Combine(Tools.DataDirectory, "tagged-audio");
        return Path.Combine(indexFolder, IndexKey(folder, extension, mediaId) + ".json");
    }

    internal static string IndexKey(string folder, string extension, string mediaId)
    {
        string canonicalFolder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)).ToUpperInvariant();
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            $"{canonicalFolder}\n{extension.ToLowerInvariant()}\n{mediaId}")));
    }

    private static void RememberAudio(string file, string index)
    {
        string staging = index + "." + Guid.NewGuid().ToString("N");
        try
        {
            var info = new FileInfo(file);
            Directory.CreateDirectory(Path.GetDirectoryName(index)!);
            File.WriteAllText(staging, JsonSerializer.Serialize(new TaggedFile(info.Name, info.Length, info.LastWriteTimeUtc.Ticks)));
            File.Move(staging, index, overwrite: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            try { File.Delete(staging); }
            catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException) { }
        }
    }

    internal static async Task<string?> WriteAsync(string file, string folder, MusicTags tags, Action<string> report,
        CancellationToken token)
    {
        string relative = Path.GetRelativePath(folder, file);
        string extension = Path.GetExtension(file);
        if (relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal)
            || Path.IsPathFullyQualified(relative) || !File.Exists(file) || extension.Length < 2
            || !Supports(extension[1..].ToLowerInvariant()))
            throw new IOException("The downloaded audio file could not be found in the selected folder for tagging.");
        string directory = Path.GetDirectoryName(file)!;
        string prefix = Path.Combine(directory, $".yt-dlp-tags-{Guid.NewGuid():N}");
        string output = prefix + extension;
        string downloadedCover = prefix + ".img";
        string jpeg = prefix + ".jpg";
        string pictureTag = prefix + ".ffmetadata";
        string? note = null;
        bool coverReady = false;
        bool opus = extension.Equals(".opus", StringComparison.OrdinalIgnoreCase);
        try
        {
            if (tags.Cover is CoverChoice cover)
            {
                try
                {
                    using var artwork = CancellationTokenSource.CreateLinkedTokenSource(token);
                    artwork.CancelAfter(TimeSpan.FromSeconds(30));
                    if (await MusicLookup.SaveCoverAsync(cover, downloadedCover, artwork.Token))
                    {
                        int coverCode = await Tools.RunFfmpegAsync(directory,
                            ["-hide_banner", "-loglevel", "error", "-nostdin", "-n", "-i", downloadedCover,
                                "-vf", "scale=600:600:force_original_aspect_ratio=decrease", "-frames:v", "1",
                                "-c:v", "mjpeg", "-update", "1", jpeg], report, artwork.Token);
                        coverReady = coverCode == 0 && File.Exists(jpeg);
                    }
                }
                catch (Exception error) when (!token.IsCancellationRequested
                    && error is HttpRequestException or IOException or UnauthorizedAccessException or OperationCanceledException)
                {
                    report(error.Message);
                }
                if (!coverReady)
                {
                    note = "Music tags saved. The selected cover was unavailable.";
                    report(note);
                }
            }

            var args = new List<string> { "-hide_banner", "-loglevel", "error", "-nostdin", "-n", "-i", file };
            if (coverReady && opus)
            {
                byte[] image = await File.ReadAllBytesAsync(jpeg, token);
                using var stream = new MemoryStream(image, writable: false);
                using var bitmap = Image.FromStream(stream);
                string picture = PictureBlock(image, bitmap.Width, bitmap.Height);
                await File.WriteAllTextAsync(pictureTag, ";FFMETADATA1\nMETADATA_BLOCK_PICTURE=" + picture + "\n", token);
                args.AddRange(["-f", "ffmetadata", "-i", pictureTag, "-map_metadata:s:a:0", "1:g",
                    "-map_metadata:s:a:0", "0:s:a:0"]);
            }
            else if (coverReady)
            {
                args.AddRange(["-i", jpeg]);
            }

            args.AddRange(["-map", "0:a", "-map_metadata", "0", "-c", "copy"]);
            if (!opus && coverReady)
            {
                args.AddRange(["-map", "1:v:0", "-disposition:v:0", "attached_pic", "-metadata:s:v:0",
                    "title=Album cover", "-metadata:s:v:0", "comment=Cover (front)"]);
            }
            else if (!opus)
            {
                args.AddRange(["-map", "0:v?"]);
            }
            if (extension.Equals(".mp3", StringComparison.OrdinalIgnoreCase))
                args.AddRange(["-id3v2_version", "3"]);
            foreach (var (key, value) in tags.Fields())
                if (value.Length > 0)
                    args.AddRange([opus ? "-metadata:s:a:0" : "-metadata", $"{key}={value}"]);
            args.Add(output);

            if (await Tools.RunFfmpegAsync(directory, args, report, token) != 0 || !File.Exists(output)
                || new FileInfo(output).Length == 0)
                throw new IOException("FFmpeg could not embed the music tags. The original download was kept.");
            token.ThrowIfCancellationRequested();
            File.Move(output, file, overwrite: true);
            return note;
        }
        finally
        {
            foreach (string temporary in new[] { output, downloadedCover, jpeg, pictureTag })
            {
                try { File.Delete(temporary); }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
            }
        }
    }

    private static string PictureBlock(byte[] image, int width, int height)
    {
        // Opus embeds artwork as a base64-encoded FLAC picture block in its Vorbis comments.
        ReadOnlySpan<byte> mime = "image/jpeg"u8;
        byte[] block = new byte[32 + mime.Length + image.Length];
        BinaryPrimitives.WriteInt32BigEndian(block.AsSpan(0), 3);
        BinaryPrimitives.WriteInt32BigEndian(block.AsSpan(4), mime.Length);
        mime.CopyTo(block.AsSpan(8));
        int offset = 12 + mime.Length;
        BinaryPrimitives.WriteInt32BigEndian(block.AsSpan(offset), width);
        BinaryPrimitives.WriteInt32BigEndian(block.AsSpan(offset + 4), height);
        BinaryPrimitives.WriteInt32BigEndian(block.AsSpan(offset + 8), 24);
        BinaryPrimitives.WriteInt32BigEndian(block.AsSpan(offset + 16), image.Length);
        image.CopyTo(block.AsSpan(offset + 20));
        return Convert.ToBase64String(block);
    }
}
