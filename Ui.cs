using System.Runtime.InteropServices;

namespace YtDlpDesktop;

internal static class Ui
{
    internal static readonly Color Base = ColorTranslator.FromHtml("#111824");
    internal static readonly Color Surface = ColorTranslator.FromHtml("#1B2535");
    internal static readonly Color Field = ColorTranslator.FromHtml("#141E2C");
    internal static readonly Color Line = ColorTranslator.FromHtml("#42526C");
    internal static readonly Color Ink = ColorTranslator.FromHtml("#EDF3FC");
    internal static readonly Color Muted = ColorTranslator.FromHtml("#A9B8CE");
    internal static readonly Color Mint = ColorTranslator.FromHtml("#A7F3D0");
    internal static readonly Color Error = ColorTranslator.FromHtml("#FFB8B0");
    internal static readonly Color Selected = ColorTranslator.FromHtml("#284558");

    internal static void Style(Form form)
    {
        form.BackColor = Base;
        form.ForeColor = Ink;
        form.Font = new Font("Segoe UI", 10);
        form.AutoScaleMode = AutoScaleMode.Dpi;
        if (Icon.ExtractAssociatedIcon(Application.ExecutablePath) is Icon icon)
        {
            form.Icon = icon;
            form.Disposed += (_, _) => icon.Dispose();
        }
        form.HandleCreated += (_, _) =>
        {
            int enabled = 1;
            DwmSetWindowAttribute(form.Handle, 20, ref enabled, sizeof(int));
        };
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

    internal static Label Label(string text, bool muted = false) =>
        new() { Text = text, AutoSize = true, ForeColor = muted ? Muted : Ink, Anchor = AnchorStyles.Left };

    internal static Button Button(string text, bool primary = false)
    {
        return new PaletteButton(primary)
        {
            Text = text, AutoSize = true, MinimumSize = new Size(0, 34),
            Padding = new Padding(11, 0, 11, 0), Cursor = Cursors.Hand,
            FlatStyle = FlatStyle.Flat, BackColor = primary ? Mint : Surface,
            ForeColor = primary ? Base : Ink, UseVisualStyleBackColor = false
        };
    }

    internal static TextBox Input(string accessibleName, bool multiline = false) => new()
    {
        AccessibleName = accessibleName, BackColor = Field, ForeColor = Ink, BorderStyle = BorderStyle.FixedSingle,
        Multiline = multiline, ScrollBars = multiline ? ScrollBars.Vertical : ScrollBars.None
    };

    internal static ComboBox Select(string accessibleName)
    {
        var result = new ComboBox
        {
            AccessibleName = accessibleName, BackColor = Field, ForeColor = Ink,
            DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat,
            DrawMode = DrawMode.OwnerDrawFixed
        };
        result.DrawItem += (_, e) =>
        {
            bool highlighted = (e.State & DrawItemState.Selected) != 0;
            using var background = new SolidBrush(highlighted ? Selected : Field);
            e.Graphics.FillRectangle(background, e.Bounds);
            if ((uint)e.Index < (uint)result.Items.Count)
                TextRenderer.DrawText(e.Graphics, result.GetItemText(result.Items[e.Index]), result.Font, e.Bounds,
                    result.Enabled ? Ink : Muted, TextFormatFlags.VerticalCenter | TextFormatFlags.Left
                    | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
            if (highlighted && (e.State & DrawItemState.Focus) != 0)
                ControlPaint.DrawFocusRectangle(e.Graphics, e.Bounds, Ink, Selected);
        };
        return result;
    }

    private sealed class PaletteButton(bool primary) : Button
    {
        private bool hovered;

        protected override void OnPaint(PaintEventArgs e)
        {
            Color background = !Enabled ? Field : primary ? (hovered ? Color.FromArgb(193, 249, 226) : Mint)
                : hovered ? Selected : Surface;
            Color foreground = !Enabled ? Muted : primary ? Base : Ink;
            using var fill = new SolidBrush(background);
            using var border = new Pen(Enabled && (primary || Focused) ? Mint : Line);
            e.Graphics.FillRectangle(fill, ClientRectangle);
            e.Graphics.DrawRectangle(border, 0, 0, Width - 1, Height - 1);
            var flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter
                | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis;
            if (!ShowKeyboardCues)
                flags |= TextFormatFlags.HidePrefix;
            TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle, foreground, flags);
        }

        protected override void OnMouseEnter(EventArgs e) { hovered = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hovered = false; Invalidate(); base.OnMouseLeave(e); }
    }

    internal static FlowLayoutPanel Row(params Control[] controls)
    {
        var row = new FlowLayoutPanel { FlowDirection = FlowDirection.LeftToRight, WrapContents = false, AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = Padding.Empty };
        row.Controls.AddRange(controls);
        return row;
    }

    internal static void Fill(ComboBox box, object[] options, int selected)
    {
        box.BeginUpdate();
        box.Items.Clear();
        box.Items.AddRange(options);
        box.SelectedIndex = Math.Clamp(selected, 0, options.Length - 1);
        box.EndUpdate();
    }
}
