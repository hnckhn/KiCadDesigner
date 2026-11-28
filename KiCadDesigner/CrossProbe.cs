using KiCadDesigner.Controls;
using KiCadDesigner.PCB;
using KiCadDesigner.Schematic;

namespace KiCadDesigner;

public partial class MainForm
{
    private int _lastDesignTab = -1;

    private void CrossProbeAfterTabChange(int tab)
    {
        if (tab is not (0 or 1) || tab == _lastDesignTab) return;
        int previous = _lastDesignTab;
        _lastDesignTab = tab;
        if (previous < 0 || _activeSheet == null || _activeBoard == null) return;

        if (tab == 1 && _schCanvas.ProbeSelection.Count == 0)
        {
            _pcbCanvas.SetCrossProbe([], [], []);
            return;
        }
        if (tab == 0 && _pcbCanvas.Selection.Count == 0)
        {
            _schCanvas.SetCrossProbe([], []);
            return;
        }

        var sheet = _schCanvas.Sheet;
        var board = _pcbCanvas.Board;
        var paths = board.Footprints.Where(fp => !string.IsNullOrEmpty(fp.SchematicPath))
            .ToLookup(fp => fp.SchematicPath!.Split('/').Last(), StringComparer.OrdinalIgnoreCase);
        var references = board.Footprints.ToLookup(fp => fp.Reference, StringComparer.OrdinalIgnoreCase);
        var units = sheet.Components.ToLookup(symbol => (symbol.Reference, symbol.LibId));
        bool sameName = _activeBoard.Path is { } pcbPath && _activeSheet.Path is { } schPath &&
            string.Equals(Path.ChangeExtension(pcbPath, null), Path.ChangeExtension(schPath, null), StringComparison.OrdinalIgnoreCase);

        PcbFootprint? Footprint(SchComponent symbol)
        {
            if (!symbol.OnBoard || string.IsNullOrWhiteSpace(symbol.Reference) || symbol.Reference.EndsWith('?')) return null;
            var linked = paths[symbol.Uuid].ToArray();
            if (linked.Length == 1) return linked[0];
            if (linked.Length > 1) return Unique(linked.Where(fp => fp.Reference.Equals(symbol.Reference, StringComparison.OrdinalIgnoreCase)));
            if (symbol.Def?.UnitCount > 1 && Unique(units[(symbol.Reference, symbol.LibId)]
                .SelectMany(other => paths[other.Uuid]).Where(fp => fp.Reference == symbol.Reference).Distinct()) is { } sibling)
                return sibling;
            return Unique(references[symbol.Reference].Where(fp => !fp.BoardOnly &&
                (sameName || symbol.Footprint.Length > 0 &&
                    string.Equals(FootprintName(symbol.Footprint), FootprintName(fp.LibId), StringComparison.OrdinalIgnoreCase))));
        }
        static string FootprintName(string id) => id[(id.LastIndexOf(':') + 1)..];

        var pinLinks = new List<(SchComponent Symbol, SchPoint At, PcbPad Pad)>();
        var linkedSymbols = new List<(SchComponent Symbol, PcbFootprint Footprint)>();
        foreach (var symbol in sheet.Components)
        {
            var fp = Footprint(symbol);
            if (fp == null) continue;
            linkedSymbols.Add((symbol, fp));
            if (symbol.Def == null) continue;
            foreach (var (pin, point) in symbol.Def.Pins.Zip(symbol.PinPositions()))
                foreach (var pad in fp.Pads.Where(pad => pad.Number == pin.Number))
                    pinLinks.Add((symbol, point, pad));
        }

        if (tab == 1)
        {
            var selection = _schCanvas.ProbeSelection;
            var linked = linkedSymbols.Where(link => selection.Contains(link.Symbol)).Select(link => link.Footprint).ToHashSet();
            var pads = new HashSet<PcbPad>();
            if (_schCanvas.ProbePin is { } pin && selection.Count == 1)
            {
                pads.UnionWith(pinLinks.Where(link => ReferenceEquals(link.Symbol, pin.Symbol) &&
                    link.Pad.Number == pin.Number).Select(link => link.Pad));
                if (pads.Count > 0) linked.Clear();
            }
            var nets = new HashSet<string>(StringComparer.Ordinal);
            if (selection.Any(item => item is SchWire or SchLabel or SchJunction))
            {
                var network = new ProbeNetwork(sheet);
                var connected = network.Expand(selection);
                nets.UnionWith(pinLinks.Where(link => network.Touches(connected, link.At))
                    .Select(link => link.Pad.Net).Where(net => net.Length > 0));
                nets.UnionWith(connected.OfType<SchLabel>().Where(label => label.Kind == LabelKind.Global)
                    .Select(label => label.Text).Where(name => board.DeclaredNets.Contains(name) ||
                        board.Tracks.Any(track => track.Net == name)));
            }
            _pcbCanvas.SetCrossProbe(linked, pads, nets);
            if (linked.Count + pads.Count + nets.Count > 0)
                UpdateStatus($"회로도 → PCB · 풋프린트 {linked.Count} · 패드 {pads.Count} · 넷 {nets.Count}");
        }
        else
        {
            var targets = new HashSet<SchItem>();
            var pins = new HashSet<SchPoint>();
            var netNames = new HashSet<string>(StringComparer.Ordinal);
            foreach (var item in _pcbCanvas.Selection)
            {
                var footprint = item as PcbFootprint ?? _pcbCanvas.OwnerOf(item);
                if (item is PcbPad pad)
                {
                    var hits = pinLinks.Where(link => ReferenceEquals(link.Pad, pad)).ToArray();
                    foreach (var hit in hits) pins.Add(hit.At);
                    if (hits.Length == 0 && footprint != null)
                        targets.UnionWith(linkedSymbols.Where(link => ReferenceEquals(link.Footprint, footprint)).Select(link => link.Symbol));
                }
                else if (footprint != null)
                    targets.UnionWith(linkedSymbols.Where(link => ReferenceEquals(link.Footprint, footprint)).Select(link => link.Symbol));
                else if ((item switch { PcbTrack track => track.Net, PcbVia via => via.Net, PcbZone zone => zone.Net, _ => "" })
                    is { Length: > 0 } net) netNames.Add(net);
            }
            if (netNames.Count > 0)
            {
                var network = new ProbeNetwork(sheet);
                var netPins = pinLinks.Where(link => netNames.Contains(link.Pad.Net)).Select(link => link.At).ToArray();
                pins.UnionWith(netPins);
                var seeds = sheet.Labels.Where(label => label.Kind == LabelKind.Global && netNames.Contains(label.Text))
                    .Cast<SchItem>().Concat(netPins.SelectMany(network.At));
                targets.UnionWith(network.Expand(seeds));
            }
            _schCanvas.SetCrossProbe(targets, pins);
            if (targets.Count + pins.Count > 0)
                UpdateStatus($"PCB → 현재 회로도 · 객체 {targets.Count} · 핀 {pins.Count}");
        }
    }

    private static T? Unique<T>(IEnumerable<T> items) where T : class =>
        items.Take(2).ToArray() is [var only] ? only : null;

    private sealed class ProbeNetwork
    {
        private readonly SchWire[] _wires;
        private readonly ILookup<(int, int), SchItem> _anchors;
        private readonly ILookup<(LabelKind, string), SchLabel> _names;
        private readonly ILookup<SchWire, SchPoint> _interior;
        private readonly Dictionary<(int, int), SchWire[]> _wireCache = new();

        internal ProbeNetwork(SchSheet sheet)
        {
            _wires = sheet.Wires.Where(wire => !wire.IsBus && !wire.IsBusEntry).ToArray();
            _anchors = _wires.SelectMany(wire => new[] { (wire.Start, (SchItem)wire), (wire.End, (SchItem)wire) })
                .Concat(sheet.Labels.Select(label => (label.At, (SchItem)label)))
                .Concat(sheet.Junctions.Select(junction => (junction.At, (SchItem)junction)))
                .ToLookup(entry => ConnectedWireDrag.Key(entry.Item1), entry => entry.Item2);
            _names = sheet.Labels.ToLookup(label => (label.Kind, label.Text));
            _interior = sheet.Labels.Select(label => label.At).Concat(sheet.Junctions.Select(junction => junction.At))
                .Distinct().SelectMany(point => WiresAt(point).Select(wire => (wire, point)))
                .ToLookup(entry => entry.wire, entry => entry.point);
        }

        private SchWire[] WiresAt(SchPoint point)
        {
            var key = ConnectedWireDrag.Key(point);
            if (!_wireCache.TryGetValue(key, out var wires))
                _wireCache[key] = wires = _wires.Where(wire => ConnectedLabelDrag.On(wire.Start, wire.End, point)).ToArray();
            return wires;
        }

        internal IEnumerable<SchItem> At(SchPoint point) =>
            _anchors[ConnectedWireDrag.Key(point)].Concat(WiresAt(point));

        internal bool Touches(HashSet<SchItem> items, SchPoint point) =>
            _anchors[ConnectedWireDrag.Key(point)].Any(items.Contains) ||
            items.OfType<SchWire>().Any(wire => ConnectedLabelDrag.On(wire.Start, wire.End, point));

        internal HashSet<SchItem> Expand(IEnumerable<SchItem> seeds)
        {
            var visited = new HashSet<SchItem>();
            var pending = new Queue<SchItem>(seeds);
            while (pending.TryDequeue(out var item))
            {
                if (!visited.Add(item)) continue;
                IEnumerable<SchItem> next = item switch
                {
                    SchWire wire when !wire.IsBus && !wire.IsBusEntry => _anchors[ConnectedWireDrag.Key(wire.Start)]
                        .Concat(_anchors[ConnectedWireDrag.Key(wire.End)]).Concat(_interior[wire].SelectMany(At)),
                    SchLabel label => At(label.At).Concat(_names[(label.Kind, label.Text)]),
                    SchJunction junction => At(junction.At),
                    _ => []
                };
                foreach (var neighbor in next) if (!visited.Contains(neighbor)) pending.Enqueue(neighbor);
            }
            return visited;
        }
    }
}
