namespace KiCadDesigner.PCB;

internal enum RouteCorner { Straight45, Rounded45, Straight90, Rounded90, Free }

internal static class PcbRoutePath
{
    internal static List<PcbTrack> Build(PcbPoint start, PcbPoint end, RouteCorner mode, bool alternate,
        PcbLayer layer, string net, float width)
    {
        var result = new List<PcbTrack>();
        var delta = end - start;
        float x = Math.Abs(delta.X), y = Math.Abs(delta.Y);
        if (x + y < .001f) return result;
        void Add(PcbPoint a, PcbPoint b, PcbPoint? mid = null, PcbPoint[]? points = null)
        {
            if (a.DistanceTo(b) < .001f) return;
            result.Add(new PcbTrack { Uuid = Guid.NewGuid().ToString("D"), Start = a, End = b, Mid = mid,
                ArcVertices = points, Layer = layer, Net = net, Width = width });
        }
        if (mode == RouteCorner.Free)
        {
            Add(start, end);
            return result;
        }
        PcbPoint bend;
        if (mode is RouteCorner.Straight90 or RouteCorner.Rounded90)
            bend = alternate ? new(start.X, end.Y) : new(end.X, start.Y);
        else
        {
            float diagonal = Math.Min(x, y);
            var offset = new PcbPoint(Math.Sign(delta.X) * diagonal, Math.Sign(delta.Y) * diagonal);
            bend = alternate ? start + offset : end - offset;
        }
        if ((mode is RouteCorner.Rounded45 or RouteCorner.Rounded90) &&
            start.DistanceTo(bend) > .003f && end.DistanceTo(bend) > .003f)
        {
            float trim = Math.Min(Math.Min(start.DistanceTo(bend), end.DistanceTo(bend)) * .45f, width * 2f);
            var u = Unit(start - bend);
            var v = Unit(end - bend);
            var centerLine = Unit(u + v);
            var a = bend + Scale(u, trim);
            var b = bend + Scale(v, trim);
            var center = bend + Scale(centerLine, trim / (centerLine.X * u.X + centerLine.Y * u.Y));
            float radius = center.DistanceTo(a);
            var mid = center - Scale(centerLine, radius);
            var from = a - center;
            var to = b - center;
            float angle = MathF.Atan2(from.Y, from.X);
            float sweep = MathF.Atan2(from.X * to.Y - from.Y * to.X, from.X * to.X + from.Y * to.Y);
            PcbPoint[] arc = [a, .. Enumerable.Range(1, 15).Select(i =>
            {
                float t = angle + sweep * i / 16;
                return center + new PcbPoint(MathF.Cos(t) * radius, MathF.Sin(t) * radius);
            }), b];
            Add(start, a);
            Add(a, b, mid, arc);
            Add(b, end);
        }
        else
        {
            Add(start, bend);
            Add(bend, end);
        }
        return result;
    }

    private static PcbPoint Unit(PcbPoint point) => Scale(point, 1 / point.DistanceTo(default));
    private static PcbPoint Scale(PcbPoint point, float factor) => new(point.X * factor, point.Y * factor);
}

internal sealed class PcbRouteClearance
{
    private sealed record Obstacle(PcbLayer Layer, string Net, PcbCopperShape Shape, float Clearance, bool Always, bool Tracks = true, bool Vias = true);
    private readonly Dictionary<PcbLayer, PcbSpatialIndex<Obstacle>> _obstacles = [];
    private readonly Dictionary<string, float> _clearanceByNet = new(StringComparer.Ordinal);
    private readonly PcbBoard _board;
    internal PcbRouteClearance(PcbBoard board, IEnumerable<PcbTrack> activeRoute, IEnumerable<PcbVia> activeVias)
    {
        _board = board;
        var stack = board.CopperStack();
        var items = new List<Obstacle>();
        foreach (var track in board.Tracks.Except(activeRoute))
            items.Add(new(track.Layer, track.Net, PcbCopperShape.Track(track), Clearance(track.Net), false));
        foreach (var via in board.Vias.Except(activeVias))
        {
            var shape = PcbCopperShape.Via(via);
            foreach (var layer in stack.Where(via.ConnectsLayer))
                items.Add(new(layer, via.Net, shape, Clearance(via.Net), false));
        }
        foreach (var fp in board.Footprints)
            foreach (var pad in fp.Pads)
            {
                PcbCopperShape? shape = null;
                foreach (var layer in stack.Where(layer => pad.HasCopper(layer, fp.Layer)))
                    items.Add(new(layer, pad.Net, shape ??= PcbCopperShape.Pad(fp, pad),
                        Math.Max(Clearance(pad.Net), pad.Clearance ?? fp.Clearance ?? 0), false));
            }
        foreach (var zone in board.Zones.Where(zone => zone.IsRuleArea &&
            (zone.TracksProhibited || zone.ViasProhibited) && zone.Polygon.Count >= 3))
            foreach (var layer in stack.Where(zone.IsOnLayer))
                items.Add(new(layer, "", PcbCopperShape.Fill(new PcbZoneFill(layer, zone.Polygon.ToArray())),
                    0, true, zone.TracksProhibited, zone.ViasProhibited));

        // Filled copper is regenerated around new routes. Keepouts and fixed copper still block them.
        foreach (var edge in board.GLines.Where(line => line.Layer == PcbLayer.EdgeCuts))
            foreach (var layer in stack)
                items.Add(new(layer, "", PcbCopperShape.Track(new PcbTrack { Start = edge.Start, End = edge.End, Width = edge.Width }),
                    board.TrackRules.EdgeClearance, true));
        foreach (var item in items)
        {
            if (!_obstacles.TryGetValue(item.Layer, out var index)) _obstacles[item.Layer] = index = new();
            var bounds = item.Shape.Bounds;
            bounds.Inflate(item.Clearance + .001f, item.Clearance + .001f);
            index.Add(bounds, item);
        }
    }

    private float Clearance(string net)
    {
        if (!_clearanceByNet.TryGetValue(net, out float clearance))
            _clearanceByNet[net] = clearance = Math.Max(_board.DesignRuleMinClearance, _board.TrackRules.Clearance(net));
        return clearance;
    }

    internal bool CanPlace(IEnumerable<PcbTrack> path, PcbVia? via = null, RectangleF? visible = null) =>
        path.All(track => track.Width >= _board.TrackRules.MinimumWidth &&
            Clear(PcbCopperShape.Track(track), track.Layer, track.Net, visible)) &&
        (via == null || _board.TrackRules.ValidVia(via.Size, via.Drill, via.ViaKind == "micro") && _board.CopperStack().Where(via.ConnectsLayer)
            .All(layer => Clear(PcbCopperShape.Via(via), layer, via.Net, visible, via: true)));

    private bool Clear(PcbCopperShape shape, PcbLayer layer, string net, RectangleF? visible, bool via = false)
    {
        if (!_obstacles.TryGetValue(layer, out var index)) return true;
        float clearance = Clearance(net);
        var bounds = shape.Bounds;
        bounds.Inflate(clearance + .001f, clearance + .001f);
        if (visible is { } viewport)
        {
            viewport.Inflate(clearance + .001f, clearance + .001f);
            if (!PcbCopperShape.Overlaps(bounds, viewport, 0)) return true;
            bounds.Intersect(viewport);
        }
        return !index.Query(bounds).Any(item => (via ? item.Vias : item.Tracks) &&
            (item.Always || item.Net != net) &&
            shape.Touches(item.Shape, item.Always ? item.Clearance : Math.Max(clearance, item.Clearance)));
    }
}
