using static KiCadDesigner.Schematic.ConnectedWireDrag;

namespace KiCadDesigner.Schematic;

internal sealed class ConnectedSelectionDrag
{
    private readonly SchSheet _sheet;
    private readonly SchSheet _fixed = new();
    private readonly SchPoint[] _fixedPins;
    private readonly (SchPoint Point, bool Bus)[] _fixedContacts;
    private readonly (SchPoint Point, bool Bus)[] _movingContacts;
    private readonly (SchWire Wire, SchPoint Start, SchPoint End)[] _wires;
    private readonly (SchPoint Point, bool Bus, ConnectedLabelDrag Drag)[] _bridges;
    private readonly List<Action<SchPoint>> _place = [];
    private SchPoint _delta;

    public ConnectedSelectionDrag(SchSheet sheet, IEnumerable<SchItem> selection)
    {
        _sheet = sheet;
        var selected = selection.ToHashSet();
        _fixed.Wires.AddRange(sheet.Wires.Where(wire => !selected.Contains(wire)));
        _fixed.Labels.AddRange(sheet.Labels.Where(label => !selected.Contains(label)));
        _fixed.Junctions.AddRange(sheet.Junctions.Where(junction => !selected.Contains(junction)));
        _fixedPins = sheet.Components.Where(item => !selected.Contains(item))
            .SelectMany(item => item.PinPositions()).ToArray();
        _wires = selected.OfType<SchWire>().Select(wire => (wire, wire.Start, wire.End)).ToArray();
        var movingPins = selected.OfType<SchComponent>().SelectMany(item => item.PinPositions()).ToArray();

        foreach (var marker in sheet.NoConnects)
            if (movingPins.Any(pin => Key(pin) == Key(marker.At))) selected.Add(marker);
        foreach (var item in selected) Capture(item);

        _fixedContacts = Contacts(_fixed.Wires, _fixed.Labels, _fixed.Junctions, _fixedPins, sheet.Wires).ToArray();
        _movingContacts = Contacts(_wires.Select(item => item.Wire), selected.OfType<SchLabel>(),
            selected.OfType<SchJunction>(), movingPins, sheet.Wires).ToArray();
        var boundary = _movingContacts.Where(point => Touches(point, _fixedContacts, _fixed.Wires))
            .Concat(_fixedContacts.Where(point => _wires.Any(item => OnWire(item.Wire, point))))
            .DistinctBy(point => (Key(point.Point), point.Bus));
        _bridges = boundary.Select(point => (point.Point, point.Bus,
            new ConnectedLabelDrag(_fixed, new SchLabel { At = point.Point }, _fixedPins,
                forceContact: true, bus: point.Bus))).ToArray();
    }

    private static IEnumerable<(SchPoint Point, bool Bus)> Contacts(IEnumerable<SchWire> wires,
        IEnumerable<SchLabel> labels, IEnumerable<SchJunction> junctions, IEnumerable<SchPoint> pins,
        IEnumerable<SchWire> allWires) =>
        wires.SelectMany(wire => new[] { (wire.Start, wire.IsBus || wire.IsBusEntry), (wire.End, wire.IsBus) })
            .Concat(labels.Select(label => (label.At, allWires.Any(wire => OnWire(wire, (label.At, true))) &&
                !allWires.Any(wire => OnWire(wire, (label.At, false))))))
            .Concat(junctions.Select(junction => (junction.At, false)))
            .Concat(pins.Select(pin => (pin, false)));

    private static bool OnWire(SchWire wire, (SchPoint Point, bool Bus) contact) =>
        !wire.IsBusEntry && wire.IsBus == contact.Bus && ConnectedLabelDrag.On(wire.Start, wire.End, contact.Point);

    private static bool Touches((SchPoint Point, bool Bus) contact,
        IEnumerable<(SchPoint Point, bool Bus)> points, IEnumerable<SchWire> wires) =>
        points.Any(point => point.Bus == contact.Bus && Key(point.Point) == Key(contact.Point)) ||
        wires.Any(wire => OnWire(wire, contact));

    private void Capture(SchItem item)
    {
        void Point(SchPoint origin, Action<SchPoint> set) => _place.Add(delta => set(Shift(origin, delta)));
        switch (item)
        {
            case SchComponent component:
                Point(component.At, point => component.At = point);
                break;
            case SchLabel label:
                Point(label.At, point => label.At = point);
                foreach (var field in label.Fields.Values)
                    if (field.At is { } position) Point(position, point => field.At = point);
                break;
            case SchWire wire:
                Point(wire.Start, point => wire.Start = point);
                Point(wire.End, point => wire.End = point);
                break;
            case SchJunction junction:
                Point(junction.At, point => junction.At = point);
                break;
            case SchNoConnect marker:
                Point(marker.At, point => marker.At = point);
                break;
            case SchDrawing drawing:
                var points = drawing.Points.ToArray();
                _place.Add(delta => drawing.Points = points.Select(point => Shift(point, delta)).ToArray());
                break;
        }
    }

    public bool Preview(SchPoint delta)
    {
        if (delta.Equals(default(SchPoint)))
        {
            Cancel();
            return true;
        }
        var legs = new List<(SchPoint Start, SchPoint End)>();
        foreach (var bridge in _bridges)
        {
            var target = Shift(bridge.Point, delta);
            if (!bridge.Drag.Preview(delta) || bridge.Drag.PreviewSegments.Any(leg =>
                legs.Any(other => ConnectedLabelDrag.Intersects(leg.Start, leg.End, other.Start, other.End)) ||
                _wires.Any(wire => HitsMovingWire(leg, Shift(wire.Start, delta), Shift(wire.End, delta), target))))
            {
                Cancel();
                return false;
            }
            legs.AddRange(bridge.Drag.PreviewSegments);
        }
        var directContacts = _bridges.Where(bridge => bridge.Drag.PreviewSegments.Count == 0)
            .Select(bridge => (Key(Shift(bridge.Point, delta)), bridge.Bus)).ToHashSet();
        if (_movingContacts.Any(contact =>
            {
                var target = Shift(contact.Point, delta);
                return Touches((target, contact.Bus), _fixedContacts, _fixed.Wires) &&
                    !directContacts.Contains((Key(target), contact.Bus));
            }) || _wires.Any(item => !item.Wire.IsBusEntry && _fixed.Wires.Any(other =>
                !other.IsBusEntry && item.Wire.IsBus == other.IsBus &&
                HitsFixedWire(Shift(item.Start, delta), Shift(item.End, delta), other, directContacts))))
        {
            Cancel();
            return false;
        }
        Place(delta);
        return true;
    }

    private static bool HitsFixedWire(SchPoint a, SchPoint b, SchWire other,
        HashSet<((int, int) Position, bool Bus)> directContacts)
    {
        if (!ConnectedLabelDrag.Intersects(a, b, other.Start, other.End)) return false;
        var shared = new[] { a, b, other.Start, other.End }.Where(point =>
            ConnectedLabelDrag.On(a, b, point) && ConnectedLabelDrag.On(other.Start, other.End, point))
            .DistinctBy(Key).ToArray();
        return shared.Length != 1 || !directContacts.Contains((Key(shared[0]), other.IsBus));
    }

    private static bool HitsMovingWire((SchPoint Start, SchPoint End) leg, SchPoint a, SchPoint b, SchPoint target) =>
        ConnectedLabelDrag.Intersects(leg.Start, leg.End, a, b) &&
        !(Key(leg.End) == Key(target) && ConnectedLabelDrag.On(a, b, target) &&
            !ConnectedLabelDrag.On(a, b, leg.Start) &&
            (!ConnectedLabelDrag.On(leg.Start, leg.End, a) || Key(a) == Key(target)) &&
            (!ConnectedLabelDrag.On(leg.Start, leg.End, b) || Key(b) == Key(target)));

    public void Draw(Graphics graphics, SchViewTransform view)
    {
        foreach (var bridge in _bridges) bridge.Drag.Draw(graphics, view);
    }

    public void Cancel()
    {
        foreach (var bridge in _bridges) bridge.Drag.Cancel();
        Place(default);
    }

    public void Commit()
    {
        if (_delta.Equals(default(SchPoint))) return;
        var fixedWires = _fixed.Wires.ToHashSet();
        var fixedJunctions = _fixed.Junctions.ToHashSet();
        var splits = _bridges.SelectMany(bridge => bridge.Drag.WiresToSplit
            .Select(wire => (Wire: wire, At: bridge.Drag.SplitPoint))).ToArray();
        foreach (var bridge in _bridges) bridge.Drag.Commit(splitWires: false);
        _sheet.Wires.AddRange(_fixed.Wires.Where(wire => !fixedWires.Contains(wire)));
        foreach (var junction in _fixed.Junctions.Where(junction => !fixedJunctions.Contains(junction)))
            AddJunction(junction.At);
        foreach (var split in splits.GroupBy(item => item.Wire))
            Split(split.Key, split.Select(item => item.At));
        foreach (var (wire, _, _) in _wires)
        {
            var points = _bridges.Where(bridge => OnWire(wire, (Shift(bridge.Point, _delta), bridge.Bus)))
                .Select(bridge => Shift(bridge.Point, _delta))
                .Where(point => Key(point) != Key(wire.Start) && Key(point) != Key(wire.End)).ToArray();
            Split(wire, points);
            if (!wire.IsBus)
                foreach (var point in points) AddJunction(point);
        }
    }

    private void Split(SchWire wire, IEnumerable<SchPoint> contacts)
    {
        var points = contacts.DistinctBy(Key).OrderBy(point => wire.Start.DistanceTo(point)).ToArray();
        if (points.Length == 0) return;
        var end = wire.End;
        wire.End = points[0];
        for (int index = 0; index < points.Length; index++)
            _sheet.Wires.Add(new SchWire { Start = points[index], End = index + 1 < points.Length ? points[index + 1] : end,
                IsBus = wire.IsBus, Stroke = wire.Stroke });
    }

    private void AddJunction(SchPoint point)
    {
        if (!_sheet.Junctions.Any(junction => Key(point) == Key(junction.At)))
            _sheet.Junctions.Add(new SchJunction { At = point });
    }

    private void Place(SchPoint delta)
    {
        foreach (var place in _place) place(delta);
        _delta = delta;
    }
}
