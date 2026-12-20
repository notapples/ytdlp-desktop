using System.Net.Http;
using System.Text.Json;

namespace YtDlpDesktop;

internal sealed class MusicTagsWindow : Form
{
    private readonly Uri? link;
    private readonly string? videoId;
    private readonly TextBox title = Field("Song title");
    private readonly TextBox artist = Field("Artist");
    private readonly TextBox albumArtist = Field("Album artist");
    private readonly TextBox album = Field("Album");
    private readonly TextBox track = Field("Track number");
    private readonly TextBox year = Field("Release year");
    private readonly TextBox genre = Field("Genre");
    private readonly ComboBox matches = Ui.Select("Music metadata matches");
    private readonly ComboBox history = Ui.Select("Saved tags history");
    private readonly Button? deleteEntry;
    private readonly Button loadSaved = Ui.Button("Load saved tags");
    private readonly Button search = Ui.Button("Search MusicBrainz");
    private readonly Button searchYouTubeMusic = Ui.Button("Look up on YouTube Music");
    private readonly Button swap = Ui.Button("Swap title and artist");
    private readonly Button apply = Ui.Button("Use match");
    private readonly Button browse = Ui.Button("Choose cover…");
    private readonly Button clear = Ui.Button("Keep existing cover");
    private readonly Button save = Ui.Button("Use these tags", primary: true);
    private readonly Button remember;
    private readonly Label status = Ui.Label("", muted: true);
    private readonly Label coverLabel = Ui.Label("Keep existing artwork", muted: true);
    private CoverChoice? cover;
    private SavedMusicTags? editing;
    private bool busy;
    private readonly CancellationTokenSource cancellation = new();
    private readonly MusicTagPresets presets = new(Path.Combine(Tools.DataDirectory, "music-tag-presets"));
    internal MusicTags? Tags { get; private set; }

    internal MusicTagsWindow(Uri? link = null)
    {
        this.link = link;
        bool manage = link is null;
        remember = Ui.Button(manage ? "Save changes" : "Save tags", primary: manage);
        videoId = link is null ? null : Tools.YouTubeVideoId(link);
        if (videoId is not null)
            cover = new CoverChoice(YouTubeVideoId: videoId);
        Ui.Style(this);
        Text = manage ? "Saved tags" : "Review music tags";
        ClientSize = new Size(688, 598);
        MinimumSize = new Size(630, 626);
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        MinimizeBox = false;
        var layout = new TableLayoutPanel { ColumnCount = 1, RowCount = 9, Dock = DockStyle.Fill, Padding = new Padding(16) };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        foreach (int height in new[] { 32, 28, 44, 44, 41, 217, 42, 42, 43 })
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
        Controls.Add(layout);
        var heading = Ui.Label(Text);
        heading.Font = new Font(Font.FontFamily, 16, FontStyle.Bold);
        layout.Controls.Add(heading, 0, 0);
        layout.Controls.Add(Ui.Label(manage ? "Choose a saved entry to edit or delete. Your audio files stay unchanged."
            : "For playlist links, tags apply to the first track.", muted: true), 0, 1);
        var savedTags = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Margin = Padding.Empty };
        savedTags.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        savedTags.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        history.Dock = DockStyle.Fill;
        history.DropDownWidth = 620;
        savedTags.Controls.Add(history, 0, 0);
        if (manage)
        {
            deleteEntry = Ui.Button("Delete…");
            deleteEntry.Click += (_, _) => DeleteSelected();
            savedTags.Controls.Add(Ui.Row(loadSaved, deleteEntry), 1, 0);
        }
        else
            savedTags.Controls.Add(loadSaved, 1, 0);
        layout.Controls.Add(savedTags, 0, 2);
        var results = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Margin = Padding.Empty };
        results.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        results.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        matches.Dock = DockStyle.Fill;
        matches.DropDownWidth = 620;
        results.Controls.Add(matches, 0, 0);
        results.Controls.Add(apply, 1, 0);
        layout.Controls.Add(results, 0, 3);
        var find = Ui.Row(searchYouTubeMusic, search, swap);
        searchYouTubeMusic.Visible = videoId is not null;
        layout.Controls.Add(find, 0, 4);
        var fields = new TableLayoutPanel { ColumnCount = 2, RowCount = 7, Dock = DockStyle.Fill, Margin = Padding.Empty };
        fields.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 126));
        fields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        TextBox[] editors = [title, artist, albumArtist, album, track, year, genre];
        for (int index = 0; index < editors.Length; index++)
        {
            fields.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
            fields.Controls.Add(Ui.Label(editors[index].AccessibleName!), 0, index);
            fields.Controls.Add(editors[index], 1, index);
        }
        layout.Controls.Add(fields, 0, 5);
        var artwork = new TableLayoutPanel { ColumnCount = 2, Dock = DockStyle.Fill, Margin = Padding.Empty };
        artwork.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        artwork.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        coverLabel.AutoSize = false;
        coverLabel.AutoEllipsis = true;
        coverLabel.Dock = DockStyle.Fill;
        coverLabel.TextAlign = ContentAlignment.MiddleLeft;
        artwork.Controls.Add(coverLabel, 0, 0);
        artwork.Controls.Add(Ui.Row(browse, clear), 1, 0);
        layout.Controls.Add(artwork, 0, 6);
        status.AutoSize = false;
        status.Dock = DockStyle.Fill;
        layout.Controls.Add(status, 0, 7);
        var skip = Ui.Button("Keep original tags");
        skip.DialogResult = DialogResult.Ignore;
        var cancel = Ui.Button("Cancel");
        cancel.DialogResult = DialogResult.Cancel;
        if (manage)
        {
            loadSaved.Text = "Edit entry";
            cancel.Text = "Close";
        }
        layout.Controls.Add(manage ? Ui.Row(remember, cancel) : Ui.Row(save, remember, skip, cancel), 0, 8);
        CancelButton = cancel;

        if (link is not null)
            Shown += async (_, _) => await LoadInitialTagsAsync(link);
        search.Click += async (_, _) => await RunLookupAsync(SearchAsync, "Searching MusicBrainz…");
        searchYouTubeMusic.Click += async (_, _) => await RunLookupAsync(SearchYouTubeMusicAsync, "Searching YouTube Music.");
        swap.Click += (_, _) =>
        {
            (title.Text, artist.Text) = (artist.Text, title.Text);
            matches.Items.Clear();
            status.Text = "Title and artist swapped. Search again or use your edited tags.";
        };
        matches.SelectedIndexChanged += (_, _) => apply.Enabled = !busy && HasMatch;
        apply.Click += async (_, _) =>
        {
            if (matches.SelectedItem is ReleaseMatch release)
            {
                await RunLookupAsync(async token =>
                {
                    var tags = await MusicLookup.ReleaseAsync(release, token);
                    token.ThrowIfCancellationRequested();
                    Fill(tags);
                    status.Text = "MusicBrainz match loaded. Review or edit any field below.";
                }, "Loading the release and track number.");
            }
            else if (matches.SelectedItem is YouTubeMusicMatch song)
            {
                await RunLookupAsync(async token =>
                {
                    var detail = await TryYouTubeMusicTrackAsync(song.VideoId, requireCatalogTags: false, token);
                    var tags = detail?.Tags.WithFallback(song.Tags) ?? song.Tags;
                    if (detail?.Tags.Cover?.YouTubeMusicArtwork is null && song.Tags.Cover?.YouTubeMusicArtwork is not null)
                        tags = tags with { Cover = song.Tags.Cover };
                    token.ThrowIfCancellationRequested();
                    Fill(tags, replace: true);
                    status.Text = "YouTube Music match loaded. Review or edit any field before downloading.";
                }, "Loading the YouTube Music match.");
            }
        };
        browse.Click += (_, _) =>
        {
            using var dialog = new OpenFileDialog { Filter = "Cover images (*.jpg;*.jpeg;*.png)|*.jpg;*.jpeg;*.png",
                CheckFileExists = true, Title = "Choose album artwork" };
            if (dialog.ShowDialog(this) != DialogResult.OK)
                return;
            cover = new CoverChoice(LocalPath: dialog.FileName);
            ShowCover();
        };
        clear.Click += (_, _) => { cover = null; ShowCover(); };
        save.Click += (_, _) => Confirm();
        remember.Click += (_, _) => SaveTags();
        history.SelectedIndexChanged += (_, _) => UpdateHistoryActions();
        loadSaved.Click += (_, _) =>
        {
            if (history.SelectedItem is SavedMusicTags item)
            {
                if (manage)
                    editing = item;
                LoadSavedTags(item.Tags);
                SetBusy(false);
            }
        };
        FormClosing += (_, _) => cancellation.Cancel();
        Disposed += (_, _) => cancellation.Dispose();
        ShowCover();
        RefreshHistory();
        SetBusy(false);
    }

    private async Task LoadInitialTagsAsync(Uri sourceLink)
    {
        if (presets.Load(sourceLink) is MusicTags saved)
        {
            LoadSavedTags(saved);
            return;
        }

        await RunLookupAsync(async token =>
        {
            MusicTags? source = null;
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(token))
            {
                timeout.CancelAfter(TimeSpan.FromSeconds(20));
                try { source = await Tools.ReadMusicSourceAsync(sourceLink, timeout.Token); }
                catch (Exception error) when (videoId is not null && !token.IsCancellationRequested
                    && error is IOException or JsonException or OperationCanceledException) { }
            }
            token.ThrowIfCancellationRequested();
            if (source is not null)
                Fill(source);

            var catalog = videoId is null ? null
                : await TryYouTubeMusicTrackAsync(videoId, requireCatalogTags: true, token);
            if (catalog is not null)
            {
                source = catalog.Tags;
                Fill(source, replace: true);
                status.Text = "YouTube Music matched this video. Review the tags below.";
                if (source.AlbumArtist.Length > 0 && source.Track.Length > 0
                    && source.Year.Length > 0 && source.Genre.Length > 0)
                    return;
            }

            if (source is null)
            {
                status.Text = "Enter the title and artist, then try Look up on YouTube Music.";
                return;
            }
            try
            {
                await SearchAsync(token);
                var exact = matches.Items.OfType<ReleaseMatch>().Where(match =>
                    string.Equals(match.RecordingTitle, source.Title, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(match.RecordingArtist, source.Artist, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(match.Album, source.Album, StringComparison.OrdinalIgnoreCase)
                    && (source.Year.Length == 0 || match.Year.Length == 0 || match.Year == source.Year)).Take(2).ToArray();
                if (source.Artist.Length > 0 && source.Album.Length > 0 && exact.Length == 1)
                {
                    matches.SelectedItem = exact[0];
                    var tags = await MusicLookup.ReleaseAsync(exact[0], token);
                    token.ThrowIfCancellationRequested();
                    Fill(catalog is null ? tags : source.WithFallback(tags));
                    status.Text = "MusicBrainz matched the title, artist and album. Review the tags below.";
                }
                if (catalog is not null)
                    status.Text = "YouTube Music matched this video. Review the tags below.";
            }
            catch (Exception error) when (catalog is not null && !token.IsCancellationRequested
                && error is HttpRequestException or JsonException or IOException or OperationCanceledException)
            {
                status.Text = "YouTube Music matched this video. MusicBrainz could not fill in additional tags.";
            }
        }, "Reading track details.");
    }

    private static async Task<YouTubeMusicMatch?> TryYouTubeMusicTrackAsync(string id, bool requireCatalogTags, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(12));
        try { return await MusicLookup.YouTubeMusicTrackAsync(id, requireCatalogTags, timeout.Token); }
        catch (Exception error) when (!token.IsCancellationRequested
            && error is IOException or JsonException or OperationCanceledException)
        { return null; }
    }

    private async Task SearchYouTubeMusicAsync(CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(title.Text))
        {
            status.Text = "Enter a song title. An artist name helps narrow the search.";
            return;
        }
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        matches.Items.Clear();
        var results = await MusicLookup.SearchYouTubeMusicAsync(title.Text.Trim(), artist.Text.Trim(), timeout.Token);
        token.ThrowIfCancellationRequested();
        matches.Items.AddRange(results);
        matches.SelectedIndex = results.Length > 0 ? 0 : -1;
        status.Text = results.Length > 0 ? "Choose the right song and click Use match."
            : "No YouTube Music matches found. Try a different title or artist.";
    }

    private async Task SearchAsync(CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(title.Text))
        {
            status.Text = "Enter a song title. An artist name helps narrow the search.";
            return;
        }
        matches.Items.Clear();
        var results = await MusicLookup.SearchAsync(title.Text.Trim(), artist.Text.Trim(), token);
        token.ThrowIfCancellationRequested();
        matches.Items.AddRange(results.ToArray());
        matches.SelectedIndex = results.Count > 0 ? 0 : -1;
        status.Text = results.Count > 0
            ? "Choose the right recording and release, then select Use match."
            : "No matches found. Try editing the title or artist, or enter the tags yourself.";
    }

    private async Task RunLookupAsync(Func<CancellationToken, Task> lookup, string progress)
    {
        if (busy)
            return;
        SetBusy(true);
        status.Text = progress;
        var token = cancellation.Token;
        try { await lookup(token); }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception error) when (error is HttpRequestException or JsonException or IOException
            or UnauthorizedAccessException or System.ComponentModel.Win32Exception or OperationCanceledException)
        {
            if (!IsDisposed && !token.IsCancellationRequested)
                status.Text = error is IOException ? error.Message : "Lookup unavailable. You can search again or edit the fields manually.";
        }
        finally
        {
            if (!IsDisposed && !token.IsCancellationRequested)
                SetBusy(false);
        }
    }

    private void SetBusy(bool value)
    {
        busy = value;
        bool canEdit = !value && (link is not null || editing is not null);
        search.Enabled = swap.Enabled = save.Enabled = remember.Enabled = matches.Enabled = browse.Enabled = canEdit;
        searchYouTubeMusic.Enabled = canEdit && videoId is not null;
        history.Enabled = !value && history.Items.Count > 1;
        UpdateHistoryActions();
        foreach (var editor in new[] { title, artist, albumArtist, album, track, year, genre })
            editor.ReadOnly = !canEdit;
        apply.Enabled = canEdit && HasMatch;
        clear.Enabled = canEdit && cover is not null;
    }

    private bool HasMatch => matches.SelectedItem is ReleaseMatch or YouTubeMusicMatch;

    private void Fill(MusicTags tags, bool replace = false)
    {
        void FillField(TextBox field, string value)
        {
            if (replace || value.Length > 0)
                field.Text = value[..Math.Min(value.Length, field.MaxLength)];
        }
        FillField(title, tags.Title);
        FillField(artist, tags.Artist);
        FillField(albumArtist, tags.AlbumArtist);
        FillField(album, tags.Album);
        FillField(track, tags.Track);
        FillField(year, tags.Year);
        FillField(genre, tags.Genre);
        if (replace)
            cover = tags.Cover;
        else if (tags.Cover is not null)
            cover = tags.Cover with { YouTubeVideoId = tags.Cover.YouTubeVideoId ?? (link is null ? cover?.YouTubeVideoId : videoId) };
        ShowCover();
    }

    private void LoadSavedTags(MusicTags tags)
    {
        Fill(tags, replace: true);
        matches.Items.Clear();
        if (link is null)
        {
            status.Text = "Editing saved entry.";
        }
        else if (cover?.LocalPath is string path && !File.Exists(path))
        {
            cover = videoId is string id ? new CoverChoice(YouTubeVideoId: id) : null;
            status.Text = "Saved tags loaded. The saved cover file is missing. You can choose another.";
        }
        else
        {
            status.Text = "Saved tags loaded. Review them or select Use these tags.";
        }
        ShowCover();
    }

    private void UpdateHistoryActions()
    {
        loadSaved.Enabled = !busy && history.SelectedItem is SavedMusicTags;
        if (deleteEntry is not null)
            deleteEntry.Enabled = loadSaved.Enabled;
    }

    private void DeleteSelected()
    {
        if (busy || history.SelectedItem is not SavedMusicTags entry)
            return;
        bool current = editing?.FileName == entry.FileName;
        string warning = current ? "\nUnsaved edits to this entry will also be lost." : "";
        if (MessageBox.Show(this, $"Delete saved tags for “{entry}”?{warning}\n\nAudio and image files will be kept.",
            "Delete saved tags", MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
            MessageBoxDefaultButton.Button2) != DialogResult.Yes)
            return;
        try
        {
            presets.Delete(entry);
            if (current)
            {
                editing = null;
                foreach (var field in new[] { title, artist, albumArtist, album, track, year, genre })
                    field.Clear();
                matches.Items.Clear();
                cover = null;
                ShowCover();
            }
            RefreshHistory();
            SetBusy(false);
            status.Text = editing is null ? "Saved entry deleted." : $"Entry deleted. Still editing {editing}.";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
            status.Text = "Could not delete this entry. Check folder permissions and try again.";
        }
    }

    private void RefreshHistory()
    {
        SavedMusicTags[] entries = presets.History();
        int selected = editing is null ? 0 : Array.FindIndex(entries, entry => entry.FileName == editing.FileName) + 1;
        Ui.Fill(history, [entries.Length == 0 ? "No saved tags yet" : "Choose from saved tags",
            .. entries], selected);
        history.Enabled = !busy && entries.Length > 0;
    }

    private void ShowCover()
    {
        coverLabel.Text = cover?.LocalPath is string path ? $"Cover: {Path.GetFileName(path)}"
            : cover?.YouTubeMusicArtwork is not null ? "Cover: YouTube Music artwork"
            : cover is { Release: not null } or { ReleaseGroup: not null }
                ? cover.YouTubeVideoId is null ? "Cover: Cover Art Archive" : "Cover: Cover Art Archive or video thumbnail"
            : cover?.YouTubeVideoId is string id
                ? id == videoId ? "Cover: YouTube video thumbnail" : "Cover: Saved video thumbnail"
                : "Keep existing artwork";
        clear.Enabled = !busy && cover is not null;
    }

    private void Confirm()
    {
        if (ReadTags() is not MusicTags tags)
            return;
        Tags = tags;
        DialogResult = DialogResult.OK;
    }

    private void SaveTags()
    {
        if (ReadTags() is not MusicTags tags)
            return;
        try
        {
            if (link is not null)
                presets.Save(link, tags);
            else if (editing is SavedMusicTags entry)
                presets.Update(entry, tags);
            RefreshHistory();
            status.Text = link is null ? "Changes saved." : "Tags saved. You can load them for any link.";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            status.Text = "Could not save your tags on this PC.";
        }
    }

    private MusicTags? ReadTags()
    {
        string releaseYear = year.Text.Trim();
        if (releaseYear.Length > 0 && (releaseYear.Length != 4 || !releaseYear.All(char.IsAsciiDigit) || releaseYear == "0000"))
        {
            status.Text = "Enter a four-digit release year or leave it blank.";
            year.Focus();
            return null;
        }
        return new MusicTags(title.Text.Trim(), artist.Text.Trim(), albumArtist.Text.Trim(), album.Text.Trim(),
            track.Text.Trim(), releaseYear, genre.Text.Trim(), cover);
    }

    private static TextBox Field(string name)
    {
        var box = Ui.Input(name);
        box.Dock = DockStyle.Fill;
        box.MaxLength = name is "Track number" or "Release year" ? 24 : 400;
        return box;
    }

}
