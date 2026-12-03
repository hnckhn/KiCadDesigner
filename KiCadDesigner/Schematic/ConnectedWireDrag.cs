namespace KiCadDesigner.Schematic;

internal sealed class ConnectedWireDrag
{
    private readonly SchSheet _sheet;
    private readonly SchSheet _stationary = new();
    private readonly (SchWire Wire, SchPoint Start, SchPoint End, SchPoint[] Contacts)[] _wires;
    private readonly ConnectedLabelDrag[] _anchors;
    private SchPoint _delta;
    private readonly SchPoint[] _stationaryContacts;

    public ConnectedWireDrag(SchSheet sheet, IEnumerable<SchWire> wires)
    {
        _sheet = sheet;
        var moving = wires.Distinct().ToArray();
        _stationary.Wires.AddRange(sheet.Wires.Except(moving));
        _stationary.Components.AddRange(sheet.Components);
        _stationary.Junctions.AddRange(sheet.Junctions);
        _stationary.Labels.AddRange(sheet.Labels);
        var pins = sheet.Components.SelectMany(component => component.PinPositions()).ToArray();
        var contacts = pins.Concat(sheet.Labels.Select(label => label.At))
            .Concat(sheet.Junctions.Select(junction => junction.At)).DistinctBy(Key).ToArray();
        _stationaryContacts = contacts;
        _wires = moving.Select(wire =>
        {
            var fixedPoints = contacts.Concat(_stationary.Wires.Where(other => other.IsBus == wire.IsBus && !other.IsBusEntry)
                .SelectMany(other => new[] { other.Start, other.End }));
            var points = fixedPoints.Where(point => ConnectedLabelDrag.On(wire.Start, wire.End, point))
                .Concat(new[] { wire.Start, wire.End }.Where(point => _stationary.Wires.Any(other =>
                    other.IsBus == wire.IsBus && !other.IsBusEntry && ConnectedLabelDrag.On(other.Start, other.End, point))))
                .DistinctBy(Key).OrderBy(point => wire.Start.DistanceTo(point)).ToArray();
            return (wire, wire.Start, wire.End, points);
        }).ToArray();
        _anchors = _wires.SelectMany(wire => wire.Contacts).DistinctBy(Key)
            .Select(point => new ConnectedLabelDrag(_stationary, new SchLabel { At = point }, pins,
                forceContact: true, bus: _wires.First(item => item.Contacts.Any(contact => Key(contact) == Key(point))).Wire.IsBus))
            .ToArray();
    }

    public bool Preview(SchPoint delta)
    {
        if (!delta.Equals(default(SchPoint)))
        {
            foreach (var moving in _wires)
            {
                var a = Shift(moving.Start, delta);
                var b = Shift(moving.End, delta);
                if (_stationary.Wires.Any(other => ConnectedLabelDrag.Intersects(a, b, other.Start, other.End)) ||
                    _stationaryContacts.Any(point => ConnectedLabelDrag.On(a, b, point)))
                {
                    Cancel();
                    return false;
                }
            }
        }
        var legs = new List<(SchPoint Start, SchPoint End)>();
        var splits = new HashSet<SchWire>();
        foreach (var anchor in _anchors)
        {
            if (!anchor.Preview(delta) || anchor.WiresToSplit.Any(wire => !splits.Add(wire)) || anchor.PreviewSegments.Any(a =>
                legs.Any(b => ConnectedLabelDrag.Intersects(a.Start, a.End, b.Start, b.End))))
            {
                Cancel();
                return false;
            }
            legs.AddRange(anchor.PreviewSegments);
        }
        Place(delta);
        return true;
    }

    public void Draw(Graphics graphics, SchViewTransform view)
    {
        foreach (var anchor in _anchors) anchor.Draw(graphics, view);
    }

    public void Cancel()
    {
        foreach (var anchor in _anchors) anchor.Preview(default);
        Place(default);
    }

    public (Action Undo, Action Redo)? Commit()
    {
        if (_delta.Equals(default(SchPoint))) return null;
        var target = _delta;
        var initialWires = _stationary.Wires.ToHashSet();
        var initialJunctions = _stationary.Junctions.ToHashSet();
        var changes = _anchors.Select(anchor => anchor.Commit()).OfType<(Action Undo, Action Redo)>().ToArray();
        var extraWires = _stationary.Wires.Where(wire => !initialWires.Contains(wire)).ToList();
        var extraJunctions = _stationary.Junctions.Where(j => !initialJunctions.Contains(j)).ToList();
        var shortened = new List<(SchWire Wire, SchPoint End)>();
        foreach (var (wire, start, end, contacts) in _wires)
        {
            var points = contacts.Where(point => Key(point) != Key(start) && Key(point) != Key(end))
                .DistinctBy(Key).Select(point => Shift(point, target)).ToArray();
            if (points.Length == 0) continue;
            shortened.Add((wire, points[0]));
            for (int i = 0; i < points.Length; i++)
            {
                extraWires.Add(new SchWire { Start = points[i], End = i + 1 == points.Length ? Shift(end, target) : points[i + 1],
                    IsBus = wire.IsBus, IsBusEntry = wire.IsBusEntry, Stroke = wire.Stroke });
                if (!wire.IsBus && !extraJunctions.Any(j => Key(j.At) == Key(points[i])))
                    extraJunctions.Add(new SchJunction { At = points[i] });
            }
        }
        void ApplyMoving()
        {
            Place(target);
            foreach (var item in shortened) item.Wire.End = item.End;
            _sheet.Wires.AddRange(extraWires);
            _sheet.Junctions.AddRange(extraJunctions);
        }
        ApplyMoving();
        return ((Action)(() =>
        {
            foreach (var change in changes.Reverse()) change.Undo();
            foreach (var wire in extraWires) _sheet.Wires.Remove(wire);
            foreach (var junction in extraJunctions) _sheet.Junctions.Remove(junction);
            Place(default);
        }), (Action)(() =>
        {
            foreach (var change in changes) change.Redo();
            ApplyMoving();
        }));
    }

    private void Place(SchPoint delta)
    {
        _delta = delta;
        foreach (var (wire, start, end, _) in _wires)
        {
            wire.Start = Shift(start, delta);
            wire.End = Shift(end, delta);
        }
    }

    internal static SchPoint Shift(SchPoint p, SchPoint delta) => new(p.X + delta.X, p.Y + delta.Y);
    internal static (int, int) Key(SchPoint point) => ((int)MathF.Round(point.X * 1000), (int)MathF.Round(point.Y * 1000));
}


