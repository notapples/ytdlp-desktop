namespace YtDlpDesktop;

internal sealed record ReleaseHistory(Version Version, string Notes)
{
    public override string ToString() => $"Version {Version}";

    internal static ReleaseHistory[] Read()
    {
        using var stream = typeof(ReleaseHistory).Assembly.GetManifestResourceStream("ReleaseNotes.md");
        if (stream is null) return [];
        using var reader = new StreamReader(stream);
        var entries = new List<ReleaseHistory>();
        Version? version = null;
        var lines = new List<string>();
        void Finish()
        {
            if (version is not null && lines.Count > 0)
                entries.Add(new(version, string.Join(Environment.NewLine + Environment.NewLine, lines)));
            lines.Clear();
        }
        while (reader.ReadLine() is string line)
        {
            if (line.StartsWith("## ", StringComparison.Ordinal))
            {
                Finish();
                Version.TryParse(line[3..].Trim(), out version);
            }
            else if (line.StartsWith("- ", StringComparison.Ordinal))
                lines.Add("•  " + line[2..].Replace("**", ""));
        }
        Finish();
        return entries.OrderByDescending(entry => entry.Version).ToArray();
    }

    // Older builds saved settings but had no version marker. Record fresh installs
    // silently, and never lower the marker if a second, older copy is launched.
    internal static bool RecordLaunch(string folder, Version current, bool existingProfile, bool restarted)
    {
        try
        {
            Directory.CreateDirectory(folder);
            using var file = new FileStream(Path.Combine(folder, "last-version"), FileMode.OpenOrCreate,
                FileAccess.ReadWrite, FileShare.None);
            using var reader = new StreamReader(file, leaveOpen: true);
            bool known = Version.TryParse(reader.ReadLine(), out var previous);
            var installed = new Version(current.ToString(3));
            if (known && previous >= installed) return false;
            file.Position = 0;
            file.SetLength(0);
            using var writer = new StreamWriter(file);
            writer.Write(installed.ToString());
            return known || existingProfile || restarted;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // A locked or read-only profile must not block startup.
            return restarted;
        }
    }
}

internal sealed class HistoryWindow : Form
{
    internal static void Open(IWin32Window owner, bool updated = false)
    {
        using var window = new HistoryWindow(updated);
        window.ShowDialog(owner);
    }

    internal HistoryWindow(bool updated)
    {
        Ui.Style(this);
        string current = AppUpdate.Current.ToString(3);
        Text = updated ? $"What’s new in yt-dlp Desktop {current}" : "Update history";
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = MinimizeBox = false;
        ClientSize = new Size(560, 405);
        MinimumSize = new Size(445, 330);
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5,
            Padding = new Padding(20) };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (int i = 0; i < 5; i++)
            layout.RowStyles.Add(i == 3 ? new RowStyle(SizeType.Percent, 100) : new RowStyle(SizeType.AutoSize));

        var heading = Ui.Label(updated ? "What’s new" : "Update history");
        heading.Font = new Font(Font.FontFamily, 17, FontStyle.Bold);
        var subtitle = Ui.Label(updated ? $"Updated to version {current}" : $"Installed version {current}", muted: true);
        var picker = Ui.Select("Release version");
        picker.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        picker.Margin = new Padding(3, 16, 3, 10);
        var notes = Ui.Input("Changes in this version", multiline: true);
        notes.Dock = DockStyle.Fill;
        notes.ReadOnly = true;
        notes.WordWrap = true;
        notes.Font = new Font(Font.FontFamily, 11);
        notes.Text = "No release notes are available for this version.";
        picker.SelectedIndexChanged += (_, _) =>
        {
            if (picker.SelectedItem is not ReleaseHistory selected) return;
            notes.Text = selected.Notes;
            notes.Select(0, 0);
            notes.ScrollToCaret();
        };
        var entries = ReleaseHistory.Read();
        picker.Items.AddRange(entries);
        picker.SelectedIndex = Array.FindIndex(entries, entry => entry.Version.ToString() == current);
        var done = Ui.Button(updated ? "Got it" : "Close", primary: true);
        done.Anchor = AnchorStyles.Right;
        done.Margin = new Padding(3, 12, 3, 0);
        done.DialogResult = DialogResult.OK;
        AcceptButton = CancelButton = done;
        layout.Controls.Add(heading, 0, 0);
        layout.Controls.Add(subtitle, 0, 1);
        layout.Controls.Add(picker, 0, 2);
        layout.Controls.Add(notes, 0, 3);
        layout.Controls.Add(done, 0, 4);
        Controls.Add(layout);
    }
}
