using KiCadDesigner.PCB;

namespace KiCadDesigner.Controls;

public partial class PcbCanvas
{
    private string _preferredViaKind = "";
    internal event EventHandler? RoutingToolbarChanged;
    internal event EventHandler? RoutingSizeSettingsChanged;
    internal bool RouteInProgress => _drawing && CurrentTool == PcbTool.Track;
    internal bool RealTimeRouteDrc { get; private set; } = true;
    internal bool RemoveRouteLoops => DesignerSettings.Current.PcbRemoveRouteLoops;

    internal void SetRemoveRouteLoops(bool enabled)
    {
        try { DesignerSettings.SavePreferences(DesignerSettings.Current with { PcbRemoveRouteLoops = enabled }); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        { StatusChanged?.Invoke(this, $"중복 배선 제거 설정을 저장하지 못했습니다. {error.Message}"); }
        RoutingToolbarChanged?.Invoke(this, EventArgs.Empty);
    }

    internal void SetRealTimeRouteDrc(bool enabled)
    {
        if (RealTimeRouteDrc == enabled) return;
        RealTimeRouteDrc = enabled;
        _routeClearance = null;
        StatusChanged?.Invoke(this, enabled ? "실시간 DRC 켜짐 · 배선과 비아의 간격 위반을 검사합니다."
            : "실시간 DRC 꺼짐 · 배선과 비아의 간격 위반을 허용합니다.");
        if (RouteInProgress) UpdateRoutePreview(_routeMouse);
        else RoutingToolbarChanged?.Invoke(this, EventArgs.Empty);
    }
    internal PcbLayer? PendingRoutingLayer => _routeVia?.Layer;
    internal string RoutingViaKind => _routeVia?.Kind ?? _preferredViaKind;
    internal RouteCorner RoutingCorner => _routeCorner;
    internal bool UseNetTrackWidth => _routeNetWidth;
    internal (float Size, float Drill)? SelectedRoutingViaSize => RoutingViaKind == "micro" ? _microViaPreset :
        _routeViaSize is { } size && _routeViaDrill is { } drill ? (size, drill) : null;
    internal bool CanRouteViaSize((float Size, float Drill) size) =>
        Board.TrackRules.ValidVia(size.Size, size.Drill, RoutingViaKind == "micro");
    internal bool CanRouteTrackWidth(float width) =>
        float.IsFinite(width) && width > 0 && width >= Board.TrackRules.MinimumWidth;
    internal PcbPad? ToolbarPad => _selected.Count == 1 ? _selected[0] as PcbPad : null;
    internal PcbFootprint? ToolbarFootprint => _selected.Count == 1 ?
        _selected[0] as PcbFootprint ?? OwnerOf(_selected[0]) : null;

    internal (float Size, float Drill) ToolbarViaSize =>
        RoutingViaDimensions(RouteInProgress ? _routeNet : "", RoutingViaKind);

    private (float Size, float Drill) RoutingViaDimensions(string net, string kind)
    {
        bool micro = kind == "micro";
        var defaults = Board.TrackRules.RoutingVia(net, micro,
            micro ? Math.Max(.3f, Board.DesignRuleViaSize / 2) : Board.DesignRuleViaSize,
            micro ? Math.Max(.1f, Board.DesignRuleViaDrill / 2) : Board.DesignRuleViaDrill);
        return Board.TrackRules.ConstrainRoutingVia(micro,
            micro ? _microViaPreset?.Size ?? defaults.Size : _routeViaSize ?? defaults.Size,
            micro ? _microViaPreset?.Drill ?? defaults.Drill : _routeViaDrill ?? defaults.Drill);
    }

    private PcbLayer[] EligibleViaTargets(PcbLayer[] stack, int start, string kind) =>
        stack.Where(layer => IsLayerVisible(layer) && layer != ActiveLayer &&
            (kind != "micro" || Math.Abs(Array.IndexOf(stack, layer) - start) == 1) &&
            (kind != "blind" || start != 0 && start != stack.Length - 1 ||
                layer != stack[0] && layer != stack[^1])).ToArray();

    private PcbLayer? PickViaTarget(PcbLayer[] targets, PcbLayer selected)
    {
        using var dialog = new ThemedDialog { Text = "비아 대상 레이어", ClientSize = new(300, 108),
            StartPosition = FormStartPosition.CenterParent, FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false, MinimizeBox = false, ShowInTaskbar = false };
        var choice = new ComboBox { Left = 12, Top = 12, Width = 272, DropDownStyle = ComboBoxStyle.DropDownList };
        choice.Items.AddRange(targets.Select(layer => (object)PcbLayerInfo.Name(layer)).ToArray());
        choice.SelectedIndex = Array.IndexOf(targets, selected);
        var ok = new Button { Text = "확인", Left = 126, Top = 62, DialogResult = DialogResult.OK };
        var cancel = new Button { Text = "취소", Left = 208, Top = 62, DialogResult = DialogResult.Cancel };
        dialog.Controls.AddRange([choice, ok, cancel]);
        dialog.AcceptButton = ok;
        dialog.CancelButton = cancel;
        return dialog.ShowDialog(this) == DialogResult.OK ? targets[choice.SelectedIndex] : null;
    }

    internal void ToolbarChangeWidth(float? width)
    {
        if (width is { } value && !CanRouteTrackWidth(value)) return;
        ApplyRoutingTrackWidth(width);
        CommitRoutingSizes(false);
    }

    private void ApplyRoutingTrackWidth(float? width)
    {
        _routeNetWidth = width == null;
        var existing = width == null && RouteInProgress ? Board.Tracks.LastOrDefault(track =>
            track.Layer == ActiveLayer && track.Net == _routeNet && track.HitTest(_drawStart, .001f)) : null;
        TrackWidth = Math.Max(width ?? existing?.Width ??
            Board.TrackRules.RoutingWidth(RouteInProgress ? _routeNet : "", Board.DesignRuleTrackWidth), Board.TrackRules.MinimumWidth);
    }

    internal void ToolbarChangeCorner(RouteCorner corner)
    {
        _routeCorner = corner;
        _routePosture = null;
        _manualPosture = false;
        RefreshRoutingToolbar();
    }

    internal void ToolbarChangeViaKind(string kind)
    {
        _preferredViaKind = kind;
        if (RouteInProgress && _routeVia is { } armed && armed.Kind != kind)
        {
            _routeVia = null;
            ArmRouteVia(kind, false);
        }
        RefreshRoutingToolbar();
    }

    internal void ToolbarChangeViaSize((float Size, float Drill)? preset)
    {
        if (preset is { } size && !CanRouteViaSize(size)) return;
        ApplyRoutingViaSize(preset);
        CommitRoutingSizes(false);
    }

    private void ApplyRoutingViaSize((float Size, float Drill)? preset)
    {
        if (RoutingViaKind == "micro") _microViaPreset = preset;
        else
        {
            _routeViaSize = preset?.Size;
            _routeViaDrill = preset?.Drill;
        }
    }

    private PcbBoardSettings.RoutingSelection CurrentRoutingSizes() => new(
        _routeNetWidth ? null : TrackWidth,
        _routeViaSize is { } size && _routeViaDrill is { } drill ? (size, drill) : null, _microViaPreset);

    private void CommitRoutingSizes(bool presetsChanged)
    {
        var selection = CurrentRoutingSizes();
        bool selectionChanged = selection != PcbBoardSettings.ActiveRoutingSizes(Board);
        if (selectionChanged) PcbBoardSettings.SetActiveRoutingSizes(Board, selection);
        if (presetsChanged || selectionChanged)
        {
            RecordEdit();
            RoutingSizeSettingsChanged?.Invoke(this, EventArgs.Empty);
        }
        RefreshRoutingToolbar();
        var via = ToolbarViaSize;
        StatusChanged?.Invoke(this, $"배선 폭 {TrackWidth:0.####} mm · 비아 Ø {via.Size:0.####} / 드릴 {via.Drill:0.####} mm");
    }

    private void RestoreRoutingSizes()
    {
        var selection = PcbBoardSettings.ActiveRoutingSizes(Board);
        ApplyRoutingTrackWidth(selection.Width is { } width && CanRouteTrackWidth(width) ? width : null);
        var via = selection.Via;
        bool valid = via is { } dimensions && Board.TrackRules.ValidVia(dimensions.Size, dimensions.Drill, false);
        _routeViaSize = valid ? via?.Size : null;
        _routeViaDrill = valid ? via?.Drill : null;
        _microViaPreset = selection.Micro is { } micro && Board.TrackRules.ValidVia(micro.Size, micro.Drill, true) ? micro : null;
    }

    internal void RefreshBoardRoutingSizes(string? previous)
    {
        RestoreRoutingSizes();
        if (!System.Text.Json.Nodes.JsonNode.DeepEquals(PcbBoardSettings.RoutingSizes(previous),
                PcbBoardSettings.RoutingSizes(Board.ProjectSettings)))
            RoutingSizeSettingsChanged?.Invoke(this, EventArgs.Empty);
        RefreshRoutingToolbar();
    }

    internal bool CanChooseToolbarLayer(PcbLayer layer) => !RouteInProgress ||
        PcbLayerInfo.IsCopper(layer) && IsLayerVisible(layer);

    internal void ChooseToolbarLayer(PcbLayer layer)
    {
        if (!RequestRoutingLayer(layer)) SetRoutingLayer(layer);
        RefreshRoutingToolbar();
    }

    internal void ToolbarEditPad(PadType? type = null, PadShape? shape = null)
    {
        if (ToolbarPad is not { } pad || ToolbarFootprint is not { } owner ||
            !PcbItemEditor.Edit(this, Board, pad, owner, type, shape)) return;
        RecordEdit();
        NotifySelection();
    }

    internal void ToolbarEditFootprint()
    {
        if (ToolbarFootprint is not { } footprint ||
            !PcbItemEditor.Edit(this, Board, footprint, null)) return;
        RecordEdit();
        NotifySelection();
    }

    private PcbVia? NewToolbarVia(PcbPoint point, string net)
    {
        var stack = Board.CopperStack().ToArray();
        var kind = _preferredViaKind;
        int first = 0, last = stack.Length - 1;
        if (kind.Length > 0)
        {
            int start = Array.IndexOf(stack, ActiveLayer);
            if (start < 0 || !IsLayerVisible(ActiveLayer))
            {
                StatusChanged?.Invoke(this, "비아 시작 구리 레이어를 먼저 선택하세요.");
                return null;
            }
            var targets = EligibleViaTargets(stack, start, kind);
            if (targets.Length == 0)
            {
                StatusChanged?.Invoke(this, "표시 중인 레이어에 이 비아의 대상이 없습니다.");
                return null;
            }
            if (PickViaTarget(targets, targets[0]) is not { } chosen) return null;
            int destination = Array.IndexOf(stack, chosen);
            first = Math.Min(start, destination);
            last = Math.Max(start, destination);
        }

        var dimensions = RoutingViaDimensions(net, kind);
        return new PcbVia { At = point, Net = net, Size = dimensions.Size, Drill = dimensions.Drill,
            ViaKind = kind, LayerFrom = stack[first], LayerTo = stack[last] };
    }

    private void RefreshRoutingToolbar()
    {
        if (RouteInProgress) UpdateRoutePreview(_routeMouse);
        else RoutingToolbarChanged?.Invoke(this, EventArgs.Empty);
    }
}
