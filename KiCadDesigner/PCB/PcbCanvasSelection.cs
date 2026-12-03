using KiCadDesigner.PCB;

namespace KiCadDesigner.Controls;

[Flags]
internal enum PcbPick
{
    None=0, Footprint=1, Track=2, Pad=4, Hole=8, Via=16, Text=32, Reference=64, Value=128,
    Zone=256, RuleArea=512, Graphic=1024, All=2047
}

public partial class PcbCanvas
{
    private PcbPick _pick = PcbPick.All;
    private bool _pickLocked;
    private bool _isolateSelection;
    internal event EventHandler? SelectionChanged;
    internal IReadOnlyList<PcbItem> Selection => _selected;
    internal bool Isolating => _isolateSelection && _selected.Count > 0;
    internal bool ShownBySelection(PcbItem item) => !Isolating || _selected.Contains(item) ||
        item is PcbFootprint footprint && _selected.Any(child => Owns(footprint, child));

    internal PcbFootprint? OwnerOf(PcbItem item) =>
        item is PcbPad or PcbText ? Board.Footprints.FirstOrDefault(fp => Owns(fp, item)) : null;

    private static bool Owns(PcbFootprint fp, PcbItem item) =>
        item is PcbPad pad && fp.Pads.Contains(pad) || item is PcbText text && fp.Texts.Contains(text);

    internal void SetSelectionFilter(PcbPick categories, bool includeLocked, bool isolate)
    {
        _pick = categories;
        _pickLocked = includeLocked;
        _isolateSelection = isolate;
        foreach (var item in _selected.Where(item => !CanPick(item)).ToArray())
        {
            item.Selected = false;
            _selected.Remove(item);
        }
        NotifySelection();
    }

    private static PcbPick Category(PcbItem item) => item switch
    {
        PcbFootprint => PcbPick.Footprint,
        PcbTrack => PcbPick.Track,
        PcbVia => PcbPick.Via,
        PcbPad { Type: PadType.NPTH } => PcbPick.Hole,
        PcbPad => PcbPick.Pad,
        PcbText { FootprintField: "reference" } => PcbPick.Reference,
        PcbText { FootprintField: "value" } => PcbPick.Value,
        PcbText => PcbPick.Text,
        PcbZone { IsRuleArea: true } => PcbPick.RuleArea,
        PcbZone => PcbPick.Zone,
        _ => PcbPick.Graphic
    };

    private bool CanPick(PcbItem item)
    {
        if ((_pick & Category(item)) == 0 || !ObjectVisible(item)) return false;
        var owner = OwnerOf(item);
        if (owner != null && !ObjectVisible(owner)) return false;
        return (_pickLocked || !(item.Locked || item is not PcbPad && owner?.Locked == true)) && (item switch
        {
            PcbPad pad when owner != null => PadVisible(owner, pad),
            PcbText text => !text.Hidden && SelectableLayer(text.Layer),
            PcbFootprint fp => fp.IsVisible(IsLayerVisible),
            PcbVia via => via.IsVisible(SelectableLayer, Board.FrontViasTented, Board.BackViasTented),
            PcbZone zone => _visibleLayers.Any(layer => SelectableLayer(layer) && zone.IsOnLayer(layer)),
            _ => ItemLayer(item) is not { } layer || SelectableLayer(layer)
        });
    }

    private bool SelectableLayer(PcbLayer layer) =>
        IsLayerVisible(layer) && (_layerDisplay != PcbLayerDisplay.DimInactive || layer == ActiveLayer);

    private bool PadVisible(PcbFootprint owner, PcbPad pad) =>
        pad.VisibleOnCopper(owner.Layer, SelectableLayer) || pad.VisibleOnTechnicalLayer(owner.Layer, SelectableLayer) ||
        pad.Type == PadType.NPTH && (SelectableLayer(PcbLayer.FCu) || SelectableLayer(PcbLayer.BCu));

    private static PcbPoint RotatePoint(PcbPoint point, float degrees)
    {
        var (sin, cos) = MathF.SinCos(degrees * MathF.PI / 180);
        return new(point.X * cos - point.Y * sin, point.X * sin + point.Y * cos);
    }

    private bool HitsPad(PcbFootprint owner, PcbPad pad, PcbPoint cursor)
    {
        var delta = RotatePoint(cursor - owner.PadPosition(pad), pad.Angle);
        float tolerance = 1f / _vt.Scale;
        float width = (pad.Type == PadType.NPTH && pad.Drill > 0 ? pad.Drill : pad.Size.Width) / 2 + tolerance;
        float height = (pad.Type == PadType.NPTH && pad.DrillHeight > 0 ? pad.DrillHeight : pad.Size.Height) / 2 + tolerance;
        if (pad.Shape == PadShape.Round)
            return MathF.Pow(delta.X / width, 2) + MathF.Pow(delta.Y / height, 2) <= 1;
        return Math.Abs(delta.X) <= width && Math.Abs(delta.Y) <= height;
    }

    private bool HitsText(PcbText text, PcbFootprint? owner, PcbPoint cursor)
    {
        var anchor = owner?.TextPosition(text) ?? text.At;
        var point = RotatePoint(cursor - anchor, text.DrawAngle);
        if (text.Mirrored) point.X = -point.X;
        string value = PcbBoardSettings.ExpandVariables(Board, owner?.TextValue(text) ?? text.Text);
        var lines = value.ReplaceLineEndings("\n").Split('\n');
        float width = lines.Max(line => line.Length) * text.TextWidth * (text.FootprintField != null ? 0.85f : 0.65f);
        float height = text.Size * lines.Length * 1.35f;
        float x = text.DrawHorizontal == "center" ? -width / 2 : text.DrawHorizontal == "right" ? -width : 0;
        float y = text.DrawVertical == "center" ? -height / 2 : text.DrawVertical == "bottom" ? -height : 0;
        float tolerance = 2f / _vt.Scale;
        return point.X >= x - tolerance && point.X <= x + width + tolerance &&
            point.Y >= y - tolerance && point.Y <= y + height + tolerance;
    }

    private PcbItem? PickItem(PcbPoint point, bool preferTrack, bool preferField = false,
        bool preferActiveLayer = false)
    {
        if (preferActiveLayer && SelectableLayer(ActiveLayer) &&
            PickItemOnLayers(point, preferTrack, preferField, layer => layer == ActiveLayer) is { } active)
            return active;
        return PickItemOnLayers(point, preferTrack, preferField, null);
    }

    private PcbItem? PickItemOnLayers(PcbPoint point, bool preferTrack, bool preferField,
        Func<PcbLayer, bool>? layerFilter)
    {
        bool Visible(PcbLayer layer) => SelectableLayer(layer) && (layerFilter?.Invoke(layer) ?? true);
        bool Eligible(PcbItem item) => CanPick(item) && (layerFilter == null || item switch
        {
            PcbPad pad when OwnerOf(pad) is { } owner =>
                pad.VisibleOnCopper(owner.Layer, Visible) || pad.VisibleOnTechnicalLayer(owner.Layer, Visible) ||
                pad.Type == PadType.NPTH && PcbLayerInfo.IsCopper(ActiveLayer),
            PcbVia via => via.IsVisible(Visible, Board.FrontViasTented, Board.BackViasTented),
            PcbFootprint footprint => Visible(footprint.Layer) || footprint.IsVisible(Visible),
            PcbZone zone => zone.IsOnLayer(ActiveLayer),
            _ => ItemLayer(item) is { } layer && Visible(layer)
        });

        float tolerance = 2.5f / _vt.Scale;
        PcbItem? Track() => Board.Tracks.Where(track => Eligible(track) && track.HitTest(point, tolerance))
            .OrderByDescending(track => track.Layer == ActiveLayer).FirstOrDefault();
        if (preferTrack && Track() is { } preferred) return preferred;
        PcbPad? nearbyPad = null;
        foreach (var fp in Board.Footprints.AsEnumerable().Reverse())
            foreach (var pad in fp.Pads)
            {
                if (!HitsPad(fp, pad, point) || !Eligible(pad)) continue;
                if (pad.HasCopper(ActiveLayer, fp.Layer) || pad.OnTechnicalLayer(ActiveLayer, fp.Layer))
                    return pad;
                nearbyPad ??= pad;
            }
        if (nearbyPad != null) return nearbyPad;
        if (preferField)
            foreach (var footprint in Board.Footprints.AsEnumerable().Reverse())
                foreach (var field in footprint.Texts.Where(text => text.FootprintField != null))
                    if (Eligible(field) && HitsText(field, footprint, point)) return field;
        if (Board.Vias.LastOrDefault(via => Eligible(via) && via.HitTest(point, tolerance)) is { } hitVia) return hitVia;
        if (Board.Texts.LastOrDefault(text => Eligible(text) && HitsText(text, null, point)) is { } hitText) return hitText;
        foreach (var fp in Board.Footprints.AsEnumerable().Reverse())
            foreach (var text in fp.Texts)
                if (Eligible(text) && HitsText(text, fp, point)) return text;
        var footprintHit = Board.Footprints.Where(fp => Eligible(fp) && fp.HitTest(point, tolerance))
            .MinBy(fp => fp.BoundingBox.Width * fp.BoundingBox.Height);
        return footprintHit ?? Track()
            ?? Board.AllItems().LastOrDefault(item => item is not (PcbText or PcbTrack or PcbVia or PcbFootprint) &&
                Eligible(item) && item.HitTest(point, tolerance))
            ?? (!ZoneOutline && ObjectAppearance.Shown(PcbObjectKind.ZoneFill)
                ? Board.Zones.LastOrDefault(zone => Eligible(zone) && zone.ContainsFill(point, Visible)) : null);
    }

    private IEnumerable<PcbItem> PickableItems()
    {
        foreach (var item in Board.AllItems())
        {
            if (CanPick(item)) yield return item;
            if (item is not PcbFootprint fp) continue;
            foreach (var pad in fp.Pads.Where(CanPick)) yield return pad;
            foreach (var text in fp.Texts.Where(CanPick)) yield return text;
        }
    }

    private static System.Drawing.Drawing2D.GraphicsPath PadSelectionOutline(PcbFootprint owner, PcbPad pad)
    {
        float width = pad.Size.Width, height = pad.Size.Height;
        PcbPoint offset = default;
        PadShape? shape = null;
        if (pad.Type == PadType.NPTH && pad.Drill > 0)
        {
            width = pad.Drill;
            height = pad.DrillHeight > 0 ? pad.DrillHeight : width;
            offset = pad.DrillOffset;
            shape = PadShape.Oval;
        }

        width = Math.Max(.001f, width);
        height = Math.Max(.001f, height);
        var outline = pad.CreateOutline(new RectangleF(offset.X - width / 2, offset.Y - height / 2, width, height), shape);
        var center = owner.PadPosition(pad);
        using var transform = new System.Drawing.Drawing2D.Matrix();
        transform.Translate(center.X, center.Y);
        transform.Rotate(-pad.Angle);
        outline.Transform(transform);
        return outline;
    }

    private RectangleF SelectionBounds(PcbItem item)
    {
        if (item is PcbPad pad && OwnerOf(pad) is { } owner)
        {
            using var outline = PadSelectionOutline(owner, pad);
            return outline.GetBounds();
        }
        if (item is PcbText text)
        {
            var footprint = OwnerOf(text);
            var point = footprint?.TextPosition(text) ?? text.At;
            var lines = PcbBoardSettings.ExpandVariables(Board, footprint?.TextValue(text) ?? text.Text).ReplaceLineEndings("\n").Split('\n');
            float width = Math.Max(0.1f, lines.Max(line => line.Length) * text.TextWidth * (text.FootprintField != null ? 0.85f : 0.65f));
            float height = text.Size * lines.Length * 1.35f;
            float x = text.DrawHorizontal == "center" ? -width / 2 : text.DrawHorizontal == "right" ? -width : 0;
            float y = text.DrawVertical == "center" ? -height / 2 : text.DrawVertical == "bottom" ? -height : 0;
            PcbPoint[] corners = [new(x, y), new(x + width, y), new(x, y + height), new(x + width, y + height)];
            var positions = corners.Select(corner => point + RotatePoint(
                text.Mirrored ? new PcbPoint(-corner.X, corner.Y) : corner, -text.DrawAngle)).ToArray();
            return RectangleF.FromLTRB(positions.Min(p => p.X), positions.Min(p => p.Y),
                positions.Max(p => p.X), positions.Max(p => p.Y));
        }
        return item.BoundingBox;
    }

    private void NotifySelection()
    {
        SelectionChanged?.Invoke(this, EventArgs.Empty);
        Invalidate();
    }

    internal void EditSelectedProperties()
    {
        if (_selected.Count == 1 && PcbItemEditor.Edit(this, Board, _selected[0], OwnerOf(_selected[0])))
        {
            RecordEdit();
            NotifySelection();
        }
    }
}
