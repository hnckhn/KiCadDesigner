using System.ComponentModel;
using KiCadDesigner.PCB;

namespace KiCadDesigner.Controls;

internal enum PcbObjectKind
{
    Tracks, Vias, Pads, Zones, ZoneFill, FrontFootprints, BackFootprints, References, Values,
    FootprintText, Ratsnest, Sheet, Grid
}

internal enum NetColorMode { All, Ratsnest, None }
internal enum RatsnestMode { All, VisibleLayers, None }

internal sealed class PcbObjectAppearance
{
    private readonly Dictionary<PcbObjectKind, bool> _visible = [];
    private readonly Dictionary<PcbObjectKind, int> _opacity = [];
    public bool Visible(PcbObjectKind kind) => _visible.GetValueOrDefault(kind, true);
    public int Opacity(PcbObjectKind kind) => _opacity.GetValueOrDefault(kind, kind switch
    {
        PcbObjectKind.ZoneFill => 31,
        _ => 100
    });
    public void SetVisible(PcbObjectKind kind, bool visible) => _visible[kind] = visible;
    public void SetOpacity(PcbObjectKind kind, int opacity) => _opacity[kind] = Math.Clamp(opacity, 0, 100);
    public bool Shown(PcbObjectKind kind) => Visible(kind) && Opacity(kind) > 0;
}

public partial class PcbCanvas
{
    internal PcbObjectAppearance ObjectAppearance { get; } = new();
    private sealed class BoardNetAppearance
    {
        internal readonly HashSet<string> HiddenNets = new(StringComparer.Ordinal);
        internal readonly HashSet<string> HiddenClasses = new(StringComparer.Ordinal);
        internal readonly Dictionary<string, Color> Colors = new(StringComparer.Ordinal);
        internal readonly Dictionary<string, Color> ClassColors = new(StringComparer.Ordinal);
    }

    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<PcbBoard, BoardNetAppearance> _netSettings = new();
    private BoardNetAppearance NetSettings => _netSettings.GetOrCreateValue(Board);
    internal HashSet<string> HiddenRatsnestNets => NetSettings.HiddenNets;
    internal HashSet<string> HiddenRatsnestClasses => NetSettings.HiddenClasses;
    internal Dictionary<string, Color> NetColors => NetSettings.Colors;
    internal Dictionary<string, Color> NetClassColors => NetSettings.ClassColors;
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal NetColorMode NetColorMode { get; set; } = NetColorMode.Ratsnest;
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal RatsnestMode RatsnestMode { get; set; } = RatsnestMode.All;
    internal event EventHandler? BoardOpened;
    internal event EventHandler? AppearanceChanged;

    internal static PcbObjectKind? ObjectKind(PcbItem item) => item switch
    {
        PcbTrack => PcbObjectKind.Tracks,
        PcbVia => PcbObjectKind.Vias,
        PcbPad => PcbObjectKind.Pads,
        PcbZone => PcbObjectKind.Zones,
        PcbFootprint { Layer: PcbLayer.BCu } => PcbObjectKind.BackFootprints,
        PcbFootprint => PcbObjectKind.FrontFootprints,
        PcbText { FootprintField: "reference" } => PcbObjectKind.References,
        PcbText { FootprintField: "value" } => PcbObjectKind.Values,
        _ => null
    };

    private bool ObjectVisible(PcbItem item) =>
        (ObjectKind(item) is not { } kind || ObjectAppearance.Shown(kind)) &&
        (item is not PcbText { FootprintField: null } || OwnerOf(item) == null || ObjectAppearance.Shown(PcbObjectKind.FootprintText));

    internal bool ObjectChecked(PcbObjectKind kind) =>
        kind == PcbObjectKind.Grid ? ShowGrid : ObjectAppearance.Visible(kind);

    internal void SetObjectVisibility(PcbObjectKind kind, bool visible)
    {
        if (kind == PcbObjectKind.Grid) ShowGrid = visible;
        else ObjectAppearance.SetVisible(kind, visible);
        RefreshSelectionForLayers();
        AppearanceChanged?.Invoke(this, EventArgs.Empty);
    }

    internal void SetObjectOpacity(PcbObjectKind kind, int opacity)
    {
        ObjectAppearance.SetOpacity(kind, opacity);
        RefreshSelectionForLayers();
    }

    internal string? HighlightedNet { get; private set; }
    internal string? HighlightedNetClass { get; private set; }
    private string? _routingHighlightNet;
    private bool HasManualHighlight => HighlightedNet != null || HighlightedNetClass != null;
    private bool HasNetHighlight => _routingHighlightNet != null || _crossNets.Count != 0 || HasManualHighlight;

    private bool IsNetHighlighted(string? net) => net?.Length > 0 &&
        (_routingHighlightNet is { } routing
            ? string.Equals(net, routing, StringComparison.Ordinal)
            : _crossNets.Count != 0 ? _crossNets.Contains(net) : string.Equals(net, HighlightedNet, StringComparison.Ordinal) ||
              HighlightedNetClass is { } group && Board.TrackRules.IsInClass(net, group));

    private void SetRoutingHighlight(string? net)
    {
        if (string.IsNullOrWhiteSpace(net)) net = null;
        if (_routingHighlightNet == net) return;
        _routingHighlightNet = net;
        _boardFrame.Invalidate();
        _netNamesDirty = true;
    }

    internal void HighlightNetClass(string name)
    {
        if (!PcbRatsnest.Names(Board).Any(net => Board.TrackRules.IsInClass(net, name))) return;
        HighlightedNet = null;
        HighlightedNetClass = name;
        StatusChanged?.Invoke(this, $"넷 클래스 강조 · {name} · Esc 해제");
        Invalidate();
    }

    internal void HighlightNet(string net)
    {
        if (string.IsNullOrWhiteSpace(net)) return;
        HighlightedNetClass = null;
        HighlightedNet = net;
        StatusChanged?.Invoke(this, $"넷 강조 · {net} · Esc 해제");
        Invalidate();
    }

    internal bool ClearNetHighlight()
    {
        if (!HasManualHighlight) return false;
        HighlightedNet = null;
        HighlightedNetClass = null;
        StatusChanged?.Invoke(this, "넷 강조 해제");
        Invalidate();
        return true;
    }

    private Color HighlightColor(string? net, Color color)
    {
        if (!HasNetHighlight || color.A == 0) return color;
        if (!IsNetHighlighted(net))
            return Color.FromArgb(color.A * (_crossNets.Count > 0 ? 68 : 32) / 100, color);
        return Color.FromArgb(color.A, (color.R * 55 + 255 * 45) / 100,
            (color.G * 55 + 255 * 45) / 100, (color.B * 55 + 255 * 45) / 100);
    }

    private string? NetAtTrack(PcbPoint point)
    {
        return Board.Tracks.Where(track => track.Net.Length != 0 && CanPick(track) &&
                track.HitTest(point, 2.5f / _vt.Scale))
            .OrderByDescending(track => track.Layer == ActiveLayer).FirstOrDefault()?.Net;
    }

    internal Color? NetColor(string net) => NetColors.TryGetValue(net, out var color) ? color :
        NetClassColors.TryGetValue(Board.TrackRules.ClassFor(net), out color) ? color : null;
}
