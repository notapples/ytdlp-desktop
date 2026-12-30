using System.Text.Json;
using System.Text.RegularExpressions;

namespace YtDlpDesktop;

internal static class SpotifyCatalog
{
    internal static string Canonical(string input, string kind)
    {
        var match = Regex.Match(input.Trim(),
            @"^https://open\.spotify\.com/(?:intl-[a-zA-Z-]+/)?(artist|track)/([a-zA-Z0-9]{22})/?(?:[?#].*)?$");
        if (!match.Success || match.Groups[1].Value != kind)
            throw new InvalidDataException($"Expected one https://open.spotify.com/{kind}/… link.");
        return $"https://open.spotify.com/{kind}/{match.Groups[2].Value}";
    }

    internal sealed record Track(string Name, string Album, string Link);

    internal static Track[] Parse(string json)
    {
        using var data = JsonDocument.Parse(json);
        var tracks = new Dictionary<string, Track>(StringComparer.Ordinal);
        foreach (var song in data.RootElement.EnumerateArray())
        {
            string Read(string key) => song.TryGetProperty(key, out var value) ? value.GetString() ?? "" : "";
            string link = Canonical(Read("url"), "track");
            tracks.TryAdd(link, new Track(Read("name"), Read("album_name"), link));
        }
        if (tracks.Count == 0)
            throw new InvalidDataException("spotDL returned no tracks. Check the artist link and spotDL version.");
        return tracks.Values.ToArray();
    }

    private static async Task<Track[]> Fetch(string artist, CancellationToken token)
    {
        var temp = Directory.CreateTempSubdirectory("spotify-");
        try
        {
            var start = Tools.CreateEngineProcess(DownloadEngine.Music, temp.FullName);
            foreach (string arg in new[] { "save", artist, "--save-file", "catalog.spotdl", "--lyrics" })
                start.ArgumentList.Add(arg);
            int limited = 0;
            int code = await Tools.RunAsync(start, line =>
            {
                if (line.Contains("429") || line.Contains("rate limit", StringComparison.OrdinalIgnoreCase))
                    Interlocked.Exchange(ref limited, 1);
            }, token);
            token.ThrowIfCancellationRequested();
            string path = Path.Combine(temp.FullName, "catalog.spotdl");
            if (code != 0 || !File.Exists(path))
                throw new InvalidDataException(limited != 0 ? "Spotify rate limit reached. Try again later."
                    : $"spotDL could not load this artist (exit {code}). Check your connection and spotDL version.");
            return Parse(await File.ReadAllTextAsync(path, token));
        }
        finally
        {
            try { temp.Delete(true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    internal static void Preview(Form owner, string input)
    {
        string artist;
        try { artist = Canonical(input, "artist"); }
        catch (InvalidDataException error)
        {
            MessageBox.Show(owner, error.Message, "Preview discography");
            return;
        }
        using var dialog = new Form { Text = "Spotify discography", StartPosition = FormStartPosition.CenterParent,
            ClientSize = new Size(820, 490), MinimumSize = new Size(610, 340), Padding = new Padding(16) };
        Ui.Style(dialog);
        var status = Ui.Label("Loading tracks from spotDL…");
        var list = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true,
            BackColor = Ui.Field, ForeColor = Ui.Ink, BorderStyle = BorderStyle.None };
        list.Columns.Add("Track", 240);
        list.Columns.Add("Album", 200);
        list.Columns.Add("Spotify link", 450);
        var copy = Ui.Button("Copy all links", true);
        var export = Ui.Button("Export TXT…");
        var close = Ui.Button("Cancel");
        copy.Enabled = export.Enabled = false;
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3 };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.Controls.Add(status, 0, 0);
        layout.Controls.Add(list, 0, 1);
        layout.Controls.Add(Ui.Row(copy, export, close), 0, 2);
        dialog.Controls.Add(layout);
        using var cancel = new CancellationTokenSource(TimeSpan.FromMinutes(5));
        var token = cancel.Token;
        bool closing = false;
        dialog.FormClosing += (_, _) => { closing = true; cancel.Cancel(); };
        close.Click += (_, _) => dialog.Close();
        string links = "";
        copy.Click += (_, _) =>
        {
            try { Clipboard.SetText(links); status.Text = $"Copied {list.Items.Count} links."; }
            catch (System.Runtime.InteropServices.ExternalException) { status.Text = "Clipboard busy. Try again."; }
        };
        export.Click += (_, _) =>
        {
            using var file = new SaveFileDialog { Filter = "Text files (*.txt)|*.txt", FileName = "spotify-tracks.txt" };
            if (file.ShowDialog(dialog) != DialogResult.OK) return;
            try { File.WriteAllText(file.FileName, links); status.Text = $"Saved {list.Items.Count} links."; }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { status.Text = error.Message; }
        };
        dialog.Shown += async (_, _) =>
        {
            try
            {
                var tracks = await Fetch(artist, token);
                if (closing) return;
                links = string.Join(Environment.NewLine, tracks.Select(t => t.Link)) + Environment.NewLine;
                list.Items.AddRange(tracks.Select(t => new ListViewItem(new[] { t.Name, t.Album, t.Link })).ToArray());
                status.Text = $"{tracks.Length} unique tracks from spotDL. Guest appearances may be missing.";
                copy.Enabled = export.Enabled = true;
            }
            catch (Exception error)
            {
                if (!closing) status.Text = token.IsCancellationRequested ? "Lookup timed out. Try again later." : error.Message;
            }
            finally { if (!closing) close.Text = "Close"; }
        };
        dialog.ShowDialog(owner);
    }
}
