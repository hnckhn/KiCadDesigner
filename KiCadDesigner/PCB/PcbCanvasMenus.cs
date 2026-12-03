using KiCadDesigner.PCB;

namespace KiCadDesigner.Controls;

public partial class PcbCanvas
{
    private string? _pcbClipboard;
    private bool _zoomArea;
    internal bool HasRootSelection => _selected.Any(item => OwnerOf(item) == null);
    internal bool CanEditRoutingSelection => _selected.Count == 1 && _selected[0] is PcbTrack or PcbVia;
    internal bool CanEditTextSelection => _selected.Count == 1 && _selected[0] is PcbText;
    internal void MenuClearSelection() => ClearSelection();
    internal bool HasPcbClipboard => _pcbClipboard != null;

    internal void MenuZoom(bool zoomIn) => OnMouseWheel(this, new MouseEventArgs(MouseButtons.None, 0,
        ClientSize.Width / 2, ClientSize.Height / 2, zoomIn ? 120 : -120));

    internal void FitItems(bool selection)
    {
        var items = selection ? _selected : Board.AllItems();
        var bounds = items.Select(SelectionBounds).Where(box => float.IsFinite(box.X) && float.IsFinite(box.Y) &&
            float.IsFinite(box.Width) && float.IsFinite(box.Height)).ToArray();
        if (bounds.Length > 0) FitPcbBounds(bounds.Aggregate(RectangleF.Union));
    }

    private void FitPcbBounds(RectangleF bounds)
    {
        _fitOnResize = false;
        var a = _vt.Orient(new(bounds.Left, bounds.Top));
        var b = _vt.Orient(new(bounds.Right, bounds.Bottom));
        var oriented = RectangleF.FromLTRB(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y),
            Math.Max(a.X, b.X), Math.Max(a.Y, b.Y));
        (_vt.Scale, _vt.OffsetX, _vt.OffsetY) = CanvasSelection.Fit(ClientSize, oriented);
        Invalidate();
    }

    internal void BeginZoomArea()
    {
        SetTool(PcbTool.Select);
        _zoomArea = true;
        Focus();
        StatusChanged?.Invoke(this, "확대할 영역을 드래그하세요.");
    }

    internal void FindPcbItem(string query)
    {
        if (string.IsNullOrWhiteSpace(query)) return;
        var items = PickableItems().Where(item =>
        {
            string text = item switch
            {
                PcbFootprint footprint => $"{footprint.Reference} {footprint.Value} {footprint.LibId}",
                PcbTrack track => track.Net, PcbVia via => via.Net, PcbPad pad => $"{pad.Number} {pad.Net}",
                PcbText annotation => annotation.Text, PcbZone zone => zone.Net, _ => ""
            };
            return text.Contains(query, StringComparison.OrdinalIgnoreCase);
        }).ToArray();
        if (items.Length == 0)
        {
            StatusChanged?.Invoke(this, $"검색 결과 없음 · {query}");
            return;
        }
        ClearSelection();
        foreach (var item in items) { item.Selected = true; _selected.Add(item); }
        FitItems(selection: true);
        NotifySelection();
        StatusChanged?.Invoke(this, $"{items.Length}개 검색 결과 · {query}");
    }

    internal void ClearCopperZones()
    {
        var filled = Board.Zones.Where(zone => zone.IsCopperZone && zone.Filled).ToArray();
        if (filled.Length == 0) return;
        foreach (var zone in filled) zone.InvalidateFill();
        RecordEdit();
        Invalidate();
    }

    internal void CopyPcbSelection(bool cut)
    {
        var items = _selected.Where(item => OwnerOf(item) == null && (!cut || !item.Locked)).ToArray();
        if (items.Length == 0) return;
        var copy = new PcbBoard { InnerLayerCount = Board.InnerLayerCount };
        foreach (var item in items) copy.Add(item);
        _pcbClipboard = PcbFileIo.Serialize(copy);
        if (cut) DeleteSelected();
        StatusChanged?.Invoke(this, $"{items.Length}개 {(cut ? "잘라냄" : "복사됨")}");
    }

    internal void PastePcbSelection()
    {
        if (_pcbClipboard == null) return;
        var copied = PcbFileIo.ReadClipboardBoard(_pcbClipboard);
        var bounds = copied.AllItems().Select(item => item.BoundingBox).Aggregate(RectangleF.Union);
        var anchor = SnapToGrid(_vt.ToWorld(new Point(ClientSize.Width / 2, ClientSize.Height / 2)));
        AppendPcbItems(copied, anchor - new PcbPoint(bounds.Left, bounds.Top));
    }

    internal void AppendPcbItems(PcbBoard source, PcbPoint delta)
    {
        SetTool(PcbTool.Select);
        ClearSelection();
        var items = source.AllItems().ToArray();
        var references = Board.Footprints.Select(fp => fp.Reference).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var item in items)
        {
            switch (item)
            {
                case PcbFootprint fp:
                    fp.MoveTo(fp.At + delta);
                    if (!references.Add(fp.Reference))
                    {
                        string prefix = new(fp.Reference.TakeWhile(char.IsLetter).ToArray());
                        if (prefix.Length == 0) prefix = "U";
                        for (int i = 1; ; i++)
                            if (references.Add(prefix + i)) { fp.Reference = prefix + i; break; }
                    }
                    break;
                case PcbTrack track:
                    track.Start += delta;
                    track.End += delta;
                    if (track.Mid is { } mid) track.Mid = mid + delta;
                    if (track.ArcVertices != null) track.ArcVertices = track.ArcVertices.Select(point => point + delta).ToArray();
                    break;
                case PcbVia via: via.At += delta; break;
                case PcbText text: text.At += delta; break;
                case PcbGraphicLine line: line.Start += delta; line.End += delta; break;
                case PcbGraphicCircle circle: circle.Center += delta; break;
                case PcbGraphicPath path:
                    path.Vertices = path.Vertices.Select(point => point + delta).ToArray();
                    path.Definition = PcbFileIo.RotateGraphicPath(path.Definition, point => point + delta);
                    break;
                case PcbZone zone:
                    zone.Polygon = zone.Polygon.Select(point => point + delta).ToList();
                    if (zone.IsCopperZone) zone.InvalidateFill();
                    break;
            }
            Board.Add(item);
            item.Selected = true;
            _selected.Add(item);
        }
        RecordEdit();
        NotifySelection();
    }
}
