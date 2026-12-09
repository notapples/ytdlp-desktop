using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace YtDlpDesktop;

internal sealed class MusicTagPresets(string folder)
{
    internal MusicTags? Load(Uri link) => Read(FilePath(link));

    internal MusicTags[] History()
    {
        try
        {
            return new DirectoryInfo(folder).EnumerateFiles("*.json")
                .OrderByDescending(file => file.LastWriteTimeUtc)
                .ThenBy(file => file.Name, StringComparer.Ordinal)
                .Select(file => Read(file.FullName))
                .OfType<MusicTags>()
                .Distinct()
                .ToArray();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static MusicTags? Read(string path)
    {
        try
        {
            using var file = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            return JsonSerializer.Deserialize<MusicTags>(file);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    internal void Save(Uri link, MusicTags tags)
    {
        Directory.CreateDirectory(folder);
        string destination = FilePath(link);
        string staging = destination + "." + Guid.NewGuid().ToString("N");
        try
        {
            using (var file = File.Create(staging))
                JsonSerializer.Serialize(file, tags);
            File.Move(staging, destination, overwrite: true);
        }
        finally
        {
            try { File.Delete(staging); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
    }

    private string FilePath(Uri link)
    {
        string source = Tools.YouTubeVideoId(link) is string id ? "youtube:" + id : link.AbsoluteUri;
        string key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(source)));
        return Path.Combine(folder, key + ".json");
    }
}
