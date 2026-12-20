namespace YtDlpDesktop;

internal sealed class SponsorBlockWindow : Form
{
    private readonly ProfilePanel video;
    private readonly ProfilePanel audio;
    internal DesktopSettings Settings { get; private set; }

    internal SponsorBlockWindow(DesktopSettings settings)
    {
        Settings = settings;
        Ui.Style(this);
        Text = "SponsorBlock";
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        ShowInTaskbar = MinimizeBox = MaximizeBox = false;
        var body = new FlowLayoutPanel
        {
            AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(18)
        };
        Controls.Add(body);
        var title = Ui.Label("YouTube segments");
        title.Font = new Font(Font.FontFamily, 15, FontStyle.Bold);
        body.Controls.Add(title);
        var intro = Ui.Label("Mark chapters to keep the full file, or cut selected sections from the download.\n" +
            "Chapter support varies by format and player. Both modes require FFmpeg.", muted: true);
        intro.Margin = new Padding(3, 6, 3, 10);
        body.Controls.Add(intro);
        video = new ProfilePanel("Video", settings.VideoSegments ?? new(SegmentMode.Off, SegmentKind.Sponsor));
        audio = new ProfilePanel("Audio only", settings.AudioSegments ?? new(SegmentMode.Off, SegmentKind.NonMusic));
        body.Controls.Add(Ui.Row(video, audio));
        var note = Ui.Label("When enabled, yt-dlp checks SponsorBlock online for community timestamps.\n" +
            "If no matching segments are found, the full download is kept.", muted: true);
        note.Margin = new Padding(3, 10, 3, 6);
        body.Controls.Add(note);
        var error = Ui.Label("");
        error.ForeColor = Ui.Error;
        body.Controls.Add(error);
        var apply = Ui.Button("Apply", primary: true);
        var cancel = Ui.Button("Cancel");
        cancel.DialogResult = DialogResult.Cancel;
        body.Controls.Add(Ui.Row(apply, cancel));
        AcceptButton = apply;
        CancelButton = cancel;
        apply.Click += (_, _) =>
        {
            var v = video.Read();
            var a = audio.Read();
            if (v.Mode != SegmentMode.Off && v.Kinds == SegmentKind.None)
                error.Text = "Select a video category or choose Off.";
            else if (a.Mode != SegmentMode.Off && a.Kinds == SegmentKind.None)
                error.Text = "Select an audio category or choose Off.";
            else
            {
                Settings = settings with { VideoSegments = v, AudioSegments = a };
                DialogResult = DialogResult.OK;
            }
        };
    }

    private sealed class ProfilePanel : FlowLayoutPanel
    {
        private readonly ComboBox mode;
        private readonly Dictionary<SegmentKind, CheckBox> choices = new();

        internal ProfilePanel(string name, SegmentProfile profile)
        {
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            BackColor = Ui.Surface;
            FlowDirection = FlowDirection.TopDown;
            WrapContents = false;
            Padding = new Padding(10);
            var heading = Ui.Label(name);
            heading.ForeColor = Ui.Mint;
            Controls.Add(heading);
            mode = Ui.Select(name + " SponsorBlock mode");
            mode.Width = 255;
            mode.Margin = new Padding(3, 5, 3, 8);
            Ui.Fill(mode, ["Off", "Mark chapters", "Remove segments"],
                Enum.IsDefined(profile.Mode) ? (int)profile.Mode : 0);
            Controls.Add(mode);
            foreach (var (kind, _, label) in SegmentProfile.Categories)
            {
                var box = new Ui.OptionCheck { Text = label, AutoSize = true, BackColor = Ui.Surface,
                    AccessibleName = name + " · " + label, Checked = profile.Kinds.HasFlag(kind),
                    Enabled = mode.SelectedIndex > 0 };
                choices.Add(kind, box);
                Controls.Add(box);
            }
            mode.SelectedIndexChanged += (_, _) =>
            {
                foreach (var box in choices.Values)
                    box.Enabled = mode.SelectedIndex > 0;
            };
        }

        internal SegmentProfile Read()
        {
            var selected = SegmentKind.None;
            foreach (var (kind, box) in choices)
                if (box.Checked)
                    selected |= kind;
            return new((SegmentMode)mode.SelectedIndex, selected);
        }
    }
}
