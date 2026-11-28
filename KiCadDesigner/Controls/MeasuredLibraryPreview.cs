using KiCadDesigner.PCB;

namespace KiCadDesigner.Controls;

internal sealed class MeasuredLibraryPreview : Panel
{
    private bool _measure, _complete;
    private PcbPoint? _start, _end;
    private Func<RectangleF>? _bounds;
    private Action<Graphics, PcbViewTransform>? _draw;
    private PcbPoint[] _anchors = [];
    private float _zoom = 1;
    private PointF _pan;
    private Point? _last;
    private string _empty = "";
    internal event Action<MeasuredLibraryPreview, string>? MeasurementChanged;
    internal bool HasContent => _draw != null;

    internal MeasuredLibraryPreview(Color background)
    {
        BackColor = background;
        DoubleBuffered = true;
        ResizeRedraw = true;
        Dock = DockStyle.Fill;
        TabStop = true;
    }

    internal void SetContent(string empty, Func<RectangleF>? bounds = null,
        Action<Graphics, PcbViewTransform>? draw = null, IEnumerable<PcbPoint>? anchors = null)
    {
        _empty = empty;
        _bounds = bounds;
        _draw = draw;
        _anchors = anchors?.ToArray() ?? [];
        Fit();
        ClearMeasurement();
    }

    internal void Fit()
    {
        _zoom = 1;
        _pan = PointF.Empty;
        Invalidate();
    }

    internal void SetRuler(bool enabled)
    {
        _measure = enabled;
        Cursor = enabled ? Cursors.Cross : Cursors.Default;
        ClearMeasurement();
    }

    private PcbViewTransform Transform()
    {
        var bounds = _bounds?.Invoke() ?? new RectangleF(-1, -1, 2, 2);
        var transform = new PcbViewTransform();
        (transform.Scale, _, _) = CanvasSelection.Fit(ClientSize, bounds);
        transform.Scale = Math.Max(.001f, transform.Scale * _zoom);
        transform.OffsetX = Width / 2f - (bounds.Left + bounds.Width / 2) * transform.Scale + _pan.X;
        transform.OffsetY = Height / 2f - (bounds.Top + bounds.Height / 2) * transform.Scale + _pan.Y;
        return transform;
    }

    private PcbPoint Pick(Point location)
    {
        var transform = Transform();
        var world = transform.ToWorld(location);
        if ((ModifierKeys & Keys.Shift) != 0 || _anchors.Length == 0) return world;
        var nearest = _anchors.MinBy(point => point.DistanceTo(world));
        return nearest.DistanceTo(world) * transform.Scale <= 10 * DeviceDpi / 96f ? nearest : world;
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        Focus();
        if (e.Button is MouseButtons.Right or MouseButtons.Middle) { _last = e.Location; Capture = true; }
        if (e.Button == MouseButtons.Left && _measure && HasContent)
        {
            var point = Pick(e.Location);
            if (!_start.HasValue || _complete) { _start = _end = point; _complete = false; }
            else { _end = point; _complete = true; }
            Report();
        }
        base.OnMouseDown(e);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (_last is { } last)
        {
            _pan = new(_pan.X + e.X - last.X, _pan.Y + e.Y - last.Y);
            _last = e.Location;
            Invalidate();
        }
        else if (_measure && _start.HasValue && !_complete && HasContent)
        {
            _end = Pick(e.Location);
            Report();
        }
        base.OnMouseMove(e);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (_last.HasValue) { _last = null; Capture = false; }
        base.OnMouseUp(e);
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        if (!Capture) _last = null;
        base.OnMouseCaptureChanged(e);
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        _zoom = Math.Clamp(_zoom * MathF.Pow(1.2f, e.Delta / 120f), .25f, 8);
        Invalidate();
        base.OnMouseWheel(e);
    }

    private void ClearMeasurement()
    {
        _start = _end = null;
        _complete = false;
        Report();
    }

    private void Report()
    {
        string text = "미리보기에서 시작점과 끝점을 클릭하세요. Shift로 스냅 해제.";
        if (_start is { } a && _end is { } b)
        {
            var delta = b - a;
            text = $"거리 {a.DistanceTo(b):0.000} mm  ·  X {delta.X:0.000}  Y {delta.Y:0.000} mm  ·  {MathF.Atan2(-delta.Y, delta.X) * 180 / MathF.PI:0.0}°";
        }
        MeasurementChanged?.Invoke(this, text);
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        LibraryPickerLayout.DrawGrid(e.Graphics, ClientSize);
        if (!HasContent || Width < 12 || Height < 12)
        {
            TextRenderer.DrawText(e.Graphics, _empty, Theme.FontNormal, ClientRectangle,
                BackColor.GetBrightness() > .5 ? Color.Teal : Color.LightGray,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            return;
        }
        var transform = Transform();
        e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        var state = e.Graphics.Save();
        _draw?.Invoke(e.Graphics, transform);
        e.Graphics.Restore(state);
        if (_start is { } start && _end is { } end)
        {
            var a = transform.ToScreen(start);
            var b = transform.ToScreen(end);
            using var pen = new Pen(Color.DeepSkyBlue, 1.6f);
            e.Graphics.DrawLine(pen, a, b);
            foreach (var p in new[] { a, b }) e.Graphics.DrawEllipse(pen, p.X - 4, p.Y - 4, 8, 8);
            float length = start.DistanceTo(end);
            float pixels = length * transform.Scale;
            if (pixels > 10)
                for (float i = 10; i < pixels; i += Math.Max(10, pixels / 100))
                {
                    var point = new PointF(a.X + (b.X - a.X) * i / pixels, a.Y + (b.Y - a.Y) * i / pixels);
                    e.Graphics.DrawLine(pen, point, new PointF(point.X - (b.Y - a.Y) / pixels * 5,
                        point.Y + (b.X - a.X) / pixels * 5));
                }
        }
    }
}
