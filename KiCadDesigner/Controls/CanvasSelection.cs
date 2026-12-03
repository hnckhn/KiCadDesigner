namespace KiCadDesigner.Controls;

internal sealed class CanvasSelection
{
    public bool Active { get; private set; }
    public bool Additive { get; private set; }
    public bool Crossing => End.X < Start.X;
    public Point Start { get; private set; }
    public Point End { get; private set; }
    public Rectangle Rectangle => Rectangle.FromLTRB(Math.Min(Start.X, End.X), Math.Min(Start.Y, End.Y),
        Math.Max(Start.X, End.X), Math.Max(Start.Y, End.Y));
    public bool Dragged => Math.Max(Rectangle.Width, Rectangle.Height) >= 4;

    public void Begin(Point point, bool additive)
    {
        Start = End = point;
        Active = true;
        Additive = additive;
    }

    public void Update(Point point) => End = point;
    public void EndDrag() => Active = false;

    public void Draw(Graphics graphics)
    {
        if (!Active || !Dragged) return;
        var color = Crossing ? Color.SeaGreen : Color.DodgerBlue;
        using var fill = new SolidBrush(Color.FromArgb(42, color));
        using var border = new Pen(color) { DashStyle = Crossing
            ? System.Drawing.Drawing2D.DashStyle.Dash : System.Drawing.Drawing2D.DashStyle.Solid };
        graphics.FillRectangle(fill, Rectangle);
        graphics.DrawRectangle(border, Rectangle);
    }

    public static RectangleF Area(PointF a, PointF b) => RectangleF.FromLTRB(
        Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Max(a.X, b.X), Math.Max(a.Y, b.Y));

    public static bool Intersects(RectangleF area, RectangleF bounds) =>
        area.Left <= bounds.Right && area.Right >= bounds.Left &&
        area.Top <= bounds.Bottom && area.Bottom >= bounds.Top;

    public static bool CrossesSegment(RectangleF area, PointF start, PointF end)
    {
        float low = 0, high = 1;
        bool Clip(float origin, float delta, float min, float max)
        {
            if (Math.Abs(delta) < 1e-8f) return origin >= min && origin <= max;
            float a = (min - origin) / delta, b = (max - origin) / delta;
            low = Math.Max(low, Math.Min(a, b));
            high = Math.Min(high, Math.Max(a, b));
            return low <= high;
        }
        return Clip(start.X, end.X - start.X, area.Left, area.Right) &&
            Clip(start.Y, end.Y - start.Y, area.Top, area.Bottom);
    }

    public static (float Scale, float X, float Y) Fit(Size viewport, RectangleF bounds)
    {
        float scale = Math.Clamp(Math.Min(Math.Max(1, viewport.Width - 64) / Math.Max(8, bounds.Width),
            Math.Max(1, viewport.Height - 64) / Math.Max(8, bounds.Height)), 0.02f, 45f);
        return (scale, viewport.Width / 2f - (bounds.Left + bounds.Width / 2f) * scale,
            viewport.Height / 2f - (bounds.Top + bounds.Height / 2f) * scale);
    }
}
