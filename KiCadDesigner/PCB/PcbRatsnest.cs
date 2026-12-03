namespace KiCadDesigner.PCB;

internal static class PcbRatsnest
{
    internal sealed record Connection(string Net, PcbPoint Start, PcbPoint End, PcbLayer[] Layers);
    private sealed record Contact(PcbLayer[] Layers, PcbCopperShape Shape, PcbPoint[] Anchors);
    private sealed record Island((PcbLayer[] Layers, PcbPoint Point)[] Anchors);

    internal sealed class FootprintMove
    {
        private sealed record Target(PcbLayer[] Layers, IReadOnlyList<PcbPoint> Points);
        private readonly PcbFootprint _footprint;
        private readonly (PcbPad Pad, PcbLayer[] Layers)[] _pads;
        private readonly ILookup<string, Target> _targets;
        private readonly HashSet<(string Net, PcbPoint Point)> _originalAnchors;

        internal FootprintMove(PcbBoard board, PcbFootprint footprint)
        {
            _footprint = footprint;
            var stack = board.CopperStack();
            _pads = footprint.Pads.Where(pad => pad.Type != PadType.NPTH && !string.IsNullOrWhiteSpace(pad.Net))
                .Select(pad => (Pad: pad, Layers: stack.Where(layer => pad.HasCopper(layer, footprint.Layer)).ToArray()))
                .Where(item => item.Layers.Length != 0).ToArray();
            _originalAnchors = _pads.Select(item => (item.Pad.Net, footprint.PadPosition(item.Pad))).ToHashSet();
            var nets = _pads.Select(item => item.Pad.Net).ToHashSet(StringComparer.Ordinal);
            var pads = board.Footprints.Where(other => !ReferenceEquals(other, footprint))
                .SelectMany(other => other.Pads.Where(pad => pad.Type != PadType.NPTH && nets.Contains(pad.Net))
                    .Select(pad => (pad.Net, Target: new Target(
                        stack.Where(layer => pad.HasCopper(layer, other.Layer)).ToArray(), [other.PadPosition(pad)]))));
            var tracks = board.Tracks.Where(track => nets.Contains(track.Net) && stack.Contains(track.Layer))
                .Select(track => (track.Net, Target: new Target([track.Layer], track.ArcVertices ?? [track.Start, track.End])));
            var vias = board.Vias.Where(via => nets.Contains(via.Net))
                .Select(via => (via.Net, Target: new Target(stack.Where(via.ConnectsLayer).ToArray(), [via.At])));
            _targets = pads.Concat(tracks).Concat(vias).Where(item => item.Target.Layers.Length != 0)
                .ToLookup(item => item.Net, item => item.Target, StringComparer.Ordinal);
        }

        internal bool Replaces(Connection line) =>
            _originalAnchors.Contains((line.Net, line.Start)) || _originalAnchors.Contains((line.Net, line.End));

        internal IEnumerable<Connection> Connections(Func<PcbLayer, bool>? layerVisible = null)
        {
            foreach (var (pad, layers) in _pads)
            {
                var from = _footprint.PadPosition(pad);
                float best = float.PositiveInfinity;
                PcbPoint nearest = default;
                Target? target = null;
                bool sourceVisible = layerVisible == null || layers.Any(layerVisible);
                foreach (var candidate in _targets[pad.Net])
                {
                    if (!sourceVisible && !candidate.Layers.Any(layerVisible!)) continue;
                    var points = candidate.Points;
                    if (points.Count == 1) Consider(points[0], candidate);
                    else
                        for (int i = 1; i < points.Count; i++)
                        {
                            var start = points[i - 1];
                            var edge = points[i] - start;
                            var relative = from - start;
                            float lengthSquared = edge.X * edge.X + edge.Y * edge.Y;
                            float fraction = lengthSquared > 0
                                ? Math.Clamp((edge.X * relative.X + edge.Y * relative.Y) / lengthSquared, 0, 1) : 0;
                            Consider(start + new PcbPoint(edge.X * fraction, edge.Y * fraction), candidate);
                        }
                }
                if (target != null && best > .000001f)
                    yield return new(pad.Net, from, nearest, layers.Union(target.Layers).ToArray());

                void Consider(PcbPoint point, Target candidate)
                {
                    var delta = point - from;
                    float distance = delta.X * delta.X + delta.Y * delta.Y;
                    if (distance >= best) return;
                    best = distance;
                    nearest = point;
                    target = candidate;
                }
            }
        }
    }

    internal static IEnumerable<string> Names(PcbBoard board) =>
        board.DeclaredNets.Concat(board.Tracks.Select(item => item.Net)).Concat(board.Vias.Select(item => item.Net))
            .Concat(board.Footprints.SelectMany(item => item.Pads.Select(pad => pad.Net)))
            .Concat(board.Zones.Select(item => item.Net)).Where(net => !string.IsNullOrWhiteSpace(net)).Distinct();

    internal static IReadOnlyList<Connection> Build(PcbBoard board)
    {
        var stack = board.CopperStack();
        var pads = board.Footprints.SelectMany(fp => fp.Pads.Where(pad => pad.Type != PadType.NPTH && pad.Net.Length > 0)
            .Select(pad => (pad.Net, Contact: new Contact(stack.Where(layer => pad.HasCopper(layer, fp.Layer)).ToArray(),
                PcbCopperShape.Pad(fp, pad), [fp.PadPosition(pad)])))).ToLookup(item => item.Net);
        var tracks = board.Tracks.Where(track => stack.Contains(track.Layer) && track.Net.Length > 0).ToLookup(item => item.Net);
        var vias = board.Vias.Where(via => via.Net.Length > 0).ToLookup(item => item.Net);
        var zones = board.Zones.Where(zone => zone.Filled && !zone.NeedsRefill && zone.IsCopperZone).ToLookup(zone => zone.Net);
        var result = new List<Connection>();
        foreach (var group in pads)
        {
            var terminals = group.Select(item => item.Contact).Where(item => item.Layers.Length != 0).ToArray();
            if (terminals.Length < 2) continue;
            var contacts = terminals
                .Concat(tracks[group.Key].Select(track => new Contact([track.Layer], PcbCopperShape.Track(track), [track.Start, track.End])))
                .Concat(vias[group.Key].Select(via => new Contact(stack.Where(via.ConnectsLayer).ToArray(),
                    PcbCopperShape.Via(via), [via.At])))
                .Concat(zones[group.Key].SelectMany(zone => zone.Fills)
                    .Where(fill => stack.Contains(fill.Layer) && fill.Points.Length >= 3)
                    .Select(fill => new Contact([fill.Layer], PcbCopperShape.Fill(fill), []))).ToArray();

            var components = new Components(contacts.Length);
            foreach (var layer in stack)
            {
                var onLayer = Enumerable.Range(0, contacts.Length).Where(index => contacts[index].Layers.Contains(layer))
                    .OrderBy(index => contacts[index].Shape.Bounds.Left).ToArray();
                for (int i = 0; i < onLayer.Length; i++)
                {
                    int first = onLayer[i];
                    var shape = contacts[first].Shape;
                    for (int j = i + 1; j < onLayer.Length; j++)
                    {
                        int second = onLayer[j];
                        var other = contacts[second].Shape;
                        if ((double)other.Bounds.Left - shape.Bounds.Right > 0.000001) break;
                        if (components.Root(first) != components.Root(second) && shape.Touches(other))
                            components.Join(first, second);
                    }
                }
            }

            var connected = Enumerable.Range(0, terminals.Length).Select(components.Root).ToHashSet();
            if (connected.Count < 2) continue;
            var islands = contacts.Select((contact, index) => (Contact: contact, Root: components.Root(index)))
                .Where(item => connected.Contains(item.Root)).GroupBy(item => item.Root)
                .Select(island => new Island(island.SelectMany(item => item.Contact.Anchors
                    .Select(point => (item.Contact.Layers, point))).DistinctBy(anchor =>
                        (anchor.point, anchor.Layers.Aggregate(0u, (mask, layer) => mask | (1u << (int)layer)))).ToArray())).ToArray();
            AddUnconnectedLines(group.Key, islands, result);
        }
        return result;
    }

    private static void AddUnconnectedLines(string net, Island[] islands, List<Connection> result)
    {
        var attached = new bool[islands.Length];
        var distances = Enumerable.Repeat(float.PositiveInfinity, islands.Length).ToArray();
        var nearest = new Connection?[islands.Length];
        int next = 0;
        for (int count = 0; count < islands.Length; count++)
        {
            int current = next;
            attached[current] = true;
            if (nearest[current] is { } connection) result.Add(connection);
            float closest = float.PositiveInfinity;
            for (int target = 0; target < islands.Length; target++)
            {
                if (attached[target]) continue;
                foreach (var a in islands[current].Anchors)
                foreach (var b in islands[target].Anchors)
                {
                    float distance = a.Point.DistanceTo(b.Point);
                    if (distance >= distances[target]) continue;
                    distances[target] = distance;
                    nearest[target] = new(net, a.Point, b.Point, a.Layers.Union(b.Layers).ToArray());
                }
                if (distances[target] < closest)
                {
                    closest = distances[target];
                    next = target;
                }
            }
        }
    }

    private sealed class Components(int count)
    {
        private readonly int[] _parents = Enumerable.Range(0, count).ToArray();
        public int Root(int index)
        {
            while (_parents[index] != index)
            {
                _parents[index] = _parents[_parents[index]];
                index = _parents[index];
            }
            return index;
        }
        public void Join(int first, int second) => _parents[Root(first)] = Root(second);
    }
}
