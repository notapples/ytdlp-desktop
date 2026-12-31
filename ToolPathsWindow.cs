namespace YtDlpDesktop;

internal sealed class ToolPathsWindow : Form
{
    private readonly CancellationTokenSource lifetime = new();

    internal ToolPathsWindow()
    {
        Ui.Style(this);
        Text = "Tool paths";
        ClientSize = new Size(1020, 680);
        StartPosition = FormStartPosition.CenterParent;
        MinimumSize = new Size(640, 400);
        ShowInTaskbar = false;
        MinimizeBox = false;
        Tools.RefreshDiscovery();
        var table = new TableLayoutPanel { Dock = DockStyle.Fill, AutoScroll = true, Padding = new Padding(16), ColumnCount = 6,
            RowCount = Tools.ToolNames.Length + 4 };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var heading = Ui.Label("Installed executables");
        heading.Font = new Font(Font.FontFamily, 15, FontStyle.Bold);
        table.Controls.Add(heading, 0, 0);
        table.SetColumnSpan(heading, 6);
        var help = Ui.Label("Auto finds tools again. Disable stops this app using a tool. Delete removes only an app-installed executable.", muted: true);
        table.Controls.Add(help, 0, 1);
        table.SetColumnSpan(help, 6);
        table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        help.Margin = new Padding(3, 6, 3, 12);
        var version = Ui.Label("", muted: true);
        for (int index = 0; index < Tools.ToolNames.Length; index++)
        {
            table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            AddTool(table, index + 2, Tools.ToolNames[index], version);
        }
        int footer = Tools.ToolNames.Length + 2;
        table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        version.Margin = new Padding(3, 10, 3, 6);
        table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        table.Controls.Add(version, 0, footer);
        table.SetColumnSpan(version, 6);
        var done = Ui.Button("Done", primary: true);
        done.Anchor = AnchorStyles.Right;
        done.DialogResult = DialogResult.OK;
        table.Controls.Add(done, 5, footer + 1);
        AcceptButton = CancelButton = done;
        Controls.Add(table);
        Shown += async (_, _) => await UpdateVersionAsync(version);
        FormClosed += (_, _) => lifetime.Cancel();
        Disposed += (_, _) => lifetime.Dispose();
    }

    private void AddTool(TableLayoutPanel table, int row, string name, Label version)
    {
        var label = Ui.Label(name);
        var path = Ui.Input($"{name} executable path");
        path.ReadOnly = true;
        path.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        var browse = Ui.Button("Browse…");
        var reset = Ui.Button("Auto");
        var toggle = Ui.Button("Disable");
        var delete = Ui.Button("Delete…");
        toggle.Anchor = delete.Anchor = AnchorStyles.Left;
        delete.AccessibleName = $"Delete app-installed {name}";
        table.Controls.Add(toggle, 4, row);
        table.Controls.Add(delete, 5, row);
        label.Margin = new Padding(3, 0, 14, 0);
        browse.Anchor = reset.Anchor = AnchorStyles.Left;
        browse.Margin = reset.Margin = new Padding(4, 6, 4, 6);
        browse.AccessibleName = $"Browse for {name}";
        reset.AccessibleName = $"Automatically find {name}";
        table.Controls.Add(label, 0, row);
        table.Controls.Add(path, 1, row);
        table.Controls.Add(browse, 2, row);
        table.Controls.Add(reset, 3, row);

        void Update()
        {
            string? current = Tools.FindInstalled(name);
            bool disabled = Tools.IsDisabled(name);
            toggle.Text = disabled ? "Enable" : "Disable";
            toggle.AccessibleName = $"{toggle.Text} {name}";
            toggle.Enabled = disabled || current is not null;
            delete.Enabled = ToolInstaller.ManagedFile(name) is not null;
            path.Text = (disabled ? "Disabled · " : "") + (current ?? "Not found");
            path.ForeColor = current is null ? Ui.Error : Ui.Ink;
            reset.Enabled = Tools.IsLinked(name);
        }

        toggle.Click += async (_, _) =>
        {
            if (Tools.IsDisabled(name)) Tools.Enable(name);
            else Tools.Disable(name);
            Update();
            if (name == "Streamlink") await UpdateVersionAsync(version);
        };
        delete.Click += (_, _) =>
        {
            try
            {
                if (ToolInstaller.ManagedFile(name) is not string file) return;
                if (MessageBox.Show(this,
                    $"Permanently delete this copy of {name}?\n\n{file}\n\nDownloads and external installations will be kept. Auto may find another copy.",
                    "Delete tool", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2)
                    == DialogResult.Yes)
                    ToolInstaller.DeleteManaged(name, file);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                MessageBox.Show(this, error.Message, "Could not delete tool", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            finally { Update(); }
        };
        browse.Click += async (_, _) =>
        {
            bool companion = name is "aria2c" or "mediainfo" || Tools.CompanionNames.Contains(name, StringComparer.OrdinalIgnoreCase);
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
            if (name == "Streamlink")
                await UpdateVersionAsync(version);
        };
        reset.Click += async (_, _) =>
        {
            Tools.Enable(name);
            Tools.Unlink(name);
            Tools.RefreshDiscovery();
            Update();
            if (name == "Streamlink")
                await UpdateVersionAsync(version);
        };
        Update();
    }

    private async Task UpdateVersionAsync(Label label)
    {
        string? executable = Tools.Executable(DownloadEngine.Live);
        label.Text = executable is null ? "Streamlink is optional and was not found." : "Checking Streamlink version…";
        if (executable is null)
            return;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        string? version = null;
        try
        {
            int code = await Tools.RunEngineAsync(DownloadEngine.Live, Path.GetTempPath(), ["--version"], null,
                line => { if (line.StartsWith("streamlink ", StringComparison.OrdinalIgnoreCase)) version = line; }, timeout.Token);
            if (code != 0)
                version = null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException
            or System.ComponentModel.Win32Exception or OperationCanceledException) { }
        if (!IsDisposed && executable == Tools.Executable(DownloadEngine.Live))
            label.Text = version is null ? "Streamlink was found, but its version check failed." : $"Available · {version}";
    }
}
