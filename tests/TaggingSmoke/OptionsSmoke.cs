using YtDlpDesktop;

internal sealed class OptionsSmoke : Control
{
    internal static void Verify()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                using var probe = new OptionsSmoke();
                SponsorBlockSmoke.Verify();
                using var speed = new AccelerationWindow(4) { Opacity = 0 };
                speed.Show();
                var panel = speed.Controls.OfType<FlowLayoutPanel>().Single();
                if (!speed.ClientRectangle.Contains(panel.Bounds) || panel.Controls.OfType<ComboBox>().Single().SelectedIndex != 2)
                    throw new InvalidOperationException("Acceleration controls do not fit or restore correctly.");
                speed.Close();
                foreach (bool supportsCover in new[] { false, true })
                    probe.CheckDialog(supportsCover);
            }
            catch (Exception ex) { failure = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure is not null)
            throw new InvalidOperationException("Download options rendering failed.", failure);
    }

    private void CheckDialog(bool supportsCover)
    {
        var settings = new DesktopSettings(".", 0, 0, false, false, "en.*", false, false);
        using var window = new OptionsWindow(DownloadEngine.Video, settings, supportsCover);
        window.ShowInTaskbar = false;
        window.Opacity = 0;
        window.Show();
        window.PerformLayout();
        var panel = window.Controls.OfType<FlowLayoutPanel>().Single();
        var checks = panel.Controls.OfType<CheckBox>().ToArray();
        if (checks.Length != 5 || panel.HorizontalScroll.Visible ||
            !window.ClientRectangle.Contains(panel.Bounds))
            throw new InvalidOperationException("Options overflow the dialog.");

        foreach (var check in checks)
        {
            if (!panel.ClientRectangle.Contains(check.Bounds) || check.Width < check.PreferredSize.Width)
                throw new InvalidOperationException($"Clipped option: {check.Text}");

            // Reuse a dirty buffer as WinForms does. The final unchecked row must
            // look identical regardless of which button or label was drawn before it.
            using var image = new Bitmap(check.Width, check.Height);
            using var graphics = Graphics.FromImage(image);
            using var paint = new PaintEventArgs(graphics, check.ClientRectangle);
            graphics.Clear(Color.Magenta);
            check.Checked = true;
            InvokePaint(check, paint);
            if (image.GetPixel(0, 0).ToArgb() != Ui.Base.ToArgb())
                throw new InvalidOperationException("Checkbox left stale background pixels.");
            check.Checked = false;
            InvokePaint(check, paint);
            using var clean = new Bitmap(check.Width, check.Height);
            using var other = Graphics.FromImage(clean);
            other.Clear(Ui.Base);
            using var fresh = new PaintEventArgs(other, check.ClientRectangle);
            InvokePaint(check, fresh);
            for (int y = 0; y < image.Height; y++)
                for (int x = 0; x < image.Width; x++)
                    if (image.GetPixel(x, y) != clean.GetPixel(x, y))
                        throw new InvalidOperationException($"Stale pixels in {check.Text}");
        }
    }
}
