namespace KiCadDesigner.Schematic;

internal sealed class ConnectedSymbolDrag
{
    private readonly Dictionary<SchComponent, SchPoint> _origins;
    private readonly ConnectedLabelDrag[] _anchors;
    private readonly (SchNoConnect Item, SchPoint Origin)[] _noConnects;
    private SchPoint _delta;

    public ConnectedSymbolDrag(SchSheet sheet, IEnumerable<SchComponent> symbols)
    {
        _origins = symbols.ToDictionary(symbol => symbol, symbol => symbol.At);
        var pins = _origins.Keys.SelectMany(symbol => symbol.PinPositions()).DistinctBy(Key).ToArray();
        var stationaryPins = sheet.Components.Where(symbol => !_origins.ContainsKey(symbol))
            .SelectMany(symbol => symbol.PinPositions()).ToArray();
        _anchors = pins.Select(pin => new ConnectedLabelDrag(sheet, new SchLabel { At = pin }, stationaryPins)).ToArray();
        _noConnects = sheet.NoConnects.Where(item => pins.Any(pin => pin.DistanceTo(item.At) <= .001f))
            .Select(item => (item, item.At)).ToArray();
    }

    private static (int, int) Key(SchPoint point) =>
        ((int)MathF.Round(point.X * 1000), (int)MathF.Round(point.Y * 1000));

    public bool Preview(SchPoint delta)
    {
        var legs = new List<(SchPoint Start, SchPoint End)>();
        var split = new HashSet<SchWire>();
        foreach (var anchor in _anchors)
        {
            if (!anchor.Preview(delta) ||
                anchor.PreviewSegments.Any(a => legs.Any(b => ConnectedLabelDrag.Intersects(a.Start, a.End, b.Start, b.End))) ||
                anchor.WiresToSplit.Any(wire => !split.Add(wire)))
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
        var changes = _anchors.Select(anchor => anchor.Commit()).OfType<(Action Undo, Action Redo)>().ToArray();
        return ((Action)(() =>
        {
            foreach (var change in changes.Reverse()) change.Undo();
            Place(default);
        }), (Action)(() =>
        {
            foreach (var change in changes) change.Redo();
            Place(target);
        }));
    }

    private void Place(SchPoint delta)
    {
        _delta = delta;
        foreach (var (symbol, original) in _origins) symbol.At = new(original.X + delta.X, original.Y + delta.Y);
        foreach (var (item, original) in _noConnects) item.At = new(original.X + delta.X, original.Y + delta.Y);
    }
}
