using System.Diagnostics;
using System.Text.Json;
using YtDlpDesktop;

internal static class SponsorBlockSmoke
{
    private static IEnumerable<Control> Children(Control root) =>
        root.Controls.Cast<Control>().SelectMany(child => Children(child).Prepend(child));

    internal static void Verify()
    {
        var settings = new DesktopSettings(".", 0, 0, false, false, "en.*", false, false);
        var video = new DownloadOptions(DownloadEngine.Video, ".", "MP4") { Container = "mp4" };
        var audio = video with { Audio = true, Container = "mp3" };
        var link = new Uri("https://www.youtube.com/playlist?list=example");
        if (SegmentProfile.ForJob(settings, link, video) is not null ||
            SegmentProfile.ForJob(settings, link, audio) is not null)
            throw new InvalidOperationException("SponsorBlock must be opt-in.");

        using var dialog = new SponsorBlockWindow(settings) { Opacity = 0 };
        dialog.Show();
        dialog.PerformLayout();
        var controls = Children(dialog).ToArray();
        var modes = controls.OfType<ComboBox>().ToArray();
        var checks = controls.OfType<CheckBox>().ToArray();
        if (modes.Length != 2 || checks.Length != 16 || checks.Any(box => box.Enabled) ||
            checks.Any(box => !dialog.RectangleToScreen(dialog.ClientRectangle)
                .Contains(box.RectangleToScreen(box.ClientRectangle))))
            throw new InvalidOperationException("SponsorBlock controls are missing or clipped.");
        modes[0].SelectedIndex = 1;
        modes[1].SelectedIndex = 2;
        var sponsor = checks.Single(box => box.AccessibleName == "Video · Paid sponsors");
        sponsor.Checked = false;
        var apply = controls.OfType<Button>().Single(button => button.Text == "Apply");
        apply.PerformClick();
        if (dialog.DialogResult == DialogResult.OK)
            throw new InvalidOperationException("Empty categories should not enable processing.");
        sponsor.Checked = true;
        checks.Single(box => box.AccessibleName == "Video · Intros").Checked = true;
        apply.PerformClick();
        if (dialog.DialogResult != DialogResult.OK)
            throw new InvalidOperationException("Could not apply SponsorBlock choices.");
        var saved = JsonSerializer.Deserialize<DesktopSettings>(JsonSerializer.Serialize(dialog.Settings))!;
        var mark = SegmentProfile.ForJob(saved, link, video);
        var cut = SegmentProfile.ForJob(saved, new Uri("https://music.youtube.com/watch?v=RctnuYJ0vuE"), audio);
        if (mark?.Codes != "sponsor,intro" || cut?.Codes != "music_offtopic" ||
            SegmentProfile.ForJob(saved, new Uri("https://youtu.be/RctnuYJ0vuE"), video) != mark ||
            SegmentProfile.ForJob(saved, new Uri("https://fake-youtube.com/video"), video) is not null ||
            SegmentProfile.ForJob(saved, link, audio with { Engine = DownloadEngine.Music }) is not null)
            throw new InvalidOperationException("Unexpected SponsorBlock routing or settings.");

        static string[] Args(DownloadOptions options)
        {
            var start = new ProcessStartInfo();
            Tools.AddVideoArguments(start, options);
            return start.ArgumentList.ToArray();
        }
        static string Value(string[] args, string flag) => args[Array.IndexOf(args, flag) + 1];
        var original = Args(video);
        var marked = Args(video with { Segments = mark });
        var removed = Args(audio with { Segments = cut });
        if (original.Any(arg => arg.StartsWith("--sponsorblock")) ||
            Value(original, "--output") != "%(title)s [%(id)s].%(ext)s" ||
            Value(marked, "--sponsorblock-mark") != "sponsor,intro" || !marked.Contains("--embed-chapters") ||
            marked.Contains("--sponsorblock-remove") || removed.Contains("--sponsorblock-mark") ||
            Value(removed, "--sponsorblock-remove") != "music_offtopic" || !removed.Contains("--extract-audio") ||
            new[] { original, marked, removed }.Select(args => Value(args, "--output")).Distinct().Count() != 3)
            throw new InvalidOperationException("Unexpected SponsorBlock arguments or output collision.");
    }
}
