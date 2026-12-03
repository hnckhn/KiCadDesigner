namespace KiCadDesigner.PCB;

internal sealed class PcbCopperShape
{
    private const float Tolerance = 0.000001f;
    private readonly PcbPoint[] _points;
    private readonly bool _closed;
    private readonly float _radius;
    private readonly Edge[] _edges;
    internal RectangleF Bounds { get; }

    private readonly record struct Edge(PcbPoint Start, PcbPoint End)
    {
        public RectangleF Bounds { get; } = RectangleF.FromLTRB(Math.Min(Start.X, End.X), Math.Min(Start.Y, End.Y),
            Math.Max(Start.X, End.X), Math.Max(Start.Y, End.Y));
    }

    private PcbCopperShape(IEnumerable<PcbPoint> points, float radius = 0, bool closed = false)
    {
        _points = points.ToArray();
        _closed = closed;
        _radius = Math.Max(0, radius);
        Bounds = RectangleF.FromLTRB(_points.Min(p => p.X) - _radius, _points.Min(p => p.Y) - _radius,
            _points.Max(p => p.X) + _radius, _points.Max(p => p.Y) + _radius);
        int count = closed ? _points.Length : Math.Max(1, _points.Length - 1);
        _edges = Enumerable.Range(0, count).Select(index =>
            new Edge(_points[index], _points[(index + 1) % _points.Length])).ToArray();
    }

    internal static PcbCopperShape Track(PcbTrack track) => new(
        track.ArcVertices is { Count: > 1 } arc ? arc : [track.Start, track.End], track.Width / 2);
    internal static PcbCopperShape Via(PcbVia via) => new([via.At], via.Size / 2);
    internal static PcbCopperShape Endpoint(PcbPoint point, float width) => new([point], width / 2);
    internal static PcbCopperShape Fill(PcbZoneFill fill) => new(fill.Points, closed: true);

    internal static PcbCopperShape Pad(PcbFootprint owner, PcbPad pad)
    {
        var at = owner.PadPosition(pad);
        float w = pad.Size.Width / 2, h = pad.Size.Height / 2;
        var (sin, cos) = MathF.SinCos(-pad.Angle * MathF.PI / 180);
        PcbPoint World(float x, float y) => at + new PcbPoint(x * cos - y * sin, x * sin + y * cos);
        float shortest = Math.Min(w, h);
        if (pad.Shape == PadShape.Round) return new([at], shortest);
        if (pad.Shape == PadShape.Oval)
        {
            float x = w - shortest, y = h - shortest;
            return new([World(-x, -y), World(x, y)], shortest);
        }

        float radius = pad.Shape == PadShape.RoundedRect ? Math.Clamp(pad.RoundRectRatio, 0, .5f) * shortest * 2 : 0;
        w -= radius;
        h -= radius;
        return new([World(-w, -h), World(w, -h), World(w, h), World(-w, h)], radius, closed: true);
    }

    internal bool Touches(PcbCopperShape other, float clearance = 0)
    {
        if (!Overlaps(Bounds, other.Bounds, clearance + Tolerance)) return false;
        if (_closed && Contains(other._points[0]) || other._closed && other.Contains(_points[0])) return true;

        float reach = _radius + other._radius + clearance + Tolerance;
        float squared = reach * reach;
        foreach (var a in _edges)
        {
            var box = a.Bounds;
            if (!Overlaps(box, other.Bounds, _radius + clearance + Tolerance)) continue;
            foreach (var b in other._edges)
            {
                if (!Overlaps(box, b.Bounds, reach)) continue;
                if (Crosses(a, b) || PointDistanceSquared(a.Start, b) <= squared ||
                    PointDistanceSquared(a.End, b) <= squared || PointDistanceSquared(b.Start, a) <= squared ||
                    PointDistanceSquared(b.End, a) <= squared) return true;
            }
        }
        return false;
    }

    private bool Contains(PcbPoint point)
    {
        if (!Bounds.Contains(point.X, point.Y)) return false;
        bool inside = false;
        foreach (var edge in _edges)
        {
            var (a, b) = (edge.Start, edge.End);
            if ((a.Y > point.Y) != (b.Y > point.Y) &&
                point.X < a.X + (point.Y - a.Y) * (b.X - a.X) / (b.Y - a.Y)) inside = !inside;
        }
        return inside;
    }

    internal static bool Overlaps(RectangleF a, RectangleF b, float allowance = Tolerance) =>
        a.Left <= b.Right + allowance && a.Right + allowance >= b.Left &&
        a.Top <= b.Bottom + allowance && a.Bottom + allowance >= b.Top;

    private static bool Crosses(Edge a, Edge b) =>
        Cross(a.Start, a.End, b.Start) * Cross(a.Start, a.End, b.End) < 0 &&
        Cross(b.Start, b.End, a.Start) * Cross(b.Start, b.End, a.End) < 0;

    private static double Cross(PcbPoint a, PcbPoint b, PcbPoint c) =>
        ((double)b.X - a.X) * ((double)c.Y - a.Y) - ((double)b.Y - a.Y) * ((double)c.X - a.X);

    private static double PointDistanceSquared(PcbPoint point, Edge edge)
    {
        double x = (double)edge.End.X - edge.Start.X, y = (double)edge.End.Y - edge.Start.Y;
        double dx = (double)point.X - edge.Start.X, dy = (double)point.Y - edge.Start.Y;
        double length = x * x + y * y;
        double t = length == 0 ? 0 : Math.Clamp((dx * x + dy * y) / length, 0, 1);
        dx -= t * x;
        dy -= t * y;
        return dx * dx + dy * dy;
    }
}
