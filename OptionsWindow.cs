using System.Globalization;

namespace YtDlpDesktop;

internal sealed class OptionsWindow : Form
{
    private readonly DownloadEngine engine;
    private readonly CheckBox playlist = Check("Include the playlist when a link points to one");
    private readonly TextBox playlistItems = Ui.Input("Playlist items");
    private readonly CheckBox captions = Check("Save available subtitles or auto-captions (.srt)");
    private readonly TextBox languages = Ui.Input("Caption language codes");
    private readonly CheckBox thumbnail = Check("Save the thumbnail as a separate image");
    private readonly CheckBox cover = Check("Embed cover art in the media file");
    private readonly CheckBox metadata = Check("Embed media metadata");
    private readonly CheckBox lyrics = Check("Save synced lyrics (.lrc) when available");
    private readonly CheckBox galleryMetadata = Check("Save metadata JSON alongside images");
    private readonly CheckBox remux = Check("Remux finished recordings to MP4 with FFmpeg");
    private readonly TextBox galleryRange = Ui.Input("Image range");
    private readonly ComboBox provider = Ui.Select("Audio source");
    private readonly Label error = Ui.Label("");
    private static readonly string[] Providers = ["Default", "YouTube Music", "YouTube", "SoundCloud", "Bandcamp"];
    private static readonly string?[] ProviderValues = [null, "youtube-music", "youtube", "soundcloud", "bandcamp"];
    internal DesktopSettings Settings { get; private set; }

    internal OptionsWindow(DownloadEngine engine, DesktopSettings settings, bool supportsCover)
    {
        this.engine = engine;
        Settings = settings;
        Ui.Style(this);
        Text = $"{Tools.Label(engine)} download options";
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        ShowInTaskbar = false;
        MinimizeBox = MaximizeBox = false;
        var content = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = new Padding(18, 14, 18, 16), MinimumSize = new Size(500, 0),
            FlowDirection = FlowDirection.TopDown, WrapContents = false };
        Controls.Add(content);
        var heading = Ui.Label(Text);
        heading.Font = new Font(Font.FontFamily, 15, FontStyle.Bold);
        heading.Margin = new Padding(3, 0, 3, 12);
        content.Controls.Add(heading);
        switch (engine)
        {
            case DownloadEngine.Video:
                playlist.Checked = settings.Playlist;
                playlistItems.Text = settings.PlaylistItems ?? "";
                playlistItems.PlaceholderText = "5: starts at item 5; 1,3,5:8 selects items";
                playlistItems.ReadOnly = !playlist.Checked;
                playlist.CheckedChanged += (_, _) => playlistItems.ReadOnly = !playlist.Checked;
                captions.Checked = settings.Captions;
                languages.Text = settings.Languages;
                languages.PlaceholderText = "For example en,es";
                languages.ReadOnly = !captions.Checked;
                captions.CheckedChanged += (_, _) => languages.ReadOnly = !captions.Checked;
                thumbnail.Checked = settings.Thumbnail;
                cover.Checked = settings.Cover;
                cover.Enabled = supportsCover;
                if (!supportsCover)
                    cover.Text = "Cover art unavailable for this format";
                metadata.Checked = settings.Metadata;
                content.Controls.AddRange([playlist, Field(playlistItems), captions, Field(languages), thumbnail, cover, metadata]);
                var sponsor = Ui.Button("SponsorBlock…");
                var summary = Ui.Label("", muted: true);
                void RefreshSummary()
                {
                    summary.Text = $"Video · {Settings.VideoSegments?.Label ?? "Off"}   /   Audio · {Settings.AudioSegments?.Label ?? "Off"}";
                }
                RefreshSummary();
                sponsor.Click += (_, _) =>
                {
                    using var dialog = new SponsorBlockWindow(Settings);
                    if (dialog.ShowDialog(this) != DialogResult.OK)
                        return;
                    Settings = dialog.Settings;
                    RefreshSummary();
                };
                content.Controls.Add(Ui.Row(sponsor, summary));
                var speed = Ui.Button("Download acceleration…");
                var state = Ui.Label("", muted: true);
                void ShowSpeed() => state.Text = Settings.AriaConnections is 2 or 4 or 8 or 16
                    ? Tools.Executable("aria2c") is null ? "Off · aria2 missing" : $"aria2 · {Settings.AriaConnections} connections"
                    : "Off";
                ShowSpeed();
                speed.Click += (_, _) =>
                {
                    using var dialog = new AccelerationWindow(Settings.AriaConnections);
                    if (dialog.ShowDialog(this) == DialogResult.OK)
                        Settings = Settings with { AriaConnections = dialog.Connections };
                    ShowSpeed();
                };
                content.Controls.Add(Ui.Row(speed, state));
                break;
            case DownloadEngine.Music:
                Ui.Fill(provider, Providers, settings.Provider);
                lyrics.Checked = settings.Lyrics;
                content.Controls.AddRange([Ui.Label("Audio source"), Field(provider), lyrics,
                    Ui.Label("spotDL adds cover art and tags when available.", muted: true)]);
                break;
            case DownloadEngine.Live:
                remux.Checked = settings.RemuxRecording;
                content.Controls.AddRange([remux, Ui.Label("If remuxing fails, the original recording is kept.", muted: true)]);
                break;
            default:
                galleryRange.Text = settings.GalleryRange ?? "";
                galleryRange.PlaceholderText = "For example 1-10,15";
                galleryMetadata.Checked = settings.GalleryMetadata;
                content.Controls.AddRange([Ui.Label("Image range (optional)"), Field(galleryRange), galleryMetadata]);
                break;
        }
        error.ForeColor = Ui.Error;
        error.MaximumSize = new Size(438, 0);
        content.Controls.Add(error);
        var save = Ui.Button("Save options", primary: true);
        var cancel = Ui.Button("Cancel");
        save.Click += (_, _) => Save();
        cancel.DialogResult = DialogResult.Cancel;
        content.Controls.Add(Ui.Row(save, cancel));
        AcceptButton = save;
        CancelButton = cancel;
    }

    internal static string? ProviderValue(int index) => ProviderValues[Math.Clamp(index, 0, ProviderValues.Length - 1)];

    private void Save()
    {
        string items = playlistItems.Text.Replace(" ", "");
        string range = galleryRange.Text.Replace(" ", "");
        string codes = languages.Text.Replace(" ", "");
        if (engine == DownloadEngine.Video && playlist.Checked && !IsRange(items, ':', true))
            error.Text = "Use playlist numbers like 1,3,5:8, or 5: to start at item 5.";
        else if (engine == DownloadEngine.Video && captions.Checked && codes.Length > 0
            && codes.Split(',').Any(code => code.Length == 0 || !code.All(character => char.IsAsciiLetterOrDigit(character)
                || character is '-' or '_' or '.' or '*')))
            error.Text = "Use comma-separated language codes, such as en,es.";
        else if (engine == DownloadEngine.Gallery && !IsRange(range, '-', false))
            error.Text = "Use numbers or ranges, such as 1-10,15.";
        else
        {
            Settings = engine switch
            {
                DownloadEngine.Video => Settings with { Playlist = playlist.Checked, PlaylistItems = items.Length == 0 ? null : items,
                    Captions = captions.Checked, Languages = codes.Length == 0 ? "en.*" : codes,
                    Thumbnail = thumbnail.Checked, Cover = cover.Checked, Metadata = metadata.Checked },
                DownloadEngine.Music => Settings with { Provider = provider.SelectedIndex, Lyrics = lyrics.Checked },
                DownloadEngine.Live => Settings with { RemuxRecording = remux.Checked },
                _ => Settings with { GalleryRange = range.Length == 0 ? null : range, GalleryMetadata = galleryMetadata.Checked }
            };
            DialogResult = DialogResult.OK;
        }
    }

    private static bool IsRange(string value, char separator, bool openEnd)
    {
        if (value.Length == 0)
            return true;
        foreach (string item in value.Split(','))
        {
            string[] ends = item.Split(separator);
            if (ends.Length > 2 || !Positive(ends[0], out int first))
                return false;
            if (ends.Length == 2 && !(openEnd && ends[1].Length == 0)
                && (!Positive(ends[1], out int last) || last < first))
                return false;
        }
        return true;
    }

    private static bool Positive(string value, out int result) =>
        int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out result) && result > 0;

    private static CheckBox Check(string text) =>
        new Ui.OptionCheck { Text = text, AutoSize = true, ForeColor = Ui.Ink, Margin = new Padding(3, 3, 3, 5) };

    private static Control Field(Control field)
    {
        field.Width = 429;
        field.Margin = new Padding(3, 0, 3, 11);
        return field;
    }
}
