namespace KiCadDesigner.Controls;

internal class ThemedTabControl : TabControl
{
    internal ThemedTabControl()
    {
        DrawMode = TabDrawMode.OwnerDrawFixed;
        BackColor = Theme.BgSecondary;
    }

    protected override CreateParams CreateParams
    {
        get
        {
            const int clipChildren = 0x02000000;
            var parameters = base.CreateParams;
            parameters.Style |= clipChildren;
            return parameters;
        }
    }

    protected override void OnDrawItem(DrawItemEventArgs e)
    {
        if ((uint)e.Index >= (uint)TabCount) return;
        DrawTab(e.Graphics, e.Index, e.Bounds);
    }

    private void DrawTab(Graphics graphics, int index, Rectangle bounds)
    {
        bool selected = index == SelectedIndex;
        using var fill = new SolidBrush(selected ? Theme.BgSelected : Theme.BgSecondary);
        graphics.FillRectangle(fill, bounds);
        if (!Theme.IsLight && bounds.Width > 1 && bounds.Height > 1)
        {
            using var border = new Pen(selected ? Theme.BorderStrong : Theme.BorderDefault);
            graphics.DrawRectangle(border, bounds.X, bounds.Y, bounds.Width - 1, bounds.Height - 1);
        }
        TextRenderer.DrawText(graphics, TabPages[index].Text, Font, Rectangle.Inflate(bounds, -4, 0),
            selected ? Theme.TextPrimary : Theme.TextSecondary,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
    }

    protected override void OnSelectedIndexChanged(EventArgs e)
    {
        base.OnSelectedIndexChanged(e);
        Invalidate();
    }

    protected override void WndProc(ref Message message)
    {
        const int paint = 0x000F;
        const int printClient = 0x0318;
        base.WndProc(ref message);
        if (Theme.IsLight || !IsHandleCreated || TabCount == 0 || Alignment != TabAlignment.Top) return;
        if (message.Msg != paint && (message.Msg != printClient || message.WParam == IntPtr.Zero)) return;

        // Paint the strip after the native control so its button frames are covered as well.
        using var graphics = message.Msg == paint ? CreateGraphics() : Graphics.FromHdc(message.WParam);
        var strip = Rectangle.FromLTRB(0, 0, ClientSize.Width, Math.Min(DisplayRectangle.Top, ClientSize.Height));
        if (strip.Height <= 0) return;
        using var frame = new Region(ClientRectangle);
        frame.Exclude(DisplayRectangle);
        frame.Exclude(strip);
        using var border = new SolidBrush(Theme.BorderSubtle);
        graphics.FillRegion(border, frame);
        graphics.SetClip(strip);
        using var background = new SolidBrush(Theme.BgSecondary);
        graphics.FillRectangle(background, strip);
        for (int index = 0; index < TabCount; index++)
            DrawTab(graphics, index, GetTabRect(index));
    }
}
