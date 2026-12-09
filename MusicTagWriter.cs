using System.Buffers.Binary;
using System.Net.Http;

namespace YtDlpDesktop;

internal static class MusicTagWriter
{
    internal static bool Supports(string? format) => format is "mp3" or "m4a" or "flac" or "opus";

    internal static string? FindAudio(string? reported, string folder, string? format, string? mediaId)
    {
        if (!Supports(format))
            return null;
        string extension = "." + format;
        if (reported is not null && Path.GetExtension(reported).Equals(extension, StringComparison.OrdinalIgnoreCase)
            && File.Exists(reported))
            return reported;
        if (string.IsNullOrEmpty(mediaId))
            return null;
        string suffix = $" [{mediaId}]{extension}";
        string[] matches = Directory.EnumerateFiles(folder)
            .Where(path => Path.GetFileName(path).EndsWith(suffix, StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
        return matches.Length == 1 ? matches[0] : null;
    }

    internal static string RenameAudio(string file, MusicTags tags, string? mediaId)
    {
        if (tags.Title.Length == 0 || string.IsNullOrEmpty(mediaId)
            || mediaId.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            return file;
        string label = tags.Artist.Length > 0 ? $"{tags.Artist} - {tags.Title}" : tags.Title;
        var invalid = Path.GetInvalidFileNameChars();
        label = string.Concat(label.Select(character => invalid.Contains(character) ? '_' : character)).Trim(' ', '.');
        if (label.Length == 0)
            return file;
        if (label.Length > 110)
            label = label[..110].TrimEnd(' ', '.');
        string renamed = Path.Combine(Path.GetDirectoryName(file)!, $"{label} [{mediaId}]{Path.GetExtension(file)}");
        if (string.Equals(file, renamed, StringComparison.OrdinalIgnoreCase))
            return file;
        try
        {
            File.Move(file, renamed);
            return renamed;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return file;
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
