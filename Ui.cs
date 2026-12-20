using System.Runtime.InteropServices;
using System.Drawing.Drawing2D;

namespace YtDlpDesktop;

internal static class Ui
{
    internal static readonly Color Base = ColorTranslator.FromHtml("#0D1117");
    internal static readonly Color Surface = ColorTranslator.FromHtml("#171D26");
    internal static readonly Color Field = ColorTranslator.FromHtml("#10161E");
    internal static readonly Color Line = ColorTranslator.FromHtml("#303C4C");
    internal static readonly Color Ink = ColorTranslator.FromHtml("#F1F5F4");
    internal static readonly Color Muted = ColorTranslator.FromHtml("#A8B6BC");
    internal static readonly Color Mint = ColorTranslator.FromHtml("#6FE6C7");
    internal static readonly Color Error = ColorTranslator.FromHtml("#FFADAB");
    internal static readonly Color Selected = ColorTranslator.FromHtml("#223C36");

    internal static void Style(Form form)
    {
        form.BackColor = Base;
        form.ForeColor = Ink;
        form.Font = new Font("Segoe UI Variable Text", 10);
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

    internal sealed class SettingsRenderer : ToolStripProfessionalRenderer
    {
        internal SettingsRenderer() => RoundedEdges = false;

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            using var brush = new SolidBrush(e.Item.Selected ? Selected : Surface);
            e.Graphics.FillRectangle(brush, new Rectangle(Point.Empty, e.Item.Size));
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = e.Item.Selected ? Mint : Ink;
            base.OnRenderItemText(e);
        }

        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            using var pen = new Pen(Line);
            e.Graphics.DrawRectangle(pen, 0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
        }
    }

    // Keep native checkbox semantics and keyboard handling, including when disabled.
    internal sealed class OptionCheck : CheckBox
    {
        internal OptionCheck()
        {
            BackColor = Ui.Base;
            UseVisualStyleBackColor = false;
            DoubleBuffered = true;
        }

        public override Size GetPreferredSize(Size proposedSize)
        {
            Size text = TextRenderer.MeasureText(Text, Font);
            return new Size(text.Width + Font.Height * 2, Font.Height + 8);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            // ButtonBase may skip background painting. The shared buffer can still
            // contain pixels from a different control, including behind the label.
            using var background = new SolidBrush(BackColor);
            e.Graphics.FillRectangle(background, ClientRectangle);
            int side = Font.Height;
            var box = new Rectangle(1, (Height - side) / 2, side, side);
            Rounded(e.Graphics, box, side / 4, Checked ? Mint : Field,
                Checked || Focused ? Mint : Muted);
            if (Checked)
            {
                using var pen = new Pen(Base, Math.Max(2, side / 8));
                e.Graphics.DrawLines(pen, new Point[] {
                    new(box.Left + side / 5, box.Top + side / 2),
                    new(box.Left + side * 2 / 5, box.Top + side * 7 / 10),
                    new(box.Left + side * 4 / 5, box.Top + side / 4) });
            }
            int start = side + side / 2;
            var bounds = new Rectangle(start, 0, Math.Max(0, Width - start), Height);
            TextRenderer.DrawText(e.Graphics, Text, Font, bounds, Enabled ? Ink : Muted,
                TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
            if (Focused && ShowFocusCues)
                ControlPaint.DrawFocusRectangle(e.Graphics, bounds, Ink, BackColor);
        }
    }

    internal static Label Label(string text, bool muted = false) =>
        new() { Text = text, AutoSize = true, ForeColor = muted ? Muted : Ink, Anchor = AnchorStyles.Left,
            BackColor = Color.Transparent, UseMnemonic = false };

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
        var result = new PaletteComboBox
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
            {
                var text = Rectangle.Inflate(e.Bounds, -4, 0);
                TextRenderer.DrawText(e.Graphics, result.GetItemText(result.Items[e.Index]), result.Font, text,
                    result.Enabled ? Ink : Muted, TextFormatFlags.VerticalCenter | TextFormatFlags.Left
                    | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
            }
            if (highlighted && (e.State & DrawItemState.Focus) != 0)
                ControlPaint.DrawFocusRectangle(e.Graphics, e.Bounds, Ink, Selected);
        };
        return result;
    }

    private sealed class PaletteComboBox : ComboBox
    {
        public PaletteComboBox() => SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint
            | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);

        protected override void OnPaint(PaintEventArgs e)
        {
            Color parentColor = Parent?.BackColor ?? Surface;
            e.Graphics.Clear(parentColor.A == 255 ? parentColor : Surface);
            int inset = DeviceDpi * 8 / 96;
            Rounded(e.Graphics, ClientRectangle, DeviceDpi * 7 / 96, Field, Focused || DroppedDown ? Mint : Line);
            var textBounds = Rectangle.FromLTRB(inset, 0, Width - inset * 3, Height);
            TextRenderer.DrawText(e.Graphics, Text, Font, textBounds, Enabled ? Ink : Muted,
                TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
            int arrow = Width - inset * 2;
            int center = Height / 2;
            using var pen = new Pen(Enabled ? Muted : Line, Math.Max(1f, DeviceDpi / 96f));
            Point[] chevron = [new(arrow - 4, center - 2), new(arrow, center + 2), new(arrow + 4, center - 2)];
            e.Graphics.DrawLines(pen, chevron);
        }

        protected override void OnSelectedIndexChanged(EventArgs e) { base.OnSelectedIndexChanged(e); Invalidate(); }
        protected override void OnDropDown(EventArgs e)
        {
            int widest = Items.Cast<object>().Select(item => TextRenderer.MeasureText(GetItemText(item), Font).Width)
                .DefaultIfEmpty().Max();
            DropDownWidth = Math.Max(Width, widest + LogicalToDeviceUnits(32));
            base.OnDropDown(e);
            Invalidate();
        }
        protected override void OnDropDownClosed(EventArgs e) { base.OnDropDownClosed(e); Invalidate(); }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
    }

    internal static void Rounded(Graphics graphics, Rectangle bounds, int radius, Color background, Color border)
    {
        if (bounds.Width < 2 || bounds.Height < 2)
            return;
        int diameter = Math.Min(radius * 2, Math.Min(bounds.Width, bounds.Height) - 1);
        if (diameter <= 0)
            return;
        using var path = new GraphicsPath();
        path.AddArc(bounds.Left, bounds.Top, diameter, diameter, 180, 90);
        path.AddArc(bounds.Right - diameter - 1, bounds.Top, diameter, diameter, 270, 90);
        path.AddArc(bounds.Right - diameter - 1, bounds.Bottom - diameter - 1, diameter, diameter, 0, 90);
        path.AddArc(bounds.Left, bounds.Bottom - diameter - 1, diameter, diameter, 90, 90);
        path.CloseFigure();
        var state = graphics.Save();
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var fill = new SolidBrush(background);
        graphics.FillPath(fill, path);
        if (border != Color.Transparent)
        {
            using var pen = new Pen(border);
            graphics.DrawPath(pen, path);
        }
        graphics.Restore(state);
    }

    internal static Control LinkField(TextBox input)
    {
        var frame = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 1,
            BackColor = Color.Transparent, Margin = new Padding(0, 0, 0, 8), Padding = new Padding(14, 12, 14, 10) };
        frame.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        frame.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        input.BorderStyle = BorderStyle.None;
        input.ScrollBars = ScrollBars.None;
        input.Margin = Padding.Empty;
        frame.Paint += (_, e) => Rounded(e.Graphics, frame.ClientRectangle, frame.DeviceDpi * 12 / 96,
            Field, input.Focused ? Mint : Line);
        input.GotFocus += (_, _) => frame.Invalidate();
        input.LostFocus += (_, _) => frame.Invalidate();
        frame.Controls.Add(input);
        return frame;
    }

    private sealed class PaletteButton(bool primary) : Button
    {
        private bool hovered;

        protected override void OnPaint(PaintEventArgs e)
        {
            Color background = !Enabled ? Field : primary ? (hovered ? Color.FromArgb(161, 245, 210) : Mint)
                : hovered ? Selected : Surface;
            Color foreground = !Enabled ? Color.FromArgb(130, 144, 151) : primary ? Base : Ink;
            e.Graphics.Clear(Parent?.BackColor is Color color && color.A == 255 ? color : Base);
            if (Parent?.BackColor == Color.Transparent && Parent.Parent is Control surface)
                e.Graphics.Clear(surface.BackColor.A == 255 ? surface.BackColor : Surface);
            Rounded(e.Graphics, ClientRectangle, DeviceDpi * 9 / 96, background, Enabled && Focused ? Mint : Line);
            var flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter
                | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis;
            if (!ShowKeyboardCues)
                flags |= TextFormatFlags.HidePrefix;
            TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle, foreground, flags);
            if (Focused && ShowFocusCues)
                ControlPaint.DrawFocusRectangle(e.Graphics, Rectangle.Inflate(ClientRectangle, -4, -4), foreground, background);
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
