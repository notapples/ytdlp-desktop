namespace YtDlpDesktop;

internal sealed record ClipRange(int Start, int End)
{
    internal string Suffix => $"-clip-{Start}-{End}";
    internal string Label => $"{Clock(Start)}–{Clock(End)}";

    private static string Clock(int seconds) => seconds >= 3600
        ? $"{seconds / 3600}:{seconds / 60 % 60:00}:{seconds % 60:00}"
        : $"{seconds / 60}:{seconds % 60:00}";

    internal static ClipRange? Parse(string start, string end)
    {
        static int? Seconds(string input)
        {
            var fields = input.Trim().Split(':');
            if (fields.Length > 3) return null;
            long total = 0;
            for (int i = 0; i < fields.Length; i++)
            {
                var part = fields[i];
                if (!part.All(char.IsAsciiDigit) || !int.TryParse(part, out int value)
                    || i > 0 && (value >= 60 || part.Length > 2)) return null;
                total = total * 60 + value;
                if (total > int.MaxValue) return null;
            }
            return (int)total;
        }
        return Seconds(start) is int from && Seconds(end) is int to && from < to
            ? new ClipRange(from, to) : null;
    }

    internal sealed class Editor : Form
    {
        internal ClipRange? Selection { get; private set; }

        internal Editor(ClipRange? current)
        {
            Ui.Style(this);
            Text = "Download a clip";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            var start = Ui.Input("Start time");
            var end = Ui.Input("End time");
            start.Text = Clock(current?.Start ?? 0);
            end.Text = Clock(current?.End ?? 60);
            start.Width = end.Width = 164;
            var grid = new TableLayoutPanel { AutoSize = true, ColumnCount = 2, Padding = new Padding(18) };
            void Wide(Control item, int row)
            {
                item.Margin = new Padding(3, 8, 3, 6);
                grid.Controls.Add(item, 0, row);
                grid.SetColumnSpan(item, 2);
            }
            Wide(Ui.Label("Enter seconds, M:SS or H:MM:SS."), 0);
            grid.Controls.Add(Ui.Label("Start"), 0, 1);
            grid.Controls.Add(Ui.Label("End"), 1, 1);
            grid.Controls.Add(start, 0, 2);
            grid.Controls.Add(end, 1, 2);
            Wide(Ui.Label("Applies to the next batch of yt-dlp links.\nClips skip SponsorBlock and subtitle files.", true), 3);
            var warning = Ui.Label("Enter valid times with end after start.");
            warning.ForeColor = Ui.Error;
            warning.Visible = false;
            Wide(warning, 4);
            var full = Ui.Button("Full length");
            var cancel = Ui.Button("Cancel");
            var use = Ui.Button("Use clip", primary: true);
            full.DialogResult = DialogResult.OK;
            cancel.DialogResult = DialogResult.Cancel;
            use.Click += (_, _) =>
            {
                Selection = Parse(start.Text, end.Text);
                if (Selection is null) warning.Visible = true;
                else DialogResult = DialogResult.OK;
            };
            Wide(Ui.Row(full, cancel, use), 5);
            Controls.Add(grid);
            AcceptButton = use;
            CancelButton = cancel;
        }
    }
}
