using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace YtDlpDesktop;

internal sealed record MusicTags(string Title = "", string Artist = "", string AlbumArtist = "",
    string Album = "", string Track = "", string Year = "", string Genre = "", CoverChoice? Cover = null)
{
    internal (string Key, string Value)[] Fields() =>
        [("title", Title), ("artist", Artist), ("album_artist", AlbumArtist), ("album", Album),
            ("track", Track), ("date", Year), ("genre", Genre)];

    internal MusicTags WithFallback(MusicTags fallback) => new(
        Pick(Title, fallback.Title), Pick(Artist, fallback.Artist), Pick(AlbumArtist, fallback.AlbumArtist),
        Pick(Album, fallback.Album), Pick(Track, fallback.Track), Pick(Year, fallback.Year), Pick(Genre, fallback.Genre),
        Cover ?? fallback.Cover);

    private static string Pick(string value, string fallback) => value.Length == 0 ? fallback : value;
}

internal sealed record CoverChoice(string? LocalPath = null, Guid? Release = null, Guid? ReleaseGroup = null,
    string? YouTubeVideoId = null, string? YouTubeMusicArtwork = null);

internal sealed record YouTubeMusicMatch(string VideoId, MusicTags Tags)
{
    public override string ToString() => "YouTube Music · " + string.Join(" · ", new[] { Tags.Artist, Tags.Title, Tags.Album }
        .Where(value => value.Length > 0));
}

internal sealed record ReleaseMatch(string RecordingTitle, string RecordingArtist, Guid Recording,
    Guid Release, Guid? ReleaseGroup, string Album, string Year, string Edition)
{
    public override string ToString() =>
        $"{RecordingArtist} – {RecordingTitle}  |  {Album}{(Year.Length > 0 ? $" ({Year})" : "")}{Edition}";
}

internal static class MusicLookup
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(22) };
    private static readonly HttpClient CoverHttp = new(new HttpClientHandler { AllowAutoRedirect = false })
    { Timeout = TimeSpan.FromSeconds(12) };
    private static readonly SemaphoreSlim MusicBrainzLane = new(1);
    private static long lastRequest;

    static MusicLookup()
    {
        Http.DefaultRequestHeaders.UserAgent.ParseAdd("yt-dlp-Desktop/0.4 (https://github.com/notapples/ytdlp-desktop)");
        CoverHttp.DefaultRequestHeaders.UserAgent.ParseAdd("yt-dlp-Desktop/0.5 (https://github.com/notapples/ytdlp-desktop)");
    }

    internal static MusicTags ReadSource(string json)
    {
        using var document = JsonDocument.Parse(json);
        return ReadSource(document.RootElement);
    }

    private static MusicTags ReadSource(JsonElement source)
    {
        string track = Read(source, "track");
        string title = Read(source, "title");
        string artist = First(Read(source, "artist"), First(Read(source, "artists"), Read(source, "creator")));
        if (track.Length == 0 || artist.Length == 0)
        {
            var split = Regex.Match(title, @"^(.+?)\s+[-–—]\s+(.+)$");
            if (split.Success)
            {
                string left = split.Groups[1].Value.Trim();
                string right = split.Groups[2].Value.Trim();
                if (artist.Length == 0 && (track.Length == 0 || right.StartsWith(track, StringComparison.OrdinalIgnoreCase)))
                    artist = left;
                if (track.Length == 0 && left.Equals(artist, StringComparison.OrdinalIgnoreCase))
                    track = right;
            }
        }
        if (artist.Length == 0 && Read(source, "uploader") is string uploader
            && uploader.EndsWith(" - Topic", StringComparison.OrdinalIgnoreCase))
            artist = uploader[..^8].Trim();
        track = Regex.Replace(First(track, title),
            @"(?:\s*[\[(](official (music )?(video|audio)|lyrics?|lyric video|visuali[sz]er|hd|4k|full)[\])])+\s*$",
            "", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        return new MusicTags(track, artist, First(Read(source, "album_artist"), Read(source, "album_artists")), Read(source, "album"),
            Read(source, "track_number"), First(Year(Read(source, "release_year")), Year(Read(source, "release_date"))),
            First(Read(source, "genre"), Read(source, "genres")));
    }

    internal static async Task<YouTubeMusicMatch?> YouTubeMusicTrackAsync(string videoId, bool requireCatalogTags,
        CancellationToken token)
    {
        var url = new Uri($"https://music.youtube.com/watch?v={videoId}");
        string[] lines = await Tools.ReadMusicJsonAsync(url, search: false, token);
        var result = ReadYouTubeMusicMatch(lines[0], requireCatalogTags);
        return result?.VideoId == videoId ? result : null;
    }

    internal static async Task<YouTubeMusicMatch[]> SearchYouTubeMusicAsync(string title, string artist, CancellationToken token)
    {
        string query = Uri.EscapeDataString($"{artist} {title}".Trim());
        var url = new Uri($"https://music.youtube.com/search?q={query}#songs");
        string[] lines = await Tools.ReadMusicJsonAsync(url, search: true, token);
        return lines.Select(line => ReadYouTubeMusicMatch(line, requireCatalogTags: false))
            .OfType<YouTubeMusicMatch>().DistinctBy(match => match.VideoId).ToArray();
    }

    internal static YouTubeMusicMatch? ReadYouTubeMusicMatch(string json, bool requireCatalogTags)
    {
        using var document = JsonDocument.Parse(json);
        var source = document.RootElement;
        string id = Read(source, "id");
        if (!Tools.IsYouTubeVideoId(id))
            return null;
        var tags = ReadSource(source);
        string artists = First(Read(source, "artist"), Read(source, "artists"));
        if (requireCatalogTags && (Read(source, "track").Length == 0 || artists.Length == 0 || tags.Album.Length == 0))
            return null;
        if (tags.Title.Length == 0)
            return null;
        var artwork = Items(source, "thumbnails")
            .Where(image => int.TryParse(Read(image, "width"), out int width) && width >= 100
                && Read(image, "width") == Read(image, "height"))
            .OrderByDescending(image => int.TryParse(Read(image, "width"), out int width) ? width : 0)
            .Select(image => Read(image, "url"))
            .FirstOrDefault(value => ParseMusicArtwork(value) is not null);
        return new YouTubeMusicMatch(id, tags with
        {
            Artist = First(artists, First(tags.Artist, Read(source, "uploader"))),
            Cover = new CoverChoice(YouTubeVideoId: id, YouTubeMusicArtwork: artwork)
        });
    }

    internal static async Task<List<ReleaseMatch>> SearchAsync(string title, string artist, CancellationToken token)
    {
        static string Quote(string value) => "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
        string query = "recording:" + Quote(title);
        if (artist.Length > 0)
            query += " AND artist:" + Quote(artist);
        using var data = await MusicBrainzAsync($"recording?limit=12&fmt=json&query={Uri.EscapeDataString(query)}", token);
        var results = new List<ReleaseMatch>();
        var seen = new HashSet<(Guid, string, string)>();
        foreach (var recording in Items(data.RootElement, "recordings"))
        {
            if (!Guid.TryParse(Read(recording, "id"), out Guid recordingId))
                continue;
            foreach (var release in Items(recording, "releases"))
            {
                string status = Read(release, "status");
                if ((status.Length > 0 && status != "Official") || !Guid.TryParse(Read(release, "id"), out Guid releaseId))
                    continue;
                string album = Read(release, "title");
                string year = Year(Read(release, "date"));
                if (!seen.Add((recordingId, album, year)))
                    continue;
                var group = Property(release, "release-group");
                Guid? groupId = Guid.TryParse(Read(group, "id"), out Guid id) ? id : null;
                string type = Read(group, "primary-type");
                string edition = Read(release, "disambiguation");
                string suffix = string.Join(" · ", new[] { type, edition, Read(recording, "disambiguation") }.Where(item => item.Length > 0));
                results.Add(new ReleaseMatch(Read(recording, "title"), Credit(recording), recordingId,
                    releaseId, groupId, album, year, suffix.Length == 0 ? "" : " · " + suffix));
                if (results.Count == 30)
                    return results;
            }
        }
        return results;
    }

    internal static async Task<MusicTags> ReleaseAsync(ReleaseMatch match, CancellationToken token)
    {
        using var data = await MusicBrainzAsync($"release/{match.Release:D}?inc=recordings+artist-credits+release-groups+genres&fmt=json", token);
        var release = data.RootElement;
        JsonElement track = default;
        foreach (var medium in Items(release, "media"))
        {
            track = Items(medium, "tracks").FirstOrDefault(item =>
                Guid.TryParse(Read(Property(item, "recording"), "id"), out Guid id) && id == match.Recording);
            if (track.ValueKind != JsonValueKind.Undefined)
                break;
        }
        string genre = Genre(release);
        if (genre.Length == 0 && match.ReleaseGroup is Guid group)
        {
            try
            {
                using var groupData = await MusicBrainzAsync($"release-group/{group:D}?inc=genres&fmt=json", token);
                genre = Genre(groupData.RootElement);
            }
            catch (HttpRequestException) { }
        }
        var art = Property(release, "cover-art-archive");
        bool advertised = Property(art, "front").ValueKind == JsonValueKind.True;
        return new MusicTags(First(Read(track, "title"), match.RecordingTitle),
            First(Credit(track), match.RecordingArtist), Credit(release), First(Read(release, "title"), match.Album),
            Read(track, "number"), First(Year(Read(release, "date")), match.Year), genre,
            new CoverChoice(Release: advertised || match.ReleaseGroup is null ? match.Release : null, ReleaseGroup: match.ReleaseGroup));
    }

    internal static async Task<bool> SaveCoverAsync(CoverChoice choice, string output, CancellationToken token)
    {
        const int maxBytes = 8 * 1024 * 1024;
        if (choice.LocalPath is string local)
        {
            await using var source = File.OpenRead(local);
            await CopyImageAsync(source, output, maxBytes, token);
            return true;
        }

        var candidates = new List<Uri>(4);
        if (ParseMusicArtwork(choice.YouTubeMusicArtwork) is Uri musicArtwork)
            candidates.Add(musicArtwork);
        if (choice.Release is Guid release)
            candidates.Add(new Uri($"https://coverartarchive.org/release/{release:D}/front-500"));
        if (choice.ReleaseGroup is Guid group)
            candidates.Add(new Uri($"https://coverartarchive.org/release-group/{group:D}/front-500"));
        if (choice.YouTubeVideoId is string video && Tools.IsYouTubeVideoId(video))
            candidates.Add(new Uri($"https://i.ytimg.com/vi/{video}/hqdefault.jpg"));
        foreach (Uri candidate in candidates)
        {
            try
            {
                using var attempt = CancellationTokenSource.CreateLinkedTokenSource(token);
                attempt.CancelAfter(TimeSpan.FromSeconds(8));
                if (await SaveRemoteCoverAsync(candidate, output, maxBytes, attempt.Token))
                    return true;
            }
            catch (Exception error) when (!token.IsCancellationRequested
                && error is HttpRequestException or IOException or OperationCanceledException) { }
        }
        return false;
    }

    private static async Task<bool> SaveRemoteCoverAsync(Uri url, string output, int maxBytes, CancellationToken token)
    {
        for (int hop = 0; hop < 5; hop++)
        {
            using var response = await CoverHttp.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, token);
            if ((int)response.StatusCode is >= 300 and < 400 && response.Headers.Location is Uri location)
            {
                var next = new Uri(url, location);
                if (!IsCoverHost(next.Host) || next.UserInfo.Length > 0 || !next.IsDefaultPort
                    || next.Scheme is not ("https" or "http"))
                    return false;
                url = next.Scheme == "http" ? new UriBuilder(next) { Scheme = "https", Port = -1 }.Uri : next;
                continue;
            }
            if (!response.IsSuccessStatusCode || response.Content.Headers.ContentType?.MediaType is not ("image/jpeg" or "image/png" or "image/webp"))
                return false;
            await using var image = await response.Content.ReadAsStreamAsync(token);
            await CopyImageAsync(image, output, maxBytes, token);
            return true;
        }
        return false;
    }

    private static bool IsCoverHost(string host) => host is "coverartarchive.org" or "archive.org" or "i.ytimg.com"
        || host.EndsWith(".archive.org", StringComparison.OrdinalIgnoreCase) || IsMusicArtworkHost(host);

    private static bool IsMusicArtworkHost(string host) =>
        host is "lh3.googleusercontent.com" or "yt3.googleusercontent.com" or "yt3.ggpht.com" or "i.ytimg.com";

    private static Uri? ParseMusicArtwork(string? value) =>
        Uri.TryCreate(value, UriKind.Absolute, out Uri? url) && url.Scheme == "https" && url.IsDefaultPort
        && url.UserInfo.Length == 0 && IsMusicArtworkHost(url.Host) ? url : null;

    private static async Task CopyImageAsync(Stream source, string output, int maximum, CancellationToken token)
    {
        await using var destination = File.Create(output);
        var buffer = new byte[32768];
        int total = 0, size;
        while ((size = await source.ReadAsync(buffer.AsMemory(), token)) != 0)
        {
            total += size;
            if (total > maximum)
                throw new IOException("Cover artwork exceeds the 8 MB limit. Choose a smaller image.");
            await destination.WriteAsync(buffer.AsMemory(0, size), token);
        }
        if (total == 0)
            throw new IOException("The cover image is empty.");
    }

    private static async Task<JsonDocument> MusicBrainzAsync(string route, CancellationToken token)
    {
        await MusicBrainzLane.WaitAsync(token);
        try
        {
            long elapsed = Environment.TickCount64 - lastRequest;
            if (elapsed < 1100)
                await Task.Delay((int)(1100 - elapsed), token);
            lastRequest = Environment.TickCount64;
            using var response = await Http.GetAsync("https://musicbrainz.org/ws/2/" + route, token);
            response.EnsureSuccessStatusCode();
            await using var body = await response.Content.ReadAsStreamAsync(token);
            return await JsonDocument.ParseAsync(body, cancellationToken: token);
        }
        finally { MusicBrainzLane.Release(); }
    }

    private static string Credit(JsonElement entity) =>
        string.Concat(Items(entity, "artist-credit").Select(credit =>
            First(Read(credit, "name"), Read(Property(credit, "artist"), "name")) + Read(credit, "joinphrase", trim: false))).Trim();

    private static string Genre(JsonElement entity) => Items(entity, "genres")
        .OrderByDescending(genre => int.TryParse(Read(genre, "count"), out int count) ? count : 0)
        .Select(genre => Read(genre, "name")).FirstOrDefault(name => name.Length > 0) ?? "";

    private static JsonElement Property(JsonElement item, string key) =>
        item.ValueKind == JsonValueKind.Object && item.TryGetProperty(key, out var value) ? value : default;

    private static IEnumerable<JsonElement> Items(JsonElement item, string key)
    {
        if (Property(item, key) is { ValueKind: JsonValueKind.Array } array)
            foreach (var value in array.EnumerateArray())
                yield return value;
    }

    private static string Read(JsonElement item, string key, bool trim = true)
    {
        var value = Property(item, key);
        string result = value.ValueKind switch
        {
            JsonValueKind.String => value.GetString() ?? "",
            JsonValueKind.Number => value.GetRawText(),
            JsonValueKind.Array => string.Join(", ", value.EnumerateArray()
                .Where(entry => entry.ValueKind == JsonValueKind.String).Select(entry => entry.GetString())),
            _ => ""
        };
        return trim ? result.Trim() : result;
    }

    private static string First(string first, string second) => first.Length > 0 ? first : second;
    private static string Year(string value) => value.Length >= 4 && value[..4].All(char.IsAsciiDigit) ? value[..4] : "";
}
