namespace YtDlpDesktop;

internal sealed class ToolPathsWindow : Form
{
    internal ToolPathsWindow()
    {
        Ui.Style(this);
        Text = "Tool paths";
        ClientSize = new Size(716, 368);
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        ShowInTaskbar = false;
        MinimizeBox = MaximizeBox = false;
        Tools.RefreshDiscovery();
        var table = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(16), ColumnCount = 4, RowCount = 9 };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 88));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var heading = Ui.Label("Installed executables");
        heading.Font = new Font(Font.FontFamily, 15, FontStyle.Bold);
        table.Controls.Add(heading, 0, 0);
        table.SetColumnSpan(heading, 4);
        var help = Ui.Label("Browse to an existing .exe, or select Auto to look on PATH.", muted: true);
        table.Controls.Add(help, 0, 1);
        table.SetColumnSpan(help, 4);
        table.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
        table.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));
        for (int index = 0; index < Tools.ToolNames.Length; index++)
        {
            table.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
            AddTool(table, index + 2, Tools.ToolNames[index]);
        }
        var done = Ui.Button("Done", primary: true);
        done.Anchor = AnchorStyles.Right;
        done.DialogResult = DialogResult.OK;
        table.Controls.Add(done, 3, 8);
        AcceptButton = CancelButton = done;
        Controls.Add(table);
    }

    private void AddTool(TableLayoutPanel table, int row, string name)
    {
        var label = Ui.Label(name);
        var path = Ui.Input($"{name} executable path");
        path.ReadOnly = true;
        path.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        var browse = Ui.Button("Browse…");
        var reset = Ui.Button("Auto");
        browse.AccessibleName = $"Browse for {name}";
        reset.AccessibleName = $"Automatically find {name}";
        table.Controls.Add(label, 0, row);
        table.Controls.Add(path, 1, row);
        table.Controls.Add(browse, 2, row);
        table.Controls.Add(reset, 3, row);

        void Update()
        {
            string? current = Tools.Executable(name);
            path.Text = current ?? "Not found";
            path.ForeColor = current is null ? Ui.Error : Ui.Ink;
            reset.Enabled = Tools.IsLinked(name);
        }

        browse.Click += (_, _) =>
        {
            bool companion = Tools.CompanionNames.Contains(name, StringComparer.OrdinalIgnoreCase);
            string filename = name.ToLowerInvariant() + ".exe";
            using var picker = new OpenFileDialog { Title = $"Select the {name} executable", CheckFileExists = true,
                Filter = companion ? $"{filename}|{filename}" : "Windows executables (*.exe)|*.exe" };
            if (picker.ShowDialog(this) != DialogResult.OK)
                return;
            if (companion && !Path.GetFileName(picker.FileName).Equals(filename, StringComparison.OrdinalIgnoreCase))
            {
                MessageBox.Show(this, $"Choose a file named {filename}.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            Tools.Link(name, picker.FileName);
            Update();
        };
        reset.Click += (_, _) =>
        {
            Tools.Unlink(name);
            Tools.RefreshDiscovery();
            Update();
        };
        Update();
    }
}
