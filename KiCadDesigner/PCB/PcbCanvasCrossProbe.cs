using System.Drawing.Drawing2D;
using KiCadDesigner.PCB;

namespace KiCadDesigner.Controls;

public partial class PcbCanvas
{
    private HashSet<PcbFootprint> _crossFootprints = new();
    private HashSet<PcbPad> _crossPads = new();
    private HashSet<string> _crossNets = new(StringComparer.Ordinal);

    private static Color CrossProbeInk(Color color) => Color.FromArgb(color.A,
        color.R * 35 / 100, (color.G * 35 + 191 * 65) / 100, (color.B * 35 + 255 * 65) / 100);

    internal void SetCrossProbe(HashSet<PcbFootprint> footprints, HashSet<PcbPad> pads, HashSet<string> nets)
    {
        if (footprints.Count + pads.Count + nets.Count + _crossFootprints.Count + _crossPads.Count + _crossNets.Count == 0)
            return;
        _crossFootprints = footprints;
        _crossPads = pads;
        _crossNets = nets;
        var boxes = footprints.Where(fp => fp.IsVisible(IsLayerVisible)).Select(fp => fp.BoundingBox)
            .Concat(pads.Select(SelectionBounds));
        if (nets.Count > 0)
            boxes = boxes.Concat(Board.Tracks.Where(track => nets.Contains(track.Net) && IsLayerVisible(track.Layer))
                .Select(track => track.BoundingBox));
        var bounds = boxes.ToArray();
        if (bounds.Length > 0 && !bounds.Any(box =>
        {
            var screen = _vt.RectToScreen(box);
            screen.Inflate(5, 5);
            return screen.IntersectsWith(ClientRectangle);
        }))
        {
            var box = bounds.Aggregate(RectangleF.Union);
            var center = _vt.ToScreen(new PcbPoint(box.X + box.Width / 2, box.Y + box.Height / 2));
            _vt.OffsetX += Width / 2f - center.X;
            _vt.OffsetY += Height / 2f - center.Y;
            _fitOnResize = false;
        }
        Invalidate();
    }

    private bool ClearCrossProbe()
    {
        if (_crossFootprints.Count + _crossPads.Count + _crossNets.Count == 0) return false;
        _crossFootprints.Clear();
        _crossPads.Clear();
        _crossNets.Clear();
        Invalidate();
        return true;
    }

    private void DrawCrossProbe(Graphics graphics)
    {
        if (_crossFootprints.Count == 0 && _crossPads.Count == 0) return;
        using var pen = new Pen(Color.DeepSkyBlue, 2.5f);
        foreach (var fp in _crossFootprints)
        {
            if (!fp.IsVisible(IsLayerVisible)) continue;
            var box = _vt.RectToScreen(fp.BoundingBox);
            box.Inflate(4, 4);
            graphics.DrawRectangle(pen, box.X, box.Y, box.Width, box.Height);
        }
        if (_crossPads.Count == 0) return;
        using var fill = new SolidBrush(Color.FromArgb(85, Color.DeepSkyBlue));
        var origin = _vt.ToScreen(default);
        var x = _vt.ToScreen(new(1, 0));
        var y = _vt.ToScreen(new(0, 1));
        using var matrix = new Matrix(x.X - origin.X, x.Y - origin.Y, y.X - origin.X, y.Y - origin.Y, origin.X, origin.Y);
        foreach (var pad in _crossPads)
        {
            if (OwnerOf(pad) is not { } owner || !pad.VisibleOnCopper(owner.Layer, IsLayerVisible) &&
                !pad.VisibleOnTechnicalLayer(owner.Layer, IsLayerVisible)) continue;
            using var path = PadSelectionOutline(owner, pad);
            path.Transform(matrix);
            graphics.FillPath(fill, path);
            graphics.DrawPath(pen, path);
        }
    }
}
