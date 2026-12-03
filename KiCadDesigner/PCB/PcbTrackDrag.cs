namespace KiCadDesigner.PCB;

internal sealed class PcbTrackDrag
{
    private const float Epsilon = 0.001f;
    private readonly PcbBoard _board;
    private readonly bool _moveStart, _moveEnd;
    private readonly PcbPoint[] _anchors;
    private readonly List<Obstacle> _obstacles = [];
    private readonly List<Obstacle> _edges = [];
    private readonly bool _closedEdge;
    private readonly float _clearance;
    private PcbPoint _lastDelta;
    private sealed record Obstacle(PcbPoint[] Points, float Radius, float Clearance, bool Polygon = false)
    {
        public RectangleF Bounds { get; } = RectangleF.FromLTRB(Points.Min(p => p.X), Points.Min(p => p.Y),
            Points.Max(p => p.X), Points.Max(p => p.Y));
    }

    public PcbTrack Track { get; }
    public IReadOnlyList<PcbTrack>? PreviewTracks { get; private set; }
    public string? Error { get; private set; }

    public PcbTrackDrag(PcbBoard board, PcbTrack track, PcbPoint cursor, float endpointTolerance)
    {
        _board = board;
        Track = track;
        float startDistance = cursor.DistanceTo(track.Start), endDistance = cursor.DistanceTo(track.End);
        _moveStart = track.Mid != null || startDistance <= endDistance || endDistance > endpointTolerance;
        _moveEnd = track.Mid != null || endDistance < startDistance || startDistance > endpointTolerance;
        _clearance = NetClearance(track.Net);
        var original = Points(track);
        var anchors = new List<PcbPoint>();

        void Contact(PcbPoint point, float radius)
        {
            if (Distance(original, [point]) <= track.Width / 2 + radius + Epsilon)
            {
                bool start = point.DistanceTo(track.Start) <= track.Width / 2 + radius + Epsilon;
                bool end = point.DistanceTo(track.End) <= track.Width / 2 + radius + Epsilon;
                if (start) anchors.Add(track.Start);
                if (end) anchors.Add(track.End);
                if (!start && !end) anchors.Add(point);
            }
        }

        foreach (var other in board.Tracks.Where(other => other != track && other.Layer == track.Layer))
        {
            var points = Points(other);
            if (SameNet(other.Net))
            {
                float reach = (track.Width + other.Width) / 2 + Epsilon;
                bool atStart = Distance(points, [track.Start]) <= reach;
                bool atEnd = Distance(points, [track.End]) <= reach;
                if (atStart) anchors.Add(track.Start);
                if (atEnd) anchors.Add(track.End);
                Contact(other.Start, other.Width / 2);
                Contact(other.End, other.Width / 2);
                if (!atStart && !atEnd && Distance(original, points) <= reach)
                    anchors.Add(new((track.Start.X + track.End.X) / 2, (track.Start.Y + track.End.Y) / 2));
            }
            else _obstacles.Add(new(points, other.Width / 2, NetClearance(other.Net)));
        }

        foreach (var via in board.Vias.Where(via => via.ConnectsLayer(track.Layer)))
        {
            if (SameNet(via.Net)) Contact(via.At, via.Size / 2);
            else
            {
                _obstacles.Add(new([via.At], via.Size / 2, NetClearance(via.Net)));
                if (via.Drill > 0) _obstacles.Add(new([via.At], via.Drill / 2, board.TrackRules.HoleClearance));
            }
        }

        foreach (var footprint in board.Footprints)
        foreach (var pad in footprint.Pads)
        {
            var center = footprint.PadPosition(pad);
            if (pad.HasCopper(track.Layer, footprint.Layer))
            {
                var shape = PadShapeAt(pad, center);
                if (SameNet(pad.Net))
                {
                    if (Gap([track.Start], shape) <= track.Width / 2 + Epsilon) anchors.Add(track.Start);
                    if (Gap([track.End], shape) <= track.Width / 2 + Epsilon) anchors.Add(track.End);
                    if (Gap(original, shape) <= track.Width / 2 + Epsilon &&
                        Gap([track.Start], shape) > track.Width / 2 + Epsilon &&
                        Gap([track.End], shape) > track.Width / 2 + Epsilon)
                        anchors.Add(center);
                }
                else _obstacles.Add(shape with
                {
                    Clearance = Math.Max(NetClearance(pad.Net), pad.Clearance ?? footprint.Clearance ?? 0)
                });
            }
            if (pad.Drill > 0 && pad.Type != PadType.SMD && !SameNet(pad.Net))
            {
                var drillCenter = center + Rotate(pad.DrillOffset, -pad.Angle);
                var hole = Capsule(drillCenter, pad.Drill, pad.DrillHeight > 0 ? pad.DrillHeight : pad.Drill, -pad.Angle);
                _obstacles.Add(hole with { Clearance = board.TrackRules.HoleClearance });
            }
        }

        foreach (var zone in board.Zones.Where(zone => zone.IsOnLayer(track.Layer)))
        {
            if (zone.TracksProhibited && zone.Polygon.Count >= 3)
                _obstacles.Add(new(zone.Polygon.ToArray(), 0, 0, Polygon: true));
            if (!zone.Filled) continue;
            foreach (var fill in zone.Fills.Where(fill => fill.Layer == track.Layer && fill.Points.Length >= 3))
            {
                var shape = new Obstacle(fill.Points, 0, zone.Clearance, Polygon: true);
                if (!SameNet(zone.Net)) _obstacles.Add(shape);
                else
                {
                    if (Gap([track.Start], shape) <= track.Width / 2) anchors.Add(track.Start);
                    if (Gap([track.End], shape) <= track.Width / 2) anchors.Add(track.End);
                }
            }
        }

        foreach (var line in board.GLines)
            AddGraphic(line.Layer, [line.Start, line.End], line.Width, filled: false);
        foreach (var path in board.GPaths)
            AddGraphic(path.Layer, path.Vertices.ToArray(), path.Width, path.Filled);
        foreach (var circle in board.GCircles.Where(circle => circle.Layer == PcbLayer.EdgeCuts || circle.Layer == track.Layer))
        {
            var points = Enumerable.Range(0, 73).Select(index =>
            {
                float angle = index * MathF.PI / 36;
                return circle.Center + new PcbPoint(MathF.Cos(angle) * circle.Radius, MathF.Sin(angle) * circle.Radius);
            }).ToArray();
            AddGraphic(circle.Layer, points, circle.Width, circle.Filled);
        }
        _closedEdge = _edges.Count > 0 && _edges.SelectMany(edge => new[] { edge.Points[0], edge.Points[^1] })
            .GroupBy(point => (MathF.Round(point.X * 1000), MathF.Round(point.Y * 1000))).All(group => group.Count() % 2 == 0);
        _anchors = anchors.Distinct().ToArray();
    }

    private bool SameNet(string net) => Track.Net.Length > 0 && Track.Net == net;

    private float NetClearance(string net) => Math.Max(_board.DesignRuleMinClearance, _board.TrackRules.Clearance(net));

    private void AddGraphic(PcbLayer layer, PcbPoint[] points, float width, bool filled)
    {
        if (points.Length < 2) return;
        if (layer == PcbLayer.EdgeCuts) _edges.Add(new(points, width / 2, _board.TrackRules.EdgeClearance));
        else if (layer == Track.Layer) _obstacles.Add(new(points, width / 2, 0, filled && points.Length >= 3));
    }

    public void Update(PcbPoint delta)
    {
        if (_lastDelta == delta) return;
        _lastDelta = delta;
        PreviewTracks = null;
        Error = null;
        if (delta == default) return;

        bool branch = _anchors.Any(point => point != Track.Start && point != Track.End);
        var start = Track.Start + (_moveStart ? delta : default);
        var end = Track.End + (_moveEnd ? delta : default);
        for (int style = 0; style < 4; style++)
        {
            var tracks = new List<PcbTrack>();
            if (start.DistanceTo(end) < Epsilon)
            {
                Error = "배선 길이가 너무 짧습니다.";
                return;
            }
            tracks.Add(new PcbTrack
            {
                Start = start, End = end, Width = Track.Width, Layer = Track.Layer, Net = Track.Net,
                Mid = Track.Mid is { } middle ? middle + delta : null,
                ArcVertices = Track.ArcVertices?.Select(point => point + delta).ToArray(), Selected = true
            });

            void Join(PcbPoint a, PcbPoint b, bool diagonalFirst)
            {
                var diff = b - a;
                float diagonal = Math.Min(Math.Abs(diff.X), Math.Abs(diff.Y));
                var offset = new PcbPoint(Math.Sign(diff.X) * diagonal, Math.Sign(diff.Y) * diagonal);
                var elbow = diagonalFirst ? a + offset : b - offset;
                Add(a, elbow);
                Add(elbow, b);
            }
            void Add(PcbPoint a, PcbPoint b)
            {
                if (a.DistanceTo(b) >= Epsilon)
                    tracks.Add(new PcbTrack { Uuid = Guid.NewGuid().ToString("D"),
                        Start = a, End = b, Width = Track.Width, Layer = Track.Layer, Net = Track.Net,
                        MaskOpening = Track.MaskOpening, MaskExpansion = Track.MaskExpansion, Selected = true });
            }

            if (_anchors.Contains(Track.Start)) Join(Track.Start, start, (style & 1) != 0);
            if (_anchors.Contains(Track.End)) Join(Track.End, end, (style & 2) != 0);
            Error = branch ? "이 구간의 중간 접속을 먼저 별도 배선 구간으로 나누세요." :
                Track.Width + Epsilon < _board.TrackRules.MinimumWidth ? "프로젝트의 최소 배선 폭보다 좁습니다." :
                tracks.Select(Points).Select(Validate).FirstOrDefault(error => error != null);
            if (Error == null)
            {
                PreviewTracks = tracks;
                return;
            }
            PreviewTracks ??= tracks.Select(track => new PcbTrack
            {
                Start = track.Start, End = track.End, Width = track.Width, Layer = track.Layer,
                ArcVertices = track.ArcVertices, DragConflict = true
            }).ToArray();
        }
    }

    internal string? ValidateWidth() => Track.Width + Epsilon < _board.TrackRules.MinimumWidth
        ? "프로젝트의 최소 배선 폭보다 좁습니다." : Validate(Points(Track));

    private string? Validate(PcbPoint[] points)
    {
        if (_obstacles.Any(obstacle => TooClose(points, obstacle, _clearance)))
            return "배선·비아·패드·동판 간격 또는 금지 영역 조건에 위반됩니다.";
        if (_edges.Any(edge => TooClose(points, edge, 0)) ||
            _closedEdge && points.Any(point => !InsideBoard(point)))
            return "기판 가장자리 간격 조건에 위반됩니다.";
        return null;
    }

    private bool InsideBoard(PcbPoint point)
    {
        bool inside = false;
        foreach (var edge in _edges)
            for (int i = 1; i < edge.Points.Length; i++)
                if (CrossesRay(point, edge.Points[i - 1], edge.Points[i])) inside = !inside;
        return inside;
    }

    private bool TooClose(PcbPoint[] points, Obstacle obstacle, float clearance)
    {
        float required = Math.Max(clearance, obstacle.Clearance) + Track.Width / 2 + obstacle.Radius;
        // Reject distant geometry before doing pairwise segment checks.
        if (points.Max(p => p.X) + required < obstacle.Bounds.Left ||
            obstacle.Bounds.Right + required < points.Min(p => p.X) ||
            points.Max(p => p.Y) + required < obstacle.Bounds.Top ||
            obstacle.Bounds.Bottom + required < points.Min(p => p.Y)) return false;
        return Gap(points, obstacle) + obstacle.Radius < required - Epsilon;
    }

    private static float Gap(PcbPoint[] points, Obstacle obstacle)
    {
        if (obstacle.Polygon && points.Any(point => Contains(obstacle.Points, point))) return -obstacle.Radius;
        return Distance(points, obstacle.Points, obstacle.Polygon) - obstacle.Radius;
    }

    private static PcbPoint[] Points(PcbTrack track) =>
        track.ArcVertices is { Count: > 1 } arc ? arc.ToArray() : [track.Start, track.End];

    private static Obstacle PadShapeAt(PcbPad pad, PcbPoint center)
    {
        if (pad.Shape is PadShape.Round or PadShape.Oval)
            return Capsule(center, pad.Size.Width, pad.Size.Height, -pad.Angle);
        float w = pad.Size.Width / 2, h = pad.Size.Height / 2;
        PcbPoint[] corners = [new(-w, -h), new(w, -h), new(w, h), new(-w, h)];
        return new(corners.Select(point => center + Rotate(point, -pad.Angle)).ToArray(), 0, 0, Polygon: true);
    }

    private static Obstacle Capsule(PcbPoint center, float width, float height, float angle)
    {
        var delta = Rotate(new(Math.Max(0, width - height) / 2, Math.Max(0, height - width) / 2), angle);
        return new([center - delta, center + delta], Math.Min(width, height) / 2, 0);
    }

    private static PcbPoint Rotate(PcbPoint point, float angle)
    {
        var (sin, cos) = MathF.SinCos(angle * MathF.PI / 180);
        return new(point.X * cos - point.Y * sin, point.X * sin + point.Y * cos);
    }

    private static bool CrossesRay(PcbPoint p, PcbPoint a, PcbPoint b) =>
        (a.Y > p.Y) != (b.Y > p.Y) && p.X < a.X + (p.Y - a.Y) * (b.X - a.X) / (b.Y - a.Y);

    private static bool Contains(PcbPoint[] polygon, PcbPoint point)
    {
        bool inside = false;
        for (int i = 0; i < polygon.Length; i++)
            if (CrossesRay(point, polygon[i], polygon[(i + 1) % polygon.Length])) inside = !inside;
        return inside;
    }

    private static float Distance(PcbPoint[] first, PcbPoint[] second, bool closed = false)
    {
        float distance = float.PositiveInfinity;
        for (int i = 0; i < Math.Max(1, first.Length - 1); i++)
        for (int j = 0; j < Math.Max(1, closed ? second.Length : second.Length - 1); j++)
        {
            var a = first[i];
            var b = first[Math.Min(i + 1, first.Length - 1)];
            var c = second[j];
            var d = second[(j + 1) % second.Length];
            if (Cross(a, b, c) * Cross(a, b, d) < 0 && Cross(c, d, a) * Cross(c, d, b) < 0)
                return 0;
            distance = Math.Min(distance, Math.Min(Math.Min(PointDistance(a, c, d), PointDistance(b, c, d)),
                Math.Min(PointDistance(c, a, b), PointDistance(d, a, b))));
        }
        return distance;
    }

    private static float Cross(PcbPoint a, PcbPoint b, PcbPoint c) =>
        (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);

    private static float PointDistance(PcbPoint p, PcbPoint a, PcbPoint b)
    {
        var delta = b - a;
        float lengthSquared = delta.X * delta.X + delta.Y * delta.Y;
        if (lengthSquared == 0) return p.DistanceTo(a);
        float t = Math.Clamp(((p.X - a.X) * delta.X + (p.Y - a.Y) * delta.Y) / lengthSquared, 0, 1);
        return p.DistanceTo(a + new PcbPoint(delta.X * t, delta.Y * t));
    }

    public IReadOnlyList<PcbTrack> Commit()
    {
        if (Error != null || PreviewTracks is not { Count: > 0 } tracks) return [];
        var main = tracks[0];
        Track.Start = main.Start;
        Track.End = main.End;
        Track.Mid = main.Mid;
        Track.ArcVertices = main.ArcVertices;
        var extras = tracks.Skip(1).ToArray();
        _board.Tracks.AddRange(extras);
        return extras;
    }
}
