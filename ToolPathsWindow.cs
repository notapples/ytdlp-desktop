using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace YtDlpDesktop;

internal sealed class ToolPathsWindow : Window
{
    internal ToolPathsWindow(MainWindow parent)
    {
        Owner = parent;
        Title = "Tool paths · yt-dlp Desktop";
        Width = 770;
        MinWidth = 550;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = parent.Background;
        Foreground = parent.Foreground;
        FontFamily = parent.FontFamily;
        FontSize = parent.FontSize;
        foreach (var key in new[] { typeof(Button), typeof(TextBlock), typeof(TextBox) })
            Resources.Add(key, parent.FindResource(key));

        var layout = new StackPanel { Margin = new Thickness(20) };
        layout.Children.Add(new TextBlock { Text = "Installed executables", FontSize = 21, FontWeight = FontWeights.SemiBold });
        layout.Children.Add(new TextBlock
        {
            Text = "The app finds tools on PATH or next to the app. Browse to override a path.",
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 10)
        });
        foreach (string name in Tools.ToolNames)
            layout.Children.Add(CreateRow(name));
        var done = new Button { Content = "_Done", IsDefault = true, IsCancel = true,
            HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        done.Style = (Style)parent.FindResource("Primary");
        done.Click += (_, _) => Close();
        layout.Children.Add(done);
        Content = layout;
    }

    private DockPanel CreateRow(string name)
    {
        var row = new DockPanel { Margin = new Thickness(0, 5, 0, 0) };
        var label = new TextBlock { Text = name, Width = 83, VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(label);
        var browse = new Button { Content = "Browse…", Margin = new Thickness(7, 0, 0, 0), Width = 83 };
        DockPanel.SetDock(browse, Dock.Right);
        row.Children.Add(browse);
        var reset = new Button { Content = "Auto", Margin = new Thickness(7, 0, 0, 0), Width = 62 };
        DockPanel.SetDock(reset, Dock.Right);
        row.Children.Add(reset);
        var path = new TextBox { IsReadOnly = true };
        System.Windows.Automation.AutomationProperties.SetName(path, $"{name} executable path");
        System.Windows.Automation.AutomationProperties.SetName(browse, $"Browse for {name}");
        System.Windows.Automation.AutomationProperties.SetName(reset, $"Automatically find {name}");
        row.Children.Add(path);

        void Update()
        {
            path.Text = Tools.Executable(name) ?? "Not found";
            path.ToolTip = path.Text;
            reset.IsEnabled = Tools.IsLinked(name);
        }
        browse.Click += (_, _) =>
        {
            bool companion = Tools.CompanionNames.Contains(name, StringComparer.OrdinalIgnoreCase);
            string filename = name.ToLowerInvariant() + ".exe";
            var picker = new OpenFileDialog
            {
                Title = $"Select the {name} executable", CheckFileExists = true,
                Filter = companion ? $"{filename}|{filename}" : "Windows executables (*.exe)|*.exe"
            };
            if (picker.ShowDialog(this) != true)
                return;
            if (companion && !Path.GetFileName(picker.FileName).Equals(filename, StringComparison.OrdinalIgnoreCase))
            {
                MessageBox.Show(this, $"Choose a file named {filename}.", Title, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            Tools.Link(name, picker.FileName);
            Update();
        };
        reset.Click += (_, _) =>
        {
            Tools.Unlink(name);
            Update();
        };
        Update();
        return row;
    }
}
