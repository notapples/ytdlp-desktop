namespace YtDlpDesktop;

internal enum SegmentMode { Off, Chapters, Remove }

[Flags]
internal enum SegmentKind
{
    None = 0, Sponsor = 1, SelfPromo = 2, Intro = 4, Outro = 8,
    Interaction = 16, Preview = 32, Filler = 64, NonMusic = 128
}

internal sealed record SegmentProfile(SegmentMode Mode, SegmentKind Kinds)
{
    internal static readonly (SegmentKind Kind, string Code, string Label)[] Categories =
    [
        (SegmentKind.Sponsor, "sponsor", "Paid sponsors"),
        (SegmentKind.SelfPromo, "selfpromo", "Self-promotion"),
        (SegmentKind.Intro, "intro", "Intros"),
        (SegmentKind.Outro, "outro", "Outros"),
        (SegmentKind.Interaction, "interaction", "Like and subscribe reminders"),
        (SegmentKind.Preview, "preview", "Previews and recaps"),
        (SegmentKind.Filler, "filler", "Filler"),
        (SegmentKind.NonMusic, "music_offtopic", "Non-music sections")
    ];

    internal string Codes => string.Join(",", Categories.Where(c => Kinds.HasFlag(c.Kind)).Select(c => c.Code));
    internal string Label => Mode switch
    {
        SegmentMode.Chapters => "Mark chapters",
        SegmentMode.Remove => "Remove segments",
        _ => "Off"
    };

    internal static SegmentProfile? ForJob(DesktopSettings settings, Uri link, DownloadOptions options)
    {
        if (options.Engine != DownloadEngine.Video ||
            !(link.IdnHost.Equals("youtube.com", StringComparison.OrdinalIgnoreCase)
              || link.IdnHost.EndsWith(".youtube.com", StringComparison.OrdinalIgnoreCase)
              || link.IdnHost is "youtu.be" or "www.youtu.be"))
            return null;
        var profile = options.Audio ? settings.AudioSegments : settings.VideoSegments;
        return profile is { Mode: SegmentMode.Chapters or SegmentMode.Remove }
            && profile.Codes.Length > 0 ? profile : null;
    }

    // Separate variants so yt-dlp never cuts the ordinary download or a different selection.
    internal string Suffix => $"-SB{(int)Mode}-{(int)Kinds:X2}";
}
