using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace YtDlpDesktop;

internal sealed record SavedMusicTags(string FileName, MusicTags Tags)
{
    public override string ToString()
    {
        string[] details = [Tags.Artist, Tags.Title, Tags.Album];
        string label = string.Join(" · ", details.Where(value => !string.IsNullOrWhiteSpace(value)));
        return label.Length == 0 ? "Untitled saved tags" : label;
    }
}

internal sealed class MusicTagPresets(string folder)
{
    internal MusicTags? Load(Uri link) => Read(FilePath(link));

    internal SavedMusicTags[] History()
    {
        try
        {
            return new DirectoryInfo(folder).EnumerateFiles("*.json")
                .OrderByDescending(file => file.LastWriteTimeUtc)
                .ThenBy(file => file.Name, StringComparer.Ordinal)
                .Select(file => Read(file.FullName) is MusicTags tags ? new SavedMusicTags(file.Name, tags) : null)
                .OfType<SavedMusicTags>()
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

    internal void Save(Uri link, MusicTags tags) => Write(FilePath(link), tags);

    internal void Update(SavedMusicTags entry, MusicTags tags) =>
        Write(Path.Combine(folder, entry.FileName), tags);

    internal void Delete(SavedMusicTags entry)
    {
        string key = Path.GetFileNameWithoutExtension(entry.FileName);
        if (key.Length != 64 || !key.All(Uri.IsHexDigit) || entry.FileName != key + ".json")
            throw new ArgumentException("Invalid saved tag filename.", nameof(entry));
        File.Delete(Path.Combine(folder, entry.FileName));
    }

    private void Write(string destination, MusicTags tags)
    {
        Directory.CreateDirectory(folder);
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
