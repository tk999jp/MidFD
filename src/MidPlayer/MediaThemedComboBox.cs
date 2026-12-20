namespace MidFD;

// Native selection, dropdown and keyboard handling with the Viewer palette on both surfaces.
internal class MediaThemedComboBox : ComboBox
{
    private Color _border = SystemColors.ControlDark;
    private Color _selection = SystemColors.Highlight;
    private bool _highContrast;

    public MediaThemedComboBox()
    {
        DropDownStyle = ComboBoxStyle.DropDownList;
        DrawMode = DrawMode.OwnerDrawFixed;
        ApplyPalette(Color.FromArgb(31, 38, 47), Color.Gainsboro, Color.FromArgb(66, 79, 92), false);
        ItemHeight = Font.Height + 4;
    }

    protected override void OnFontChanged(EventArgs e)
    {
        base.OnFontChanged(e);
        ItemHeight = Font.Height + Math.Max(4, DeviceDpi / 24);
    }

    public void ApplyPalette(Color background, Color foreground, Color border, bool highContrast)
        => ApplyPalette(background, foreground, border, Color.FromArgb(35, 100, 150), highContrast);

    public void ApplyPalette(Color background, Color foreground, Color border, Color selection, bool highContrast)
    {
        _highContrast = highContrast;
        FlatStyle = highContrast ? FlatStyle.Standard : FlatStyle.Flat;
        BackColor = highContrast ? SystemColors.Window : background;
        ForeColor = highContrast ? SystemColors.WindowText : foreground;
        _border = highContrast ? SystemColors.WindowFrame : border;
        _selection = highContrast ? SystemColors.Highlight : selection;
        Invalidate();
    }

    protected override void OnDrawItem(DrawItemEventArgs e)
    {
        bool selected = (e.State & DrawItemState.Selected) != 0 && (e.State & DrawItemState.ComboBoxEdit) == 0;
        bool disabled = !Enabled || (e.State & DrawItemState.Disabled) != 0;
        Color background = selected ? _selection : BackColor;
        Color foreground = disabled ? SystemColors.GrayText : selected && _highContrast ? SystemColors.HighlightText : ForeColor;
        using var brush = new SolidBrush(background);
        e.Graphics.FillRectangle(brush, e.Bounds);
        string text = (e.Index >= 0 && e.Index < Items.Count ? GetItemText(Items[e.Index]) : Text) ?? string.Empty;
        TextRenderer.DrawText(e.Graphics, text, Font, Rectangle.Inflate(e.Bounds, -3, 0), foreground,
            TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
        if ((e.State & DrawItemState.Focus) != 0) e.DrawFocusRectangle();
    }

    protected override void WndProc(ref Message m)
    {
        base.WndProc(ref m);
        if (!_highContrast && m.Msg is 0x000F or 0x0318 && IsHandleCreated)
        {
            using Graphics graphics = m.Msg == 0x0318 && m.WParam != IntPtr.Zero
                ? Graphics.FromHdc(m.WParam) : Graphics.FromHwnd(Handle);
            int width = Math.Max(16, (int)Math.Round(18 * DeviceDpi / 96d));
            Rectangle arrow = new(Width - width - 1, 1, width, Height - 2);
            using var brush = new SolidBrush(BackColor);
            graphics.FillRectangle(brush, arrow);
            using var pen = new Pen(Enabled ? ForeColor : SystemColors.GrayText, Math.Max(1, DeviceDpi / 96f));
            int x = arrow.Left + arrow.Width / 2, y = arrow.Top + arrow.Height / 2;
            graphics.DrawLines(pen, [new Point(x - 3, y - 1), new Point(x, y + 2), new Point(x + 3, y - 1)]);
            using var border = new Pen(Focused && ShowFocusCues ? _selection : _border);
            graphics.DrawRectangle(border, 0, 0, Width - 1, Height - 1);
        }
    }
}
