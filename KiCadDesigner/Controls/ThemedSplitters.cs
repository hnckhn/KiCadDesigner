namespace KiCadDesigner.Controls;

internal sealed class ThemedSplitter : Splitter
{
    private readonly SplitterHighlight _highlight;

    internal ThemedSplitter()
    {
        BorderStyle = BorderStyle.None;
        BackColor = Theme.BorderSubtle;
        _highlight = new SplitterHighlight(this, () => ClientRectangle);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        _highlight.Draw(e.Graphics, Dock is DockStyle.Left or DockStyle.Right);
    }
}

internal sealed class ThemedSplitContainer : SplitContainer
{
    private readonly SplitterHighlight _highlight;

    internal ThemedSplitContainer()
    {
        BorderStyle = BorderStyle.None;
        BackColor = Theme.BorderSubtle;
        SplitterWidth = 3;
        _highlight = new SplitterHighlight(this, () =>
            Panel1Collapsed || Panel2Collapsed || IsSplitterFixed ? Rectangle.Empty : SplitterRectangle);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        _highlight.Draw(e.Graphics, Orientation == Orientation.Vertical);
    }
}

internal sealed class SplitterHighlight : IMessageFilter
{
    private readonly Control _host;
    private readonly Func<Rectangle> _bounds;
    private bool _near;

    internal SplitterHighlight(Control host, Func<Rectangle> bounds)
    {
        _host = host;
        _bounds = bounds;
        host.HandleCreated += (_, _) => Application.AddMessageFilter(this);
        host.HandleDestroyed += (_, _) =>
        {
            Application.RemoveMessageFilter(this);
            _near = false;
        };
        host.MouseLeave += (_, _) => Update();
    }

    public bool PreFilterMessage(ref Message message)
    {
        const int mouseMove = 0x0200;
        const int nonClientMouseMove = 0x00A0;
        if (message.Msg is mouseMove or nonClientMouseMove) Update();
        return false;
    }

    private void Update()
    {
        var bar = _bounds();
        int margin = Math.Max(2, 3 * _host.DeviceDpi / 96);
        bool near = !Theme.IsLight && _host.Visible && !bar.IsEmpty && Form.ActiveForm == _host.FindForm()
            && Rectangle.Inflate(bar, margin, margin).Contains(_host.PointToClient(Control.MousePosition));
        if (_near == near) return;
        _near = near;
        _host.Invalidate(bar);
    }

    internal void Draw(Graphics graphics, bool vertical)
    {
        var bar = _bounds();
        if (Theme.IsLight || bar.IsEmpty) return;
        using var background = new SolidBrush(Theme.BorderSubtle);
        graphics.FillRectangle(background, bar);
        if (!_near) return;
        int width = Math.Min(vertical ? bar.Width : bar.Height, Math.Max(2, 3 * _host.DeviceDpi / 96));
        var accent = vertical
            ? new Rectangle(bar.Left + (bar.Width - width) / 2, bar.Top, width, bar.Height)
            : new Rectangle(bar.Left, bar.Top + (bar.Height - width) / 2, bar.Width, width);
        using var highlight = new SolidBrush(Theme.AccentPrimary);
        graphics.FillRectangle(highlight, accent);
    }
}
