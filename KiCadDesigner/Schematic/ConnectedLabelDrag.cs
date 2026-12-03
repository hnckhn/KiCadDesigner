namespace KiCadDesigner.Schematic;

internal sealed class ConnectedLabelDrag
{
    private const float Tolerance = 0.001f;
    private readonly SchSheet _sheet;
    private readonly SchLabel _label;
    private readonly SchPoint _origin;
    private readonly SchWire[] _attached;
    private readonly bool _pin;
    private readonly bool _isSymbolPin;
    private readonly bool _bus;
    private readonly bool _junctionRequired;
    private readonly SchStroke _extensionStroke;
    private readonly bool _ambiguous;
    private readonly SchPoint[] _contacts;
    private readonly (SchField Field, SchPoint At)[] _fields;
    private (SchPoint Start, SchPoint End)[] _preview = [];
    private SchWire? _directSplit;

    public ConnectedLabelDrag(SchSheet sheet, SchLabel label, SchPoint[]? stationaryPins = null, bool forceContact = false, bool? bus = null)
    {
        _sheet = sheet;
        _label = label;
        _origin = label.At;
        var candidates = sheet.Wires.Where(w => !w.IsBusEntry && On(w.Start, w.End, _origin)).ToArray();
        var pins = stationaryPins ?? sheet.Components.SelectMany(component => component.PinPositions()).ToArray();
        _isSymbolPin = stationaryPins != null;
        _pin = forceContact || pins.Any(point => Near(point, _origin)) || _isSymbolPin &&
            sheet.Labels.Any(other => Near(other.At, _origin));
        _bus = bus ?? (!_pin && candidates.Length > 0 && candidates.All(w => w.IsBus));
        _attached = candidates.Where(w => w.IsBus == _bus).ToArray();
        _extensionStroke = _attached.FirstOrDefault()?.Stroke ?? new SchStroke();
        bool existingJunction = sheet.Junctions.Any(junction => Near(junction.At, _origin));
        _ambiguous = !existingJunction && _attached.Count(w => !Near(w.Start, _origin) && !Near(w.End, _origin)) > 1;
        int legs = _attached.Sum(w => Near(w.Start, _origin) || Near(w.End, _origin) ? 1 : 2);
        _junctionRequired = !_bus && !existingJunction && legs + (_pin ? 1 : 0) >= 2;
        _contacts = pins.Concat(sheet.Labels.Where(other => other != label).Select(other => other.At))
            .Concat(sheet.Junctions.Select(junction => junction.At)).ToArray();
        _fields = label.Fields.Values.Where(field => field.At.HasValue)
            .Select(field => (field, field.At!.Value)).ToArray();
    }

    public bool Preview(SchPoint delta)
    {
        var target = new SchPoint(_origin.X + delta.X, _origin.Y + delta.Y);
        _preview = [];
        _directSplit = null;
        if (Near(target, _origin) || (!_pin && _attached.Length == 0))
        {
            Place(target);
            return true;
        }
        var direct = _attached.FirstOrDefault(wire => On(wire.Start, wire.End, target));
        if (!_ambiguous && direct != null &&
            !_sheet.Wires.Any(wire => !_attached.Contains(wire) && On(wire.Start, wire.End, target)))
        {
            if (_isSymbolPin && !Near(direct.Start, target) && !Near(direct.End, target))
                _directSplit = direct;
            Place(target);
            return true;
        }
        if (!_ambiguous)
        {
            foreach (var elbow in new[] { new SchPoint(target.X, _origin.Y), new SchPoint(_origin.X, target.Y) })
            {
                var legs = new[] { (Start: _origin, End: elbow), (Start: elbow, End: target) }
                    .Where(leg => !Near(leg.Start, leg.End)).ToArray();
                if (legs.All(CanAdd))
                {
                    _preview = legs;
                    Place(target);
                    return true;
                }
            }
        }
        Place(_origin);
        return false;
    }

    private bool CanAdd((SchPoint Start, SchPoint End) leg)
    {
        if (_contacts.Any(point => !Near(point, _origin) && On(leg.Start, leg.End, point))) return false;
        foreach (var existing in _sheet.Wires)
        {
            if (!Intersects(leg.Start, leg.End, existing.Start, existing.End)) continue;
            if (!Near(leg.Start, _origin) || !_attached.Contains(existing) ||
                On(leg.Start, leg.End, existing.Start) && !Near(existing.Start, _origin) ||
                On(leg.Start, leg.End, existing.End) && !Near(existing.End, _origin) ||
                On(existing.Start, existing.End, leg.End))
                return false;
        }
        return true;
    }

    internal IReadOnlyList<(SchPoint Start, SchPoint End)> PreviewSegments => _preview;
    internal IEnumerable<SchWire> WiresToSplit => _directSplit != null ? [_directSplit] : _preview.Length == 0 ? [] :
        _attached.Where(wire => !Near(wire.Start, _origin) && !Near(wire.End, _origin));

    public void Draw(Graphics graphics, SchViewTransform view)
    {
        foreach (var leg in _preview)
            new SchWire { Start = leg.Start, End = leg.End, IsBus = _bus, Stroke = _extensionStroke }.Draw(graphics, view);
    }

    public void Cancel() => Place(_origin);

    internal SchPoint SplitPoint => _directSplit != null ? _label.At : _origin;

    public (Action Undo, Action Redo)? Commit(bool splitWires = true)
    {
        var target = _label.At;
        if (Near(target, _origin)) return null;
        var added = _preview.Select(leg => new SchWire { Start = leg.Start, End = leg.End, IsBus = _bus, Stroke = _extensionStroke }).ToList();
        var splitAt = SplitPoint;
        var splits = (splitWires ? WiresToSplit : Enumerable.Empty<SchWire>())
            .Select(wire => (Wire: wire, End: wire.End)).ToArray();
        added.AddRange(splits.Select(split => new SchWire
        {
            Start = splitAt, End = split.End, IsBus = split.Wire.IsBus, Stroke = split.Wire.Stroke
        }));
        var junction = _preview.Length > 0 && _junctionRequired ? new SchJunction { At = _origin } : null;
        void Undo()
        {
            Place(_origin);
            foreach (var split in splits) split.Wire.End = split.End;
            foreach (var wire in added) _sheet.Wires.Remove(wire);
            if (junction != null) _sheet.Junctions.Remove(junction);
        }
        void Redo()
        {
            Place(target);
            foreach (var split in splits) split.Wire.End = splitAt;
            _sheet.Wires.AddRange(added);
            if (junction != null) _sheet.Junctions.Add(junction);
        }
        Redo();
        return (Undo, Redo);
    }

    private void Place(SchPoint target)
    {
        _label.At = target;
        foreach (var (field, at) in _fields)
            field.At = new SchPoint(at.X + target.X - _origin.X, at.Y + target.Y - _origin.Y);
    }

    private static bool Near(SchPoint a, SchPoint b) => a.DistanceTo(b) <= Tolerance;
    private static float Cross(SchPoint a, SchPoint b, SchPoint p) =>
        (b.X - a.X) * (p.Y - a.Y) - (b.Y - a.Y) * (p.X - a.X);

    internal static bool On(SchPoint a, SchPoint b, SchPoint point) =>
        Math.Abs(Cross(a, b, point)) <= Tolerance * Math.Max(1f, a.DistanceTo(b)) &&
        point.X >= Math.Min(a.X, b.X) - Tolerance && point.X <= Math.Max(a.X, b.X) + Tolerance &&
        point.Y >= Math.Min(a.Y, b.Y) - Tolerance && point.Y <= Math.Max(a.Y, b.Y) + Tolerance;

    internal static bool Intersects(SchPoint a, SchPoint b, SchPoint c, SchPoint d) =>
        On(a, b, c) || On(a, b, d) || On(c, d, a) || On(c, d, b) ||
        Math.Sign(Cross(a, b, c)) * Math.Sign(Cross(a, b, d)) < 0 &&
        Math.Sign(Cross(c, d, a)) * Math.Sign(Cross(c, d, b)) < 0;
}

