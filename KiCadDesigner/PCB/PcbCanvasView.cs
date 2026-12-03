using System.ComponentModel;
using System.Drawing.Drawing2D;
using KiCadDesigner.PCB;

namespace KiCadDesigner.Controls;

public partial class PcbCanvas
{
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal bool ShowNetNames { get; set; } = true;
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal bool TrackOutline { get => _vt.TrackOutline; set => _vt.TrackOutline = value; }
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal bool ZoneOutline { get => _vt.ZoneOutline; set => _vt.ZoneOutline = value; }
    internal bool BottomView { get; private set; }
    internal event EventHandler? ViewChanged;

    internal void FlipBoardView() => ChangeView(() =>
    {
        BottomView = !BottomView;
        _vt.FlipBoard = BottomView;
    });

    internal void MirrorView(bool horizontal) => ChangeView(() =>
    {
        if (horizontal) _vt.MirrorX = !_vt.MirrorX;
        else _vt.MirrorY = !_vt.MirrorY;
    });

    internal void RotateView() => ChangeView(() => _vt.QuarterTurns = (_vt.QuarterTurns + 1) % 4);

    private void ChangeView(Action change)
    {
        CancelSelectionBox();
        CancelFootprintMove();
        CancelTrackMove();
        var center = new PointF(ClientSize.Width / 2f, ClientSize.Height / 2f);
        var pivot = _vt.ToWorld(center);
        change();
        if (_fitOnResize) ZoomFit();
        else
        {
            var after = _vt.ToScreen(pivot);
            _vt.OffsetX += center.X - after.X;
            _vt.OffsetY += center.Y - after.Y;
        }
        _routeTarget = null;
        ViewChanged?.Invoke(this, EventArgs.Empty);
        Invalidate();
    }

    private PcbLayer LeadSilk => ActiveLayer switch
    {
        PcbLayer.BCu or PcbLayer.BSilkS or PcbLayer.BMask or PcbLayer.BPaste or
            PcbLayer.BAdhes or PcbLayer.BFab or PcbLayer.BCrtYd => PcbLayer.BSilkS,
        PcbLayer.FCu or PcbLayer.FSilkS or PcbLayer.FMask or PcbLayer.FPaste or
            PcbLayer.FAdhes or PcbLayer.FFab or PcbLayer.FCrtYd => PcbLayer.FSilkS,
        _ => BottomView ? PcbLayer.BSilkS : PcbLayer.FSilkS
    };

    private IEnumerable<PcbLayer> PaintLayers()
    {
        return _visibleLayers.Where(layer => IsLayerVisible(layer) && LayerAppearance.Opacity(layer) > 0 &&
            (!PcbLayerInfo.IsCopper(layer) || _vt.CopperStack!.Contains(layer)))
            .OrderBy(layer => layer == LeadSilk ? 7 :
                layer is PcbLayer.FMask or PcbLayer.BMask ? 6 :
                layer is PcbLayer.FPaste or PcbLayer.BPaste ? 5 :
                layer == ActiveLayer ? 4 :
                layer is PcbLayer.FCu or PcbLayer.BCu ? 2 :
                PcbLayerInfo.IsCopper(layer) ? 1 : 3);
    }

    private static PcbLayer? ItemLayer(PcbItem item) => item switch
    {
        PcbTrack track => track.Layer,
        PcbZone zone => zone.Layer,
        PcbGraphicLine line => line.Layer,
        PcbGraphicCircle circle => circle.Layer,
        PcbGraphicPath path => path.Layer,
        PcbText text => text.Layer,
        _ => null
    };

    private IReadOnlyList<PcbRatsnest.Connection>? _ratsnest;
    private PcbRatsnest.FootprintMove? _movingRatsnest;
    private string? _lastTextProject;
    private Func<string, string>? _textResolver;

    private void DrawConnections(Graphics graphics, RectangleF viewport)
    {
        if (!ObjectAppearance.Shown(PcbObjectKind.Ratsnest) || RatsnestMode == RatsnestMode.None || Isolating) return;
        _ratsnest ??= PcbRatsnest.Build(Board);
        using var pen = new Pen(Color.FromArgb(140, 0, 222, 228));
        foreach (var connection in _ratsnest)
        {
            if (_movingRatsnest?.Replaces(connection) == true) continue;
            if (Math.Max(connection.Start.X, connection.End.X) < viewport.Left ||
                Math.Min(connection.Start.X, connection.End.X) > viewport.Right ||
                Math.Max(connection.Start.Y, connection.End.Y) < viewport.Top ||
                Math.Min(connection.Start.Y, connection.End.Y) > viewport.Bottom) continue;
            if (HiddenRatsnestNets.Contains(connection.Net) || HiddenRatsnestClasses.Count != 0 &&
                Board.TrackRules.ClassesFor(connection.Net).Any(HiddenRatsnestClasses.Contains) ||
                RatsnestMode == RatsnestMode.VisibleLayers && !connection.Layers.Any(IsLayerVisible)) continue;
            var color = NetColorMode != NetColorMode.None && NetColor(connection.Net) is { } ink ?
                Color.FromArgb(190, ink) : Color.FromArgb(140, 0, 222, 228);
            var connectionInk = HighlightColor(connection.Net, color);
            pen.Color = SelectionFocus && !IsNetHighlighted(connection.Net)
                ? Color.FromArgb(connectionInk.A * BackgroundObjectOpacity / 100, connectionInk) : connectionInk;
            graphics.DrawLine(pen, _vt.ToScreen(connection.Start), _vt.ToScreen(connection.End));
        }
    }

    private void DrawFootprintMoveConnections(Graphics graphics)
    {
        if (_movingRatsnest == null) return;
        var background = CanvasColors.Get("PCB", Theme.BgCanvas);
        using var pen = new Pen(background.GetBrightness() > .55f
            ? Color.FromArgb(0, 112, 133) : Color.FromArgb(57, 211, 226), 1f);
        foreach (var line in _movingRatsnest.Connections())
            graphics.DrawLine(pen, _vt.ToScreen(line.Start), _vt.ToScreen(line.End));
    }

    private bool PaintItem(PcbItem item) => ShownBySelection(item) && ObjectVisible(item);
    private bool SelectionFocus => _selected.Count + _crossFootprints.Count + _crossPads.Count > 0;
    private bool _bomFootprintFocus;
    private int BackgroundObjectOpacity => _bomFootprintFocus ? 26 : 68;

    private sealed class TrackPens : IDisposable
    {
        private readonly Dictionary<(int Argb, float Width), Pen> _pens = new();

        internal Pen Get(Color color, float width)
        {
            var key = (color.ToArgb(), width);
            if (!_pens.TryGetValue(key, out var pen))
            {
                pen = new Pen(color, width) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                _pens.Add(key, pen);
            }
            return pen;
        }

        public void Dispose()
        {
            foreach (var pen in _pens.Values) pen.Dispose();
        }
    }

    private void DrawBoard(Graphics graphics, Rectangle renderArea)
    {
        var layers = PaintLayers().ToArray();

        var preview = _trackDrag?.PreviewTracks;
        var viewport = _vt.RectToWorld(renderArea);
        var items = Board.AllItems().Where(item => item is not PcbZone && ItemLayer(item) != null && PaintItem(item) &&
            PcbCopperShape.Overlaps(viewport, item.BoundingBox, 2 / _vt.Scale)).ToLookup(ItemLayer);
        var zones = Board.Zones.Where(zone => PaintItem(zone) &&
            PcbCopperShape.Overlaps(viewport, zone.BoundingBox, 2 / _vt.Scale)).ToArray();
        var footprints = Board.Footprints.Where(fp => PaintItem(fp) && CanvasSelection.Intersects(viewport, fp.BoundingBox)).ToArray();
        var state = graphics.Save();
        using var matrix = _vt.OrientationMatrix();
        graphics.Transform = matrix;
        var paint = _vt.Unoriented();
        using var trackPens = new TrackPens();
        paint.TrackStroke = trackPens.Get;
        if (_lastTextProject != Board.ProjectSettings)
        {
            _lastTextProject = Board.ProjectSettings;
            _textResolver = PcbBoardSettings.VariableResolver(Board);
        }
        paint.ResolveText = _textResolver;
        paint.DimInactive = _layerDisplay == PcbLayerDisplay.DimInactive;
        paint.NetInk = NetColorMode == NetColorMode.All ? NetColor : null;
        paint.IsNetHighlighted = HasNetHighlight ? IsNetHighlighted : null;
        paint.HighlightInk = HasNetHighlight ? HighlightColor : null;
        bool focusing = SelectionFocus;
        var netInk = paint.HighlightInk;
        Func<string?, Color, Color> subdued = (net, color) => _crossNets.Count != 0 && IsNetHighlighted(net)
            ? HighlightColor(net, color) : Color.FromArgb(color.A * BackgroundObjectOpacity / 100, color);
        Func<string?, Color, Color> emphasized = (_, color) => CrossProbeInk(color);
        paint.ZoneFillOpacity = ObjectAppearance.Shown(PcbObjectKind.ZoneFill) ? ObjectAppearance.Opacity(PcbObjectKind.ZoneFill) : 0;
        paint.ObjectOpacity = item => ObjectKind(item) is { } kind ? ObjectAppearance.Opacity(kind) : 100;

        var visibleVias = Board.Vias.Where(via => PaintItem(via) &&
            PcbCopperShape.Overlaps(viewport, via.BoundingBox, Math.Max(0, Board.MaskMargin) + 2 / _vt.Scale)).ToArray();
        var copperLayers = layers.Where(PcbLayerInfo.IsCopper).ToArray();
        var vias = visibleVias.ToLookup(via => copperLayers.Where(layer =>
            via.ConnectsLayer(layer)).Select(layer => (PcbLayer?)layer).LastOrDefault());
        foreach (var layer in layers)
        {
            bool Visible(PcbLayer candidate) => candidate == layer;
            foreach (var zone in zones)
                if (zone.IsOnLayer(layer)) DrawItem(zone, Visible);
            foreach (var item in items[layer])
            {
                if (preview != null && ReferenceEquals(item, _trackDrag!.Track)) continue;
                DrawItem(item, Visible);
            }
            foreach (var footprint in footprints)
            {
                if (footprint.Selected || _crossFootprints.Contains(footprint))
                    paint.HighlightInk = emphasized;
                else paint.HighlightInk = focusing ? subdued : netInk;
                footprint.DrawLayer(graphics, paint, Visible,
                    child => ObjectVisible(child) && (!Isolating || footprint.Selected || ShownBySelection(child)), layer);
                paint.HighlightInk = netInk;
            }
            if (PcbLayerInfo.IsCopper(layer))
            {
                foreach (var via in vias[layer]) DrawItem(via, Visible);
                if (preview != null && _trackDrag!.Track.Layer == layer)
                    foreach (var track in preview) track.Draw(graphics, paint, Visible);
            }
            else if (layer is PcbLayer.FMask or PcbLayer.BMask)
            {
                foreach (var via in visibleVias) DrawItem(via, Visible);
                foreach (var track in items[layer == PcbLayer.FMask ? PcbLayer.FCu : PcbLayer.BCu].OfType<PcbTrack>())
                    if (track.MaskLayer == layer && (preview == null || !ReferenceEquals(track, _trackDrag!.Track)))
                        DrawItem(track, Visible);
            }
        }

        void DrawItem(PcbItem item, Func<PcbLayer, bool> visible)
        {
            paint.HighlightInk = focusing ? item.Selected ? emphasized : subdued : netInk;
            item.Draw(graphics, paint, visible);
            paint.HighlightInk = netInk;
        }

        DrawBoardHoles(graphics, paint, viewport, footprints, visibleVias, copperLayers);

        if (CurrentTool == PcbTool.Footprint && _pendingFp != null)
        {
            _pendingFp.MoveTo(_drawCursor);
            _pendingFp.Draw(graphics, paint, IsLayerVisible);
        }
        graphics.Restore(state);

        DrawConnections(graphics, viewport);
        foreach (var footprint in footprints)
        {
            if (footprint.Selected)
            {
                var box = _vt.RectToScreen(footprint.BoundingBox);
                using var border = new Pen(Color.DeepSkyBlue, 2f);
                graphics.DrawRectangle(border, box.X, box.Y, box.Width, box.Height);
            }

            foreach (var pad in footprint.Pads)
            {
                if (!ObjectVisible(pad) || Isolating && !footprint.Selected && !ShownBySelection(pad)) continue;
                if (pad.Selected)
                {
                    using var outline = PadSelectionOutline(footprint, pad);
                    var origin = _vt.ToScreen(default);
                    var x = _vt.ToScreen(new PcbPoint(1, 0));
                    var y = _vt.ToScreen(new PcbPoint(0, 1));
                    using var toScreen = new Matrix(x.X - origin.X, x.Y - origin.Y, y.X - origin.X,
                        y.Y - origin.Y, origin.X, origin.Y);
                    outline.Transform(toScreen);
                    using var fill = new SolidBrush(Color.FromArgb(85, Color.DeepSkyBlue));
                    using var border = new Pen(Color.DeepSkyBlue, 2f);
                    graphics.FillPath(fill, outline);
                    graphics.DrawPath(border, outline);
                }
                if (string.IsNullOrEmpty(pad.Number)) continue;
                float shortSide = Math.Min(pad.Size.Width, pad.Size.Height) * _vt.Scale;
                if (shortSide < 7) continue;
                var layer = layers.LastOrDefault(layer => PcbLayerInfo.IsCopper(layer) && pad.HasCopper(layer, footprint.Layer),
                    (PcbLayer)(-1));
                if ((int)layer < 0) continue;
                var at = _vt.ToScreen(footprint.PadPosition(pad));
                if (!renderArea.Contains(Point.Round(at))) continue;
                float fontSize = Math.Clamp(shortSide * 0.7f / Math.Max(1, pad.Number.Length * 0.62f), 6, 25);
                DrawCanvasLabel(graphics, pad.Number, at, fontSize, 0, LabelAlpha(layer, pad.Net,
                    pad.Selected || footprint.Selected || _crossPads.Contains(pad) || _crossFootprints.Contains(footprint)) *
                    ObjectAppearance.Opacity(PcbObjectKind.Pads) / 100, bold: true);
            }
        }
    }

    private PcbTrack[] _visibleNetNameTracks = [];

    private void RenderNetNames(Graphics graphics)
    {
        var viewport = _vt.RectToWorld(ClientRectangle);
        var tracks = Board.Tracks.Where(track => PaintItem(track) && !ReferenceEquals(track, _trackDrag?.Track) &&
            !string.IsNullOrWhiteSpace(track.Net) &&
            PcbCopperShape.Overlaps(viewport, track.BoundingBox, 2 / _vt.Scale)).ToLookup(track => track.Layer);
        _visibleNetNameTracks = PaintLayers().Where(PcbLayerInfo.IsCopper).SelectMany(layer => tracks[layer]).ToArray();
        foreach (var track in _visibleNetNameTracks)
            DrawNetName(graphics, track, ClientRectangle);
        if (_trackDrag?.PreviewTracks is { } preview)
            foreach (var track in preview) DrawNetName(graphics, track, ClientRectangle);
    }

    private void DrawNetName(Graphics graphics, PcbTrack track, Rectangle renderArea)
    {
        if (string.IsNullOrWhiteSpace(track.Net)) return;
        bool navigating = _boardFrame.IsNavigating;
        float minimumLabelPoints = navigating ? 8 : 3;
        float size = track.Width * _vt.Scale * 0.73f;
        if (size < minimumLabelPoints * DeviceDpi / 72f) return;
        size = Math.Min(size, 18f * DeviceDpi / 96f);
        var path = track.ArcVertices;
        int middle = path?.Count / 2 ?? 0;
        var p1 = _vt.ToScreen(path is { Count: > 1 } ? path[middle - 1] : track.Start);
        var p2 = _vt.ToScreen(path is { Count: > 1 } ? path[middle] : track.End);
        var start = _vt.ToScreen(track.Start);
        var end = _vt.ToScreen(track.End);
        float length = MathF.Sqrt(MathF.Pow(end.X - start.X, 2) + MathF.Pow(end.Y - start.Y, 2));
        var at = new PointF((p1.X + p2.X) / 2, (p1.Y + p2.Y) / 2);
        if (!renderArea.Contains(Point.Round(at))) return;
        using var font = new Font("Segoe UI", size, GraphicsUnit.Pixel);
        if (graphics.MeasureString(track.Net, font).Width + 6 > length) return;
        float angle = MathF.Atan2(p2.Y - p1.Y, p2.X - p1.X) * 180 / MathF.PI;
        if (angle > 90) angle -= 180;
        if (angle < -90) angle += 180;
        if (navigating) BeginNavigationOverlay(graphics);
        DrawCanvasLabel(graphics, track.Net, at, size, angle, LabelAlpha(track.Layer, track.Net, track.Selected) *
            ObjectAppearance.Opacity(PcbObjectKind.Tracks) / 100, bold: false);
    }

    private int LabelAlpha(PcbLayer layer, string net, bool selected)
    {
        var color = _vt.ColorFor(layer);
        if (selected) return color.A;
        if (SelectionFocus && !IsNetHighlighted(net)) return color.A * BackgroundObjectOpacity / 100;
        if (_layerDisplay == PcbLayerDisplay.DimInactive && layer != ActiveLayer && !IsNetHighlighted(net))
            color = Color.FromArgb(color.A * 35 / 100, color);
        return HighlightColor(net, color).A;
    }

    private static void DrawCanvasLabel(Graphics graphics, string text, PointF at, float size, float angle,
        int alpha, bool bold)
    {
        using var font = new Font("Segoe UI", size, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);
        using var ink = new SolidBrush(Color.FromArgb(alpha, Color.White));
        using var shadow = new SolidBrush(Color.FromArgb(alpha * 3 / 4, Color.Black));
        using var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        var state = graphics.Save();
        graphics.TranslateTransform(at.X, at.Y);
        graphics.RotateTransform(angle);
        graphics.DrawString(text, font, shadow, 1, 1, format);
        graphics.DrawString(text, font, ink, 0, 0, format);
        graphics.Restore(state);
    }
}
