using System.Drawing.Drawing2D;
using KiCadDesigner.PCB;

namespace KiCadDesigner.Controls;

public partial class PcbCanvas
{
    private RouteCorner _routeCorner = RouteCorner.Straight45;
    private bool? _routePosture;
    private bool _manualPosture;
    private bool _routeMousePosture = true;
    private bool _fixAllRouteSegments;
    private bool _routeNetWidth = true;
    private bool _tryOtherPosture = true;
    private PcbRouteClearance? _routeClearance;
    private List<PcbTrack> _routePreview = [];
    private bool _routeBlocked;
    private PendingRouteVia? _routeVia;
    private readonly List<RouteStep> _routeSteps = [];
    private Point _routeMouse;
    private System.Windows.Forms.Timer? _routePreviewTimer;
    private Point? _previewPausedAt;
    private ContextMenuStrip? _routeMenu;
    private (PcbLayer First, PcbLayer Second) _routeLayerPair = (PcbLayer.FCu, PcbLayer.BCu);
    internal event EventHandler<PcbLayer>? RouteLayerChanged;

    private sealed record PendingRouteVia(string Kind, PcbLayer Layer);
    private sealed record RouteStep(PcbPoint Start, PcbLayer Layer, string Net, PcbTrack[] Tracks, PcbVia? Via, Point Click, RouteZoneFill[] ChangedZones);

    private sealed record RouteZoneFill(PcbZone Zone, PcbZoneFill[] Fills, bool NeededRefill);

    private RouteZoneFill[] InvalidateRouteFills(PcbTrack[] tracks, PcbVia? via)
    {
        var strokes = tracks.Select(track => (track.Layer, Shape: PcbCopperShape.Track(track),
            Clearance: Board.TrackRules.Clearance(track.Net))).ToList();
        if (via != null)
        {
            var shape = PcbCopperShape.Via(via);
            var clearance = Board.TrackRules.Clearance(via.Net);
            strokes.AddRange(Board.CopperStack().Where(via.ConnectsLayer).Select(layer => (layer, shape, clearance)));
        }

        var changed = new List<RouteZoneFill>();
        foreach (var zone in Board.Zones.Where(zone => zone.IsCopperZone && zone.Filled && zone.Polygon.Count >= 3))
        {
            bool intersects = strokes.Any(stroke => zone.IsOnLayer(stroke.Layer) &&
                stroke.Shape.Touches(PcbCopperShape.Fill(new PcbZoneFill(stroke.Layer, zone.Polygon.ToArray())),
                    Math.Max(Math.Max(stroke.Clearance, Board.DesignRuleMinClearance), zone.Clearance)));
            if (!intersects) continue;
            changed.Add(new(zone, zone.Fills.ToArray(), zone.NeedsRefill));
            zone.InvalidateFill();
        }
        return changed.ToArray();
    }

    private (PcbLayer Layer, RoutingTarget Target)? ClickedRoutingTrack(Point location)
    {
        var point = _vt.ToWorld(location);
        float tolerance = 3 / _vt.Scale;
        PcbTrack? nearest = null;
        PcbPoint nearestCenter = default;
        float best = float.PositiveInfinity;
        bool exact = false;
        foreach (var track in Board.Tracks)
        {
            if (!PcbLayerInfo.IsCopper(track.Layer) || !IsLayerVisible(track.Layer) ||
                !ObjectVisible(track) || !ShownBySelection(track) ||
                !PcbCopperShape.Overlaps(track.BoundingBox, new(point.X, point.Y, 0, 0), tolerance))
                continue;
            IReadOnlyList<PcbPoint> points = track.ArcVertices ?? [track.Start, track.End];
            for (int i = 1; i < points.Count; i++)
            {
                var start = points[i - 1];
                var vector = points[i] - start;
                var delta = point - start;
                float length = vector.X * vector.X + vector.Y * vector.Y;
                float along = length <= 0 ? 0 : Math.Clamp((delta.X * vector.X + delta.Y * vector.Y) / length, 0, 1);
                var center = start + new PcbPoint(vector.X * along, vector.Y * along);
                float distance = center.DistanceTo(point);
                bool onCopper = distance <= track.Width / 2;
                if (distance > track.Width / 2 + tolerance || exact && !onCopper) continue;
                if (onCopper == exact && (distance > best + .001f ||
                    Math.Abs(distance - best) <= .001f && track.Layer != ActiveLayer)) continue;
                nearest = track;
                nearestCenter = center;
                best = distance;
                exact = onCopper;
            }
        }
        return nearest == null ? null : (nearest.Layer, new RoutingTarget(nearestCenter, nearest.Net, "트랙", true));
    }

    private void StartRoute(Point location, PcbPoint position, RoutingTarget? target)
    {
        _drawing = true;
        _routeNet = target?.Net ?? "";
        _routeSteps.Clear();
        _routeSegments.Clear();
        _routeVia = null;
        _manualPosture = false;
        _routePosture = null;
        _routeClearance = null;
        _drawStart = _drawCursor = position;
        if (_routeNetWidth)
        {
            var existing = Board.Tracks.LastOrDefault(track => track.Layer == ActiveLayer && track.Net == _routeNet &&
                track.HitTest(position, .001f));
            TrackWidth = Math.Max(existing?.Width ?? Board.TrackRules.RoutingWidth(_routeNet, Board.DesignRuleTrackWidth), Board.TrackRules.MinimumWidth);
        }
        UpdateRoutePreview(location);
        StatusChanged?.Invoke(this, "배선 중 · 우클릭 라우터 메뉴 · / 방향 전환 · Esc 취소");
    }

    private void UpdateRoutePreview(Point location, bool committing = false, bool pointerMotion = false)
    {
        _routePreviewTimer?.Stop();
        if (!_drawing || _boardFrame.IsNavigating && !committing) return;
        _previewPausedAt = null;
        _routeMouse = location;
        _routeTarget = RoutingEndpoint(location);
        _drawCursor = _routeTarget is { Compatible: true } target ? target.At : SnapToGrid(_vt.ToWorld(location));
        if (!_manualPosture && _routeMousePosture)
        {
            float dx = Math.Abs(_drawCursor.X - _drawStart.X), dy = Math.Abs(_drawCursor.Y - _drawStart.Y);
            float pixels = _drawCursor.DistanceTo(_drawStart) * _vt.Scale;
            if (pixels < 3) _routePosture = null;
            else if (pixels >= 10 && _routePosture == null)
                _routePosture = _routeCorner is RouteCorner.Straight90 or RouteCorner.Rounded90 ?
                    dy > dx : Math.Min(dx, dy) > Math.Max(dx, dy) * .41421356f;
        }
        string net = _routeNet.Length != 0 ? _routeNet : _routeTarget?.Net ?? "";
        SetRoutingHighlight(net);
        var via = PreviewVia(net);
        bool wasBlocked = _routeBlocked;
        bool posture = _routePosture ?? false;
        _routePreview = PcbRoutePath.Build(_drawStart, _drawCursor, _routeCorner, posture, ActiveLayer, net, TrackWidth);
        bool invalidTarget = _routeTarget is { Compatible: false } && _routeVia == null || _routeVia != null && via == null;
        _routeBlocked = invalidTarget;
        if (!invalidTarget && RealTimeRouteDrc && (_routePreview.Count > 0 || via != null))
        {
            _routeClearance ??= new PcbRouteClearance(Board, _routeSegments, _routeSteps.Select(step => step.Via).OfType<PcbVia>());
            RectangleF? visible = committing ? null : _vt.RectToWorld(ClientRectangle);
            _routeBlocked = !_routeClearance.CanPlace(_routePreview, via, visible);
            if (_routeBlocked && _tryOtherPosture && !_manualPosture && _routeTarget is not { Compatible: false })
            {
                var alternate = PcbRoutePath.Build(_drawStart, _drawCursor, _routeCorner, !posture, ActiveLayer, net, TrackWidth);
                if (_routeClearance.CanPlace(alternate, via, visible))
                {
                    _routePreview = alternate;
                    _routeBlocked = false;
                }
            }
        }
        if (_routeBlocked && (!wasBlocked || committing)) StatusChanged?.Invoke(this, via == null
            ? "다른 넷 또는 설계 간격 위반 · 배치할 수 없습니다."
            : $"비아 배치 불가 · {PcbLayerInfo.Name(_routeVia!.Layer)} 방향의 동박과 홀 간격을 확인하세요.");
        else if (wasBlocked && !_routeBlocked) StatusChanged?.Invoke(this, "배선 중 · 클릭으로 배치");
        if (!pointerMotion) RoutingToolbarChanged?.Invoke(this, EventArgs.Empty);
        InvalidateRouteOverlay();
    }

    private void QueueRoutePreview(Point location)
    {
        if (_previewPausedAt == location || _routeMouse == location) return;
        _routeMouse = location;
        if (_routePreviewTimer == null)
        {
            _routePreviewTimer = new System.Windows.Forms.Timer { Interval = 16 };
            _routePreviewTimer.Tick += (_, _) => UpdateRoutePreview(_routeMouse, pointerMotion: true);
        }
        _routePreviewTimer.Start();
    }

    private PcbVia? PreviewVia(string net)
    {
        if (_routeVia is not { } pending) return null;
        var stack = Board.CopperStack();
        int a = Array.IndexOf(stack.ToArray(), ActiveLayer), b = Array.IndexOf(stack.ToArray(), pending.Layer);
        if (a < 0 || b < 0 || a == b || !IsLayerVisible(pending.Layer)) return null;
        var dimensions = RoutingViaDimensions(net, pending.Kind);
        return new PcbVia
        {
            Uuid = Guid.NewGuid().ToString("D"), At = _drawCursor, Net = net, ViaKind = pending.Kind,
            Size = dimensions.Size,
            Drill = dimensions.Drill,
            LayerFrom = pending.Kind.Length == 0 ? PcbLayer.FCu : stack[Math.Min(a, b)],
            LayerTo = pending.Kind.Length == 0 ? PcbLayer.BCu : stack[Math.Max(a, b)]
        };
    }

    private void PlaceRoute(Point location, bool finish, bool keepLayer = false)
    {
        UpdateRoutePreview(location, committing: true);
        if (_routeBlocked || !IsLayerVisible(ActiveLayer)) return;
        bool reached = _routeTarget != null && _routePreview.Count > 0 && _routeVia == null;
        string net = _routeNet.Length != 0 ? _routeNet : _routeTarget?.Net ?? "";
        var via = PreviewVia(net);
        var fixedTracks = _routePreview.ToArray();
        bool completing = finish || reached;
        if (!finish && !reached && via == null && !_fixAllRouteSegments && fixedTracks.Length > 1)
            fixedTracks = fixedTracks.Length > 2 && fixedTracks[^2].Mid != null ? fixedTracks[..^2] : fixedTracks[..^1];
        if (fixedTracks.Length != 0 || via != null)
        {
            var changedZones = InvalidateRouteFills(fixedTracks, via);
            _routeSteps.Add(new(_drawStart, ActiveLayer, _routeNet, fixedTracks, via, location, changedZones));
            _routeNet = net;
            foreach (var track in _routeSegments) track.Net = net;
            foreach (var previousVia in _routeSteps.Select(step => step.Via).OfType<PcbVia>()) previousVia.Net = net;
            foreach (var track in fixedTracks)
            {
                Board.Add(track);
                _routeSegments.Add(track);
            }
            if (via != null)
            {
                Board.Add(via);
                var destination = _routeVia!.Layer;
                _routeVia = null;
                if (!keepLayer)
                {
                    SetRoutingLayer(destination);
                    StatusChanged?.Invoke(this, $"비아 배치 완료 · {PcbLayerInfo.Name(destination)}에서 배선 중" +
                        (changedZones.Length == 0 ? "" : " · 배선을 마친 뒤 B로 영역 다시 채우기"));
                }
            }
            if (via == null && changedZones.Length != 0)
                StatusChanged?.Invoke(this, "배선을 마친 뒤 B로 동박 영역을 다시 채우세요.");
            _drawStart = via?.At ?? fixedTracks[^1].End;
            if (!_manualPosture) _routePosture = null;
        }
        int removed = completing && RemoveRouteLoops ? PcbRouteLoopRemoval.Remove(Board, _routeSegments) : 0;
        if (fixedTracks.Length != 0 || via != null || removed != 0)
            RecordEdit(preserveRouteClearance: !completing);
        if (completing) EndRoute();
        else UpdateRoutePreview(location);
        if (removed != 0) StatusChanged?.Invoke(this, $"기존 중복 배선 {removed}개 제거됨");
    }

    private void EndRoute()
    {
        _routePreviewTimer?.Stop();
        _previewPausedAt = null;
        _drawing = false;
        SetRoutingHighlight(null);
        _routeVia = null;
        _routePreview.Clear();
        _routeSteps.Clear();
        _routeSegments.Clear();
        _routeClearance = null;
        _routeTarget = null;
        if (_routeNetWidth) ApplyRoutingTrackWidth(null);
        RoutingToolbarChanged?.Invoke(this, EventArgs.Empty);
        Invalidate();
    }

    private void UndoRouteStep()
    {
        _routePreviewTimer?.Stop();
        _routePreview.Clear();
        _routeVia = null;
        _routeTarget = null;
        _routeBlocked = false;
        _previewPausedAt = PointToClient(MousePosition);
        _routeMouse = _previewPausedAt.Value;
        if (_routeSteps.Count == 0)
        {
            _drawCursor = _drawStart;
            InvalidateRouteOverlay();
            RoutingToolbarChanged?.Invoke(this, EventArgs.Empty);
            return;
        }
        var step = _routeSteps[^1];
        _routeSteps.RemoveAt(_routeSteps.Count - 1);
        foreach (var track in step.Tracks)
        {
            Board.Remove(track);
            _routeSegments.Remove(track);
        }
        if (step.Via != null) Board.Remove(step.Via);
        foreach (var change in step.ChangedZones)
        {
            change.Zone.Fills.Clear();
            change.Zone.Fills.AddRange(change.Fills);
            change.Zone.Filled = true;
            change.Zone.NeedsRefill = change.NeededRefill;
        }
        _drawStart = step.Start;
        _drawCursor = step.Start;
        _routeNet = step.Net;
        foreach (var track in _routeSegments) track.Net = _routeNet;
        foreach (var previousVia in _routeSteps.Select(previous => previous.Via).OfType<PcbVia>()) previousVia.Net = _routeNet;
        SetRoutingLayer(step.Layer);
        if (!_manualPosture) _routePosture = null;
        SetRoutingHighlight(_routeNet);
        RecordEdit(preserveRouteClearance: true);
        RoutingToolbarChanged?.Invoke(this, EventArgs.Empty);
        StatusChanged?.Invoke(this, "배선 한 단계 되돌림 · 마우스를 움직여 계속 배선");
    }

    private void SetRoutingLayer(PcbLayer layer)
    {
        ActiveLayer = layer;
        if (!IsLayerChecked(layer)) SetLayerVisibility(layer, true);
        RouteLayerChanged?.Invoke(this, layer);
    }

    internal bool RequestRoutingLayer(PcbLayer layer)
    {
        if (!_drawing || CurrentTool != PcbTool.Track) return false;
        if (!VisibleRoutingLayers().Contains(layer))
        {
            StatusChanged?.Invoke(this, "배선 중에는 표시 중인 구리 레이어만 선택할 수 있습니다.");
            return true;
        }
        _routeVia = layer == ActiveLayer ? null : new("", layer);
        UpdateRouteViaStatus();
        return true;
    }

    private void StepRoutingLayer(int offset) => CycleElectricalLayer(offset);

    private void UpdateRouteViaStatus()
    {
        UpdateRoutePreview(_routeMouse);
        if (_routeBlocked) return;
        StatusChanged?.Invoke(this, _routeVia is { } via
            ? $"비아 미리보기 · 클릭하여 {PcbLayerInfo.Name(via.Layer)}에서 배선 계속"
            : "배선 중 · V 비아 배치 · Esc 종료");
    }

    private void FinishRouteByDoubleClick(Point location)
    {
        if (_routeSteps.LastOrDefault() is { Via: { } via } step &&
            _drawStart == via.At && Math.Abs(step.Click.X - location.X) <= SystemInformation.DoubleClickSize.Width &&
            Math.Abs(step.Click.Y - location.Y) <= SystemInformation.DoubleClickSize.Height)
        {
            SetRoutingLayer(step.Layer);
            EndRoute();
            return;
        }
        PlaceRoute(location, finish: true, keepLayer: true);
    }

    private void SwitchRoutePosture()
    {
        _manualPosture = true;
        _routePosture = !(_routePosture ?? false);
        UpdateRoutePreview(_routeMouse);
    }

    private void ArmRouteVia(string kind, bool choose)
    {
        if (!choose && _routeVia is { } armed && (kind.Length == 0 || armed.Kind == kind))
        {
            _routeVia = null;
            UpdateRouteViaStatus();
            return;
        }
        var stack = Board.CopperStack().ToArray();
        int current = Array.IndexOf(stack, ActiveLayer);
        if (current < 0) return;
        var targets = EligibleViaTargets(stack, current, kind);
        if (targets.Length == 0)
        {
            StatusChanged?.Invoke(this, "이 비아 형식에 사용할 수 있는 대상 구리 레이어가 없습니다.");
            return;
        }
        PcbLayer preferred = ActiveLayer == _routeLayerPair.Second ? _routeLayerPair.First : _routeLayerPair.Second;
        PcbLayer next = targets.Contains(preferred) ? preferred : targets[0];
        if (kind.Length == 0 && !choose && _routeNet.Length != 0)
        {
            var destination = targets.Select(layer => (Layer: layer, Target: RoutingEndpoint(_routeMouse, layer)))
                .Where(item => item.Target?.Net == _routeNet)
                .OrderBy(item => item.Target!.At.DistanceTo(_vt.ToWorld(_routeMouse)))
                .Select(item => (PcbLayer?)item.Layer).FirstOrDefault();
            next = destination ?? next;
        }
        if (choose)
        {
            if (PickViaTarget(targets, next) is not { } chosen) return;
            next = chosen;
        }
        _routeVia = new(kind, next);
        UpdateRouteViaStatus();
    }

    internal void ChooseViaSizes()
    {
        bool micro = RoutingViaKind == "micro";
        var presets = PcbBoardSettings.PresetVias(Board);
        var fallback = Board.TrackRules.RoutingVia(RouteInProgress ? _routeNet : "", micro,
            micro ? Math.Max(.3f, Board.DesignRuleViaSize / 2) : Board.DesignRuleViaSize,
            micro ? Math.Max(.1f, Board.DesignRuleViaDrill / 2) : Board.DesignRuleViaDrill);
        fallback = Board.TrackRules.ConstrainRoutingVia(micro, fallback.Size, fallback.Drill);
        (float Size, float Drill)? selected = micro ? _microViaPreset :
            _routeViaSize is { } size && _routeViaDrill is { } drill ? (size, drill) : null;
        using var dialog = new PcbViaSizesDialog(presets, fallback, selected,
            (diameter, hole) => Board.TrackRules.ValidVia(diameter, hole, micro));
        if (dialog.ShowDialog(this) != DialogResult.OK) return;

        bool changed = !presets.SequenceEqual(dialog.Presets);
        if (changed)
            PcbBoardSettings.SetPresetVias(Board, dialog.Presets);
        ApplyRoutingViaSize(dialog.SelectedSize);
        CommitRoutingSizes(changed);
    }

    internal void ChooseTrackWidths()
    {
        var presets = PcbBoardSettings.PresetTrackWidths(Board);
        var fallback = Math.Max(Board.TrackRules.RoutingWidth(RouteInProgress ? _routeNet : "", Board.DesignRuleTrackWidth),
            Board.TrackRules.MinimumWidth);
        using var dialog = new PcbViaSizesDialog(presets.Select(width => (width, 0f)), (fallback, 0),
            _routeNetWidth ? null : (TrackWidth, 0), (width, _) => CanRouteTrackWidth(width), track: true);
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        var widths = dialog.Presets.Select(size => size.Size).ToArray();
        bool changed = !presets.SequenceEqual(widths);
        if (changed) PcbBoardSettings.SetPresetTrackWidths(Board, widths);
        ApplyRoutingTrackWidth(dialog.SelectedSize?.Size);
        CommitRoutingSizes(changed);
    }

    private (float Size, float Drill)? _microViaPreset;

    internal void BeginTrackTool()
    {
        if (CurrentTool != PcbTool.Track) SetTool(PcbTool.Track);
        if (!VisibleRoutingLayers().Contains(ActiveLayer))
        {
            var available = VisibleRoutingLayers();
            if (available.Length > 0) SetRoutingLayer(available[0]);
        }
        Focus();
        StatusChanged?.Invoke(this, "배선 모드 · 시작할 배선이나 패드를 클릭하세요.");
    }

    internal void EditRouteLayerPair()
    {
        using var dialog = new PcbLayerPairDialog(Board, _routeLayerPair, LayerAppearance.BaseColor);
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        ApplyRouteLayerPair(dialog.ActivePair, dialog.Presets);
    }

    internal (PcbLayer First, PcbLayer Second) CurrentRoutingLayerPair => _routeLayerPair;

    private void ApplyRouteLayerPair((PcbLayer First, PcbLayer Second) pair, IReadOnlyList<PcbLayerPairPreset> presets)
    {
        if (pair == _routeLayerPair && presets.SequenceEqual(PcbBoardSettings.LayerPairPresets(Board))) return;
        _routeLayerPair = pair;
        PcbBoardSettings.SetLayerPairs(Board, pair, presets);
        RecordEdit();
        RoutingToolbarChanged?.Invoke(this, EventArgs.Empty);
        StatusChanged?.Invoke(this, $"배선 레이어 쌍 · {PcbLayerInfo.Name(pair.First)} / {PcbLayerInfo.Name(pair.Second)}");
    }

    internal void CycleRouteLayerPairPreset()
    {
        var saved = PcbBoardSettings.LayerPairPresets(Board);
        var stack = Board.CopperStack();
        var options = saved.Where(pair => pair.Enabled && stack.Contains(pair.First) && stack.Contains(pair.Second)).ToList();
        if (options.Count == 0)
        {
            StatusChanged?.Invoke(this, "사용 설정된 구리 레이어 쌍 프리셋이 없습니다.");
            return;
        }
        if (_manualRoutePair is { } manual && stack.Contains(manual.First) && stack.Contains(manual.Second) &&
            options.All(pair => (pair.First, pair.Second) != manual))
            options.Add(new(manual.First, manual.Second, true, "수동 설정"));
        int current = options.FindIndex(pair => (pair.First, pair.Second) == _routeLayerPair);
        if (current < 0) _manualRoutePair = _routeLayerPair;
        var next = options[(current + 1) % options.Count];
        ApplyRouteLayerPair((next.First, next.Second), saved);
    }

    private (PcbLayer First, PcbLayer Second)? _manualRoutePair;

    private PcbLayer[] VisibleRoutingLayers() => Board.CopperStack().Where(IsLayerVisible).ToArray();

    private void CycleElectricalLayer(int offset)
    {
        var stack = VisibleRoutingLayers();
        if (stack.Length == 0) return;
        int index = Array.IndexOf(stack, _routeVia?.Layer ?? ActiveLayer);
        var layer = stack[index < 0 ? (offset > 0 ? 0 : stack.Length - 1) :
            (index + offset + stack.Length) % stack.Length];
        if (!RequestRoutingLayer(layer)) SetRoutingLayer(layer);
    }

    internal bool ProcessRouteKey(Keys keys)
    {
        switch (keys)
        {
            case Keys.OemQuotes: CycleElectricalLayer(1); return true;
            case Keys.Shift | Keys.OemQuotes: CycleElectricalLayer(-1); return true;
            case Keys.Control | Keys.Shift | Keys.V: CycleRouteLayerPairPreset(); return true;
            case Keys.Shift | Keys.W:
            case Keys.Control | Keys.W: BeginTrackTool(); return true;
            case Keys.Control | Keys.Shift | Keys.Oemcomma: RouteSettings(); return true;
        }
        if (keys == (Keys.Shift | Keys.V))
        {
            ChooseViaSizes();
            return true;
        }
        if (!_drawing || CurrentTool != PcbTool.Track) return false;
        switch (keys)
        {
            case Keys.End: PlaceRoute(_routeMouse, finish: true); break;
            case Keys.Back: UndoRouteStep(); break;
            case Keys.Escape: EndRoute(); break;
            case Keys.OemQuestion: SwitchRoutePosture(); break;
            case Keys.Shift | Keys.Oemtilde: ClearNetHighlight(); break;
            case Keys.PageUp: RequestRoutingLayer(PcbLayer.FCu); break;
            case Keys.PageDown: RequestRoutingLayer(PcbLayer.BCu); break;
            case Keys.Add or (Keys.Shift | Keys.Oemplus): StepRoutingLayer(1); break;
            case Keys.Subtract or Keys.OemMinus: StepRoutingLayer(-1); break;
            case Keys.V: ArmRouteVia(_preferredViaKind, false); break;
            case Keys.Alt | Keys.Shift | Keys.V: ArmRouteVia("blind", false); break;
            case Keys.Control | Keys.V: ArmRouteVia("micro", false); break;
            case Keys.Shift | Keys.Oemcomma: ArmRouteVia("", true); break;
            case Keys.Alt | Keys.Shift | Keys.Oemcomma: ArmRouteVia("blind", true); break;
            default: return false;
        }
        return true;
    }

    private void PaintRoute(Graphics graphics)
    {
        var color = _routeBlocked ? Color.OrangeRed : _routingHighlightNet is { } net
            ? HighlightColor(net, _vt.ColorFor(ActiveLayer)) : _vt.ColorFor(ActiveLayer);
        using var edge = RealTimeRouteDrc
            ? new Pen(Color.FromArgb(85, color), Math.Max(2, (TrackWidth + Board.DesignRuleMinClearance * 2) * _vt.Scale))
                { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round }
            : null;
        using var copper = new Pen(color, Math.Max(1, TrackWidth * _vt.Scale)) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        foreach (var track in _routePreview)
        {
            PointF[] points = track.ArcVertices?.Select(_vt.ToScreen).ToArray() ?? [_vt.ToScreen(track.Start), _vt.ToScreen(track.End)];
            if (edge != null) graphics.DrawLines(edge, points);
            graphics.DrawLines(copper, points);
        }
        if (RoutingViaMarker() is { } via)
            PaintRoutingVia(graphics, via, color);
    }

    private PcbVia? RoutingViaMarker()
    {
        if (!_drawing || CurrentTool != PcbTool.Track || _previewPausedAt != null) return null;
        if (_routeVia != null)
            return PreviewVia(_routeNet.Length > 0 ? _routeNet : _routeTarget?.Net ?? "");

        var placed = _routeSteps.LastOrDefault()?.Via;
        return placed != null && placed.At == _drawStart &&
            placed.At.DistanceTo(_vt.ToWorld(_routeMouse)) * _vt.Scale <= 6 ? placed : null;
    }

    private void PaintRoutingVia(Graphics graphics, PcbVia via, Color color)
    {
        var center = _vt.ToScreen(via.At);
        float radius = Math.Max(5, via.Size * _vt.Scale / 2);
        float hole = Math.Clamp(radius * via.Drill / via.Size, 1.5f, radius - 1.5f);
        float haloRadius = radius + Math.Max(2, Board.DesignRuleMinClearance * _vt.Scale);
        var annulus = _routeBlocked ? Color.OrangeRed : Color.FromArgb(198, 204, 210);

        using var halo = new SolidBrush(Color.FromArgb(112, annulus));
        using var copper = new SolidBrush(annulus);
        bool back = ActiveLayer == PcbLayer.BCu || ActiveLayer != PcbLayer.FCu && BottomView;
        var drillColor = via.HoleTreatment.IsClosed(back, _defaultHoleTreatment) ? TreatedViaInk :
            via.ViaKind.Length == 0 ? ThroughViaInk : CanvasColors.Get("PCB", Theme.BgCanvas);
        using var drill = new SolidBrush(drillColor);
        using var mask = new Pen(Color.FromArgb(220, 216, 222, 229));
        using var cross = new Pen(Color.White);
        graphics.FillEllipse(halo, center.X - haloRadius, center.Y - haloRadius, haloRadius * 2, haloRadius * 2);
        graphics.FillEllipse(copper, center.X - radius, center.Y - radius, radius * 2, radius * 2);
        graphics.FillEllipse(drill, center.X - hole, center.Y - hole, hole * 2, hole * 2);
        if (_routeVia != null)
        {
            float opening = Math.Max(radius + 1, radius + Board.MaskMargin * _vt.Scale);
            graphics.DrawEllipse(mask, center.X - opening, center.Y - opening, opening * 2, opening * 2);
            using var centerDot = new SolidBrush(color);
            float dot = Math.Min(2f, hole * .45f);
            graphics.FillEllipse(centerDot, center.X - dot, center.Y - dot, dot * 2, dot * 2);
        }
        float arm = haloRadius + 6;
        graphics.DrawLine(cross, center.X - arm, center.Y, center.X + arm, center.Y);
        graphics.DrawLine(cross, center.X, center.Y - arm, center.X, center.Y + arm);
    }

    private ContextMenuStrip ShowRouteMenu(Point location)
    {
        _routeMenu?.Close();
        UpdateRoutePreview(location);
        var menu = new ContextMenuStrip { ShowImageMargin = true, ImageScalingSize = new Size(20, 20),
            BackColor = Theme.BgPrimary, ForeColor = Theme.TextPrimary };
        var images = new List<Image>();
        ToolStripMenuItem Item(ToolStripItemCollection items, string label, string icon, string shortcut, Action run)
        {
            var image = RouteIcon(icon);
            images.Add(image);
            var item = new ToolStripMenuItem(label, image) { ShortcutKeyDisplayString = shortcut };
            item.Click += (_, _) =>
            {
                menu.Close(ToolStripDropDownCloseReason.ItemClicked);
                BeginInvoke(() =>
                {
                    if (!_drawing || CurrentTool != PcbTool.Track) return;
                    Focus();
                    run();
                    if (!IsDisposed) Focus();
                });
            };
            items.Add(item);
            return item;
        }
        var list = menu.Items;
        Item(list, "취소", "cancel", "Esc", EndRoute);
        list.Add(new ToolStripSeparator());
        Item(list, "넷 강조 표시 삭제", "net", "~", () => ClearNetHighlight()).Enabled = HasManualHighlight;
        list.Add(new ToolStripSeparator());
        Item(list, "마침", "done", "End", () => PlaceRoute(location, true));
        Item(list, "마지막 세그먼트 되돌리기", "undo", "Backspace", UndoRouteStep).Enabled = _routeSteps.Count != 0;
        Item(list, "관통 비아 배치", "via", _preferredViaKind.Length == 0 ? "V" : "", () => ArmRouteVia("", false));
        Item(list, "블라인드/베리드 비아 배치", "blind", "Shift+Alt+V", () => ArmRouteVia("blind", false));
        Item(list, "마이크로비아 배치", "micro", "Ctrl+V", () => ArmRouteVia("micro", false));
        Item(list, "레이어를 선택하여 관통 비아 배치…", "layer", "<", () => ArmRouteVia("", true));
        Item(list, "레이어를 선택하여 블라인드/베리드 비아 배치…", "layer", "Alt+<", () => ArmRouteVia("blind", true));
        Item(list, "레이어를 선택하여 마이크로비아 배치…", "layer", "", () => ArmRouteVia("micro", true));
        Item(list, "배선 방향 전환", "corner", "/", SwitchRoutePosture);
        var corners = Item(list, "배선 코너 모드", "round", "", () => { });
        foreach (var (mode, name) in new[]
        {
            (RouteCorner.Straight45,"45° 직선"),(RouteCorner.Rounded45,"45° 둥근 모서리"),
            (RouteCorner.Straight90,"90° 직선"),(RouteCorner.Rounded90,"90° 둥근 모서리"),(RouteCorner.Free,"자유 각도")
        })
            Item(corners.DropDownItems, name, mode is RouteCorner.Rounded45 or RouteCorner.Rounded90 ? "round" : "corner", "", () =>
            {
                _routeCorner = mode;
                _routePosture = null;
                _manualPosture = false;
                UpdateRoutePreview(location);
            }).Checked = _routeCorner == mode;
        list.Add(new ToolStripSeparator());
        var widths = Item(list, "배선/비아 크기 선택", "via", "", () => { });
        Item(widths.DropDownItems, "기존 배선/보드 기본 폭 사용", "done", "", () => ToolbarChangeWidth(null)).Checked = _routeNetWidth;
        var presetWidths = PcbBoardSettings.PresetTrackWidths(Board);
        foreach (float width in presetWidths.Length > 0 ? presetWidths : new[] { .15f, .2f, .25f, .3f, .5f, .75f, 1f })
        {
            var choice = Item(widths.DropDownItems, $"{width:0.####} mm", "corner", "", () => ToolbarChangeWidth(width));
            choice.Enabled = CanRouteTrackWidth(width);
            choice.Checked = !_routeNetWidth && Math.Abs(width - TrackWidth) < .00005f;
        }
        Item(widths.DropDownItems, "배선 폭 프리셋 관리…", "corner", "", ChooseTrackWidths);
        Item(widths.DropDownItems, "넷 클래스 비아 크기 사용", "via", "", () => ToolbarChangeViaSize(null))
            .Checked = SelectedRoutingViaSize == null;
        foreach (var preset in PcbBoardSettings.PresetVias(Board))
        {
            var choice = Item(widths.DropDownItems, $"비아 {preset.Size:0.####} / {preset.Drill:0.####} mm", "via", "",
                () => ToolbarChangeViaSize(preset));
            choice.Checked = SelectedRoutingViaSize == preset;
            choice.Enabled = CanRouteViaSize(preset);
        }
        Item(widths.DropDownItems, "비아 크기 선택 및 편집…", "via", "Shift+V", ChooseViaSizes);
        Item(widths.DropDownItems, "배선/비아 치수 입력…", "settings", "", RouteSizes);
        Item(list, "대화형 라우터 설정…", "settings", "Ctrl+<", RouteSettings);
        list.Add(new ToolStripSeparator());
        var zoom = Item(list, "줌", "zoom", "", () => { });
        Item(zoom.DropDownItems, "확대", "zoom", "", () => OnMouseWheel(this, new MouseEventArgs(MouseButtons.None, 0, location.X, location.Y, 120)));
        Item(zoom.DropDownItems, "축소", "zoom", "", () => OnMouseWheel(this, new MouseEventArgs(MouseButtons.None, 0, location.X, location.Y, -120)));
        Item(zoom.DropDownItems, "화면에 맞춤", "zoom", "", ZoomFit);
        var grid = Item(list, "그리드", "grid", "", () => { });
        Item(grid.DropDownItems, "그리드 표시", "grid", "", () => SetObjectVisibility(PcbObjectKind.Grid, !ShowGrid)).Checked = ShowGrid;
        foreach (float size in new[] { .1f, .25f, .5f, 1f })
            Item(grid.DropDownItems, $"{size:0.##} mm", "grid", "", () =>
            {
                GridMm = SnapMm = size;
                UpdateRoutePreview(location);
            }).Checked = Math.Abs(GridMm - size) < .0001f;
        menu.Closed += (_, _) => BeginInvoke(() =>
        {
            if (ReferenceEquals(_routeMenu, menu)) _routeMenu = null;
            menu.Dispose();
            foreach (var image in images) image.Dispose();
            if (FindForm()?.ContainsFocus == true) Focus();
        });
        _routeMenu = menu;
        menu.Show(this, location);
        return menu;
    }

    internal void RouteSizes()
    {
        using var dialog = new ThemedDialog { Text = "배선/비아 크기", ClientSize = new Size(335, 156),
            StartPosition = FormStartPosition.CenterParent, FormBorderStyle = FormBorderStyle.FixedDialog,
            ShowInTaskbar = false, MinimizeBox = false, MaximizeBox = false };
        NumericUpDown SizeField(string label, float current, int y)
        {
            var number = new NumericUpDown { Left = 165, Top = y, Width = 150, DecimalPlaces = 4,
                Minimum = .0001m, Maximum = 100, Increment = .05m, Value = Math.Clamp((decimal)current, .0001m, 100) };
            dialog.Controls.Add(new Label { Text = label, Left = 15, Top = y + 3, Width = 145 });
            dialog.Controls.Add(number);
            return number;
        }
        var width = SizeField("배선 폭 (mm)", TrackWidth, 10);
        var via = ToolbarViaSize;
        var diameter = SizeField("비아 직경 (mm)", via.Size, 42);
        var drill = SizeField("비아 드릴 (mm)", via.Drill, 74);
        var ok = new Button { Text = "확인", Left = 160, Top = 115, DialogResult = DialogResult.OK };
        var cancel = new Button { Text = "취소", Left = 243, Top = 115, DialogResult = DialogResult.Cancel };
        dialog.Controls.AddRange([ok, cancel]);
        dialog.AcceptButton = ok; dialog.CancelButton = cancel;
        ok.Click += (_, _) =>
        {
            bool validWidth = CanRouteTrackWidth((float)width.Value);
            if (validWidth && CanRouteViaSize(((float)diameter.Value, (float)drill.Value))) return;
            dialog.DialogResult = DialogResult.None;
            MessageBox.Show(dialog, validWidth ? "비아 직경, 드릴 및 환형 링의 기판 최소 치수를 확인하세요."
                : "배선 폭이 기판에서 허용하는 최소 폭 이상인지 확인하세요.", dialog.Text);
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        ApplyRoutingTrackWidth((float)width.Value);
        ApplyRoutingViaSize(((float)diameter.Value, (float)drill.Value));
        CommitRoutingSizes(false);
    }

    private float? _routeViaSize;
    private float? _routeViaDrill;

    internal void RouteSettings()
    {
        using var dialog = new ThemedDialog { Text = "대화형 라우터 설정", ClientSize = new Size(375, 195),
            StartPosition = FormStartPosition.CenterParent, FormBorderStyle = FormBorderStyle.FixedDialog,
            ShowInTaskbar = false, MinimizeBox = false, MaximizeBox = false };
        CheckBox Setting(string text, bool value, int y)
        {
            var box = new CheckBox { Text = text, Checked = value, Left = 16, Top = y, AutoSize = true };
            dialog.Controls.Add(box);
            return box;
        }
        var mouse = Setting("마우스 움직임으로 배선 방향 결정", _routeMousePosture, 14);
        var fix = Setting("클릭할 때 미리보기의 모든 구간 확정", _fixAllRouteSegments, 48);
        var alternate = Setting("충돌 시 반대 꺾임 방향도 검사", _tryOtherPosture, 82);
        var drc = Setting("실시간 DRC로 배선·비아 간격 검사", RealTimeRouteDrc, 116);
        var ok = new Button { Text = "확인", Left = 202, Top = 154, DialogResult = DialogResult.OK };
        var cancel = new Button { Text = "취소", Left = 285, Top = 154, DialogResult = DialogResult.Cancel };
        dialog.Controls.AddRange([ok, cancel]);
        dialog.AcceptButton = ok; dialog.CancelButton = cancel;
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        _routeMousePosture = mouse.Checked; _fixAllRouteSegments = fix.Checked; _tryOtherPosture = alternate.Checked;
        if (drc.Checked != RealTimeRouteDrc) SetRealTimeRouteDrc(drc.Checked);
        else UpdateRoutePreview(_routeMouse);
    }

    internal static Bitmap RouteIcon(string key)
    {
        var bitmap = new Bitmap(20, 20);
        using var g = Graphics.FromImage(bitmap);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var blue = new Pen(Color.FromArgb(34, 138, 191), 2) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        using var red = new SolidBrush(Color.FromArgb(193, 36, 68));
        using var fill = new SolidBrush(blue.Color);
        using var white = new Pen(Color.White, 1.6f);
        switch (key)
        {
            case "cancel":
                g.FillRectangle(red, 2, 2, 16, 16); g.DrawLine(white, 5, 5, 15, 15); g.DrawLine(white, 5, 15, 15, 5); break;
            case "done":
                g.FillEllipse(fill, 2, 2, 16, 16); g.DrawLines(white, [new(5, 10), new(8, 13), new(15, 6)]); break;
            case "via": case "blind": case "micro":
                g.DrawLine(blue, 3, 17, 17, 3);
                using (var ring = new Pen(Color.DarkOrange, key == "micro" ? 1.4f : 2.5f))
                    g.DrawEllipse(ring, 6, 6, 8, 8);
                if (key == "blind") g.DrawLine(white, 6, 15, 14, 15);
                break;
            case "layer":
                g.DrawLines(blue, [new(4, 6), new(10, 10), new(16, 6)]);
                g.FillPolygon(red, [new(4, 10), new(10, 13), new(16, 10), new(10, 17)]); break;
            case "pair":
                g.DrawLines(blue, [new(2, 10), new(6, 10), new(12, 4), new(18, 4)]);
                g.DrawLines(blue, [new(2, 16), new(8, 16), new(14, 10), new(18, 10)]);
                break;
            case "tune":
                g.DrawLines(blue, [new(2, 14), new(5, 14), new(5, 6), new(8, 6), new(8, 14),
                    new(11, 14), new(11, 6), new(14, 6), new(14, 14), new(18, 14)]);
                break;
            case "round":
                g.DrawArc(blue, 4, 5, 17, 17, 180, 90); g.DrawLine(blue, 4, 14, 4, 18); break;
            case "grid":
                for (int x = 4; x < 18; x += 5) for (int y = 4; y < 18; y += 5) g.FillEllipse(fill, x - 1, y - 1, 3, 3);
                break;
            case "zoom":
                g.DrawEllipse(blue, 3, 3, 10, 10); g.DrawLine(blue, 12, 12, 17, 17); break;
            case "undo":
                g.DrawLines(blue, [new(7, 4), new(3, 8), new(7, 12)]);
                g.DrawArc(blue, 4, 7, 12, 8, 180, 270); break;
            case "settings":
                g.DrawLine(blue, 4, 4, 16, 16); g.DrawLine(blue, 16, 4, 4, 16); g.DrawEllipse(blue, 1, 1, 6, 6); break;
            default:
                g.DrawLines(blue, [new(2, 15), new(7, 15), new(14, 7), new(18, 7)]); break;
        }
        return bitmap;
    }
}
