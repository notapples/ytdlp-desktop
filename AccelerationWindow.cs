namespace YtDlpDesktop;

internal sealed class AccelerationWindow : Form
{
    private static readonly int[] Counts = [0, 2, 4, 8, 16];
    internal int Connections { get; private set; }

    internal AccelerationWindow(int current)
    {
        Ui.Style(this);
        Text = "Download acceleration";
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = MaximizeBox = MinimizeBox = false;
        var panel = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(18) };
        Controls.Add(panel);
        var title = Ui.Label("Parallel downloads with aria2");
        title.Font = new Font(Font.FontFamily, 14, FontStyle.Bold);
        panel.Controls.Add(title);
        var guide = Ui.Label("Try 4 connections if large files download slowly. Leave this off if\n" +
            "downloads already use your bandwidth or a site limits connections.\n\n" +
            "aria2 splits supported files into parts. Streaming formats use yt-dlp.\n" +
            "Extra connections can slow some servers down.", muted: true);
        guide.Margin = new Padding(3, 10, 3, 14);
        panel.Controls.Add(guide);
        var mode = Ui.Select("Connections per file");
        mode.Width = 245;
        Ui.Fill(mode, ["Off", "2 connections", "4 connections", "8 connections", "16 connections"],
            Math.Max(0, Array.IndexOf(Counts, current)));
        panel.Controls.Add(mode);
        var status = Ui.Label("", muted: true);
        status.Margin = new Padding(3, 10, 3, 12);
        panel.Controls.Add(status);
        var apply = Ui.Button("Apply", primary: true);
        var cancel = Ui.Button("Cancel");
        cancel.DialogResult = DialogResult.Cancel;
        panel.Controls.Add(Ui.Row(apply, cancel));
        AcceptButton = apply;
        CancelButton = cancel;
        void RefreshMode()
        {
            bool missing = Tools.Executable("aria2c") is null;
            status.Text = missing ? "Optional · aria2 is not installed." : "aria2 is installed.";
            apply.Text = missing && mode.SelectedIndex > 0 ? "Install aria2 and apply" : "Apply";
        }
        RefreshMode();
        mode.SelectedIndexChanged += (_, _) => RefreshMode();
        CancellationTokenSource? pending = null;
        FormClosing += (_, e) =>
        {
            if (pending is null) return;
            e.Cancel = true;
            pending.Cancel();
        };
        apply.Click += async (_, _) =>
        {
            int count = Counts[mode.SelectedIndex];
            if (count > 0 && Tools.Executable("aria2c") is null)
            {
                using var cts = new CancellationTokenSource();
                pending = cts;
                apply.Enabled = mode.Enabled = false;
                status.Text = "Downloading and verifying aria2…";
                try
                {
                    await ToolInstaller.InstallAsync(ToolInstaller.Aria, cts.Token);
                    cts.Token.ThrowIfCancellationRequested();
                }
                catch (OperationCanceledException) { status.Text = "Installation cancelled."; return; }
                catch (Exception ex)
                {
                    status.Text = "Setup failed. You can also use Settings → Tool paths.";
                    MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                finally { pending = null; apply.Enabled = mode.Enabled = true; }
            }
            Connections = count;
            DialogResult = DialogResult.OK;
        };
    }
}
