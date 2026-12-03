namespace KiCadDesigner.PCB;

internal static class PcbRouteLoopRemoval
{
    internal static int Remove(PcbBoard board, IReadOnlyList<PcbTrack> latest)
    {
        if (latest.Count == 0) return 0;
        var retained = latest.ToHashSet();
        int removed = 0;
        for (int first = 0; first < latest.Count;)
        {
            var track = latest[first];
            int last = first;
            float width = track.Width;
            while (last + 1 < latest.Count && latest[last + 1].Layer == track.Layer &&
                latest[last + 1].Net == track.Net && Same(latest[last].End, latest[last + 1].Start))
            {
                last++;
                width = Math.Min(width, latest[last].Width);
            }
            if (!string.IsNullOrWhiteSpace(track.Net) && !Same(track.Start, latest[last].End))
            {
                var route = latest.Skip(first).Take(last - first + 1).ToArray();
                var contacts = RouteContacts(board, route, retained);
                removed += RemovePath(board, retained, track.Layer, track.Net, contacts[0], contacts[^1], width);
                for (int i = 1; i < contacts.Length && contacts.Length > 2; i++)
                    removed += RemovePath(board, retained, track.Layer, track.Net, contacts[i - 1], contacts[i], width);
            }
            first = last + 1;
        }
        return removed;
    }

    private static PcbPoint[] RouteContacts(PcbBoard board, PcbTrack[] route, HashSet<PcbTrack> retained)
    {
        var existing = board.Tracks.Where(track => track.Layer == route[0].Layer &&
            track.Net == route[0].Net && !retained.Contains(track)).ToArray();
        var contacts = new List<PcbPoint> { route[0].Start };
        for (int i = 0; i < route.Length; i++)
        {
            var line = route[i];
            var along = new List<(float Position, PcbPoint Point)>();
            foreach (var old in existing)
            {
                if (!PcbCopperShape.Overlaps(line.BoundingBox, old.BoundingBox)) continue;
                if (line.Mid == null && line.ArcVertices == null)
                {
                    AddProjection(old.Start, old.Width);
                    AddProjection(old.End, old.Width);
                    if (old.Mid == null && old.ArcVertices == null &&
                        Crossing(line, old) is { } crossing) along.Add(crossing);
                }
                if (old.HitTest(line.End, line.Width / 2)) along.Add((1f, line.End));
            }
            foreach (var contact in along.OrderBy(contact => contact.Position))
                if (!Same(contacts[^1], contact.Point)) contacts.Add(contact.Point);

            void AddProjection(PcbPoint point, float oldWidth)
            {
                if (Projection(line, point) is not { } projection || projection.Position is <= 0 or >= 1 ||
                    projection.Point.DistanceTo(point) > (oldWidth + line.Width) / 2 + .000001f) return;
                along.Add(projection);
            }
        }
        if (!Same(contacts[^1], route[^1].End)) contacts.Add(route[^1].End);
        return contacts.ToArray();
    }

    private static (float Position, PcbPoint Point)? Projection(PcbTrack track, PcbPoint point)
    {
        var v = track.End - track.Start;
        var delta = point - track.Start;
        float square = v.X * v.X + v.Y * v.Y;
        if (square <= .000001f) return null;
        float fraction = (delta.X * v.X + delta.Y * v.Y) / square;
        return (fraction, track.Start + new PcbPoint(v.X * fraction, v.Y * fraction));
    }

    private static (float Position, PcbPoint Point)? Crossing(PcbTrack first, PcbTrack second)
    {
        var r = first.End - first.Start;
        var s = second.End - second.Start;
        var delta = second.Start - first.Start;
        float cross = r.X * s.Y - r.Y * s.X;
        if (Math.Abs(cross) < .000001f) return null;
        float t = (delta.X * s.Y - delta.Y * s.X) / cross;
        float u = (delta.X * r.Y - delta.Y * r.X) / cross;
        return t is > 0 and < 1 && u is >= 0 and <= 1
            ? (t, first.Start + new PcbPoint(r.X * t, r.Y * t)) : null;
    }

    private static int RemovePath(PcbBoard board, HashSet<PcbTrack> retained, PcbLayer layer,
        string net, PcbPoint start, PcbPoint end, float width)
    {
        var existing = board.Tracks.Where(track => track.Layer == layer && track.Net == net && !retained.Contains(track)).ToArray();
        var pads = board.Footprints.SelectMany(footprint => footprint.Pads
            .Where(pad => pad.Net == net && pad.Type != PadType.NPTH && pad.HasCopper(layer, footprint.Layer))
            .Select(pad => PcbCopperShape.Pad(footprint, pad)));
        var vias = board.Vias.Where(via => via.Net == net && via.ConnectsLayer(layer)).Select(PcbCopperShape.Via);
        var terminals = pads.Concat(vias).ToArray();
        var startCopper = PcbCopperShape.Endpoint(start, width);
        var endCopper = PcbCopperShape.Endpoint(end, width);
        var startTerminals = terminals.Where(shape => shape.Touches(startCopper)).ToArray();
        var endTerminals = terminals.Where(shape => shape.Touches(endCopper)).ToArray();
        if (startTerminals.Intersect(endTerminals).Any()) return 0;

        // Pad and via contacts on the same copper island can have different centerline vertices.
        var startNodes = new HashSet<(long, long)> { Key(start) };
        var endNodes = new HashSet<(long, long)> { Key(end) };
        var adjacency = new Dictionary<(long X, long Y), List<(PcbTrack Track, (long X, long Y) Other)>>();
        var splitTracks = new Dictionary<PcbTrack, PcbTrack[]>();
        var parents = new Dictionary<PcbTrack, PcbTrack>();
        foreach (var track in existing)
        {
            if (track.Locked) continue;
            var pieces = SplitAtTerminals(track, start, end, width);
            if (pieces.Length > 1) splitTracks.Add(track, pieces);
            foreach (var piece in pieces)
            {
                parents.Add(piece, track);
                AddTerminalNodes(piece.Start, piece.Width);
                AddTerminalNodes(piece.End, piece.Width);
                Add(Key(piece.Start), Key(piece.End), piece);
                Add(Key(piece.End), Key(piece.Start), piece);
            }
        }

        if (startNodes.Overlaps(endNodes)) return 0;
        var previous = new Dictionary<(long, long), (PcbTrack Track, (long, long) Node)>();
        var visited = new HashSet<(long, long)>(startNodes);
        var pending = new Queue<(long, long)>(startNodes);
        (long, long)? endNode = null;
        while (pending.TryDequeue(out var node))
        {
            if (endNodes.Contains(node))
            {
                endNode = node;
                break;
            }
            if (adjacency.TryGetValue(node, out var edges))
                foreach (var (track, other) in edges)
                    if (visited.Add(other))
                    {
                        previous[other] = (track, node);
                        pending.Enqueue(other);
                    }
        }

        if (endNode is not { } completed) return 0;
        var oldPath = new HashSet<PcbTrack>();
        for (var node = completed; !startNodes.Contains(node);)
        {
            var (track, parent) = previous[node];
            oldPath.Add(track);
            node = parent;
        }

        // Keep any path that feeds a branch, a pad, or a via outside the two
        // replacement terminals. Copper overlap can occur between vertices.
        var shapes = oldPath.Select(PcbCopperShape.Track).ToArray();
        var replacedTracks = oldPath.Select(piece => parents[piece]).ToHashSet();
        var bounds = shapes.Select(shape => shape.Bounds).Aggregate(RectangleF.Union);
        bool AtTerminal(PcbPoint point, float size) => Same(point, start) || Same(point, end) ||
            PcbCopperShape.Endpoint(point, size).Touches(startCopper) || PcbCopperShape.Endpoint(point, size).Touches(endCopper) ||
            TouchesTerminal(point, size, startTerminals) || TouchesTerminal(point, size, endTerminals);
        bool Touches(PcbCopperShape shape) => shapes.Any(old => shape.Touches(old));
        foreach (var track in existing)
        {
            if (replacedTracks.Contains(track) || AtTerminal(track.Start, track.Width) || AtTerminal(track.End, track.Width) ||
                !PcbCopperShape.Overlaps(bounds, track.BoundingBox)) continue;
            if (Touches(PcbCopperShape.Track(track))) return 0;
        }
        foreach (var terminal in terminals.Except(startTerminals).Except(endTerminals))
            if (PcbCopperShape.Overlaps(bounds, terminal.Bounds) && Touches(terminal)) return 0;

        foreach (var track in replacedTracks)
        {
            board.Remove(track);
            if (!splitTracks.TryGetValue(track, out var pieces)) continue;
            foreach (var piece in pieces)
                if (!oldPath.Contains(piece)) board.Add(piece);
        }
        return replacedTracks.Count;

        void AddTerminalNodes(PcbPoint point, float size)
        {
            var endpoint = PcbCopperShape.Endpoint(point, size);
            if (endpoint.Touches(startCopper) || TouchesTerminal(point, size, startTerminals)) startNodes.Add(Key(point));
            if (endpoint.Touches(endCopper) || TouchesTerminal(point, size, endTerminals)) endNodes.Add(Key(point));
        }

        void Add((long, long) from, (long, long) to, PcbTrack track)
        {
            if (!adjacency.TryGetValue(from, out var edges)) adjacency[from] = edges = [];
            edges.Add((track, to));
        }
    }

    private static bool TouchesTerminal(PcbPoint point, float width, PcbCopperShape[] terminals)
    {
        if (terminals.Length == 0) return false;
        var contact = PcbCopperShape.Endpoint(point, width);
        return terminals.Any(terminal => terminal.Touches(contact));
    }

    private static PcbTrack[] SplitAtTerminals(PcbTrack track, PcbPoint start, PcbPoint end, float width)
    {
        if (track.Mid.HasValue || track.ArcVertices != null) return [track];
        var direction = track.End - track.Start;
        float lengthSquared = direction.X * direction.X + direction.Y * direction.Y;
        if (lengthSquared <= .000001f) return [track];
        var cuts = new List<(float Position, PcbPoint At)> { (0, track.Start), (1, track.End) };
        AddCut(start);
        if (!Same(start, end)) AddCut(end);
        if (cuts.Count == 2) return [track];
        cuts.Sort((a, b) => a.Position.CompareTo(b.Position));
        return cuts.Zip(cuts.Skip(1), (a, b) => new PcbTrack
        {
            Uuid = Guid.NewGuid().ToString("D"), Start = a.At, End = b.At, Width = track.Width,
            Layer = track.Layer, Net = track.Net, MaskOpening = track.MaskOpening, MaskExpansion = track.MaskExpansion
        }).ToArray();

        void AddCut(PcbPoint anchor)
        {
            var relative = anchor - track.Start;
            float t = (relative.X * direction.X + relative.Y * direction.Y) / lengthSquared;
            if (t <= 0 || t >= 1 || Same(anchor, track.Start) || Same(anchor, track.End)) return;
            var onTrack = track.Start + new PcbPoint(direction.X * t, direction.Y * t);
            if (onTrack.DistanceTo(anchor) <= (track.Width + width) / 2 + .000001f &&
                !cuts.Any(cut => Same(cut.At, onTrack))) cuts.Add((t, onTrack));
        }
    }

    private static bool Same(PcbPoint a, PcbPoint b) => Key(a) == Key(b);
    private static (long, long) Key(PcbPoint point) => ((long)Math.Round(point.X * 1000d), (long)Math.Round(point.Y * 1000d));
}

