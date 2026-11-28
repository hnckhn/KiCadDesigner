using KiCadDesigner.Schematic;

namespace KiCadDesigner.Controls;

public partial class SchematicCanvas
{
    private HashSet<SchItem> _crossItems = new();
    private HashSet<SchPoint> _crossPins = new();
    private (SchComponent Symbol, int Index)? _mousePin;
    internal IReadOnlyList<SchItem> ProbeSelection => _selected;
    internal (SchComponent Symbol, string Number)? ProbePin =>
        _mousePin is { } pin && _selected.Contains(pin.Symbol) && pin.Symbol.Def is { } definition &&
        pin.Index < definition.Pins.Count ? (pin.Symbol, definition.Pins[pin.Index].Number) : null;

    private void ClearProbeDisplay()
    {
        if (_crossItems.Count + _crossPins.Count == 0) return;
        _crossItems.Clear();
        _crossPins.Clear();
        Invalidate();
    }

    internal void SetCrossProbe(HashSet<SchItem> items, HashSet<SchPoint> pins)
    {
        if (items.Count + pins.Count + _crossItems.Count + _crossPins.Count == 0) return;
        _crossItems = items;
        _crossPins = pins;
        var bounds = items.Select(item => item.Bounds).Concat(pins.Select(pin => new RectangleF(pin.X, pin.Y, 0, 0))).ToArray();
        if (bounds.Length > 0 && !bounds.Any(box =>
        {
            var screen = _vt.RectToScreen(box);
            screen.Inflate(5, 5);
            return screen.IntersectsWith(ClientRectangle);
        }))
        {
            var box = bounds.Aggregate(RectangleF.Union);
            var center = _vt.ToScreen(new SchPoint(box.X + box.Width / 2, box.Y + box.Height / 2));
            _vt.OffsetX += Width / 2f - center.X;
            _vt.OffsetY += Height / 2f - center.Y;
            _fitOnResize = false;
        }
        Invalidate();
    }

    private void CaptureProbePin(SchItem? hit, Point location)
    {
        _mousePin = null;
        if (hit is not SchComponent symbol || _hiddenItems.Contains(SchFilter.Pins)) return;
        var world = _vt.ToWorld(location);
        float radius = 6 / _vt.Scale;
        int index = 0;
        foreach (var pin in symbol.PinPositions())
        {
            float distance = pin.DistanceTo(world);
            if (distance <= radius)
            {
                radius = distance;
                _mousePin = (symbol, index);
            }
            index++;
        }
    }

    private void DrawCrossProbe(Graphics graphics)
    {
        if (_crossItems.Count + _crossPins.Count == 0) return;
        using var pen = new Pen(Color.DeepSkyBlue, 2.5f);
        foreach (var item in _crossItems)
        {
            if (_hiddenItems.Contains(Category(item))) continue;
            if (item is SchComponent) continue;
            if (item is SchWire wire)
            {
                graphics.DrawLine(pen, _vt.ToScreen(wire.Start), _vt.ToScreen(wire.End));
                continue;
            }
            var box = _vt.RectToScreen(item.Bounds);
            box.Inflate(4, 4);
            graphics.DrawRectangle(pen, box.X, box.Y, box.Width, box.Height);
        }
        if (_hiddenItems.Contains(SchFilter.Pins) || _hiddenItems.Contains(SchFilter.Symbols)) return;
        foreach (var pin in _crossPins)
        {
            var point = _vt.ToScreen(pin);
            graphics.DrawEllipse(pen, point.X - 5, point.Y - 5, 10, 10);
        }
    }
}
