using System.Text.Json;
using System.Text.RegularExpressions;

namespace KiCadDesigner.PCB;

internal sealed class PcbTrackRules
{
    private readonly Dictionary<string, float> _routingWidths = new(StringComparer.Ordinal);
    private readonly Dictionary<string, float> _classes = new(StringComparer.Ordinal);
    private readonly List<(Regex Pattern, string Class)> _assignments = [];
    private readonly Dictionary<string, string[]> _namedAssignments = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string[]> _resolvedClasses = new(StringComparer.Ordinal);
    public float MinimumWidth { get; private set; }
    public float EdgeClearance { get; private set; } = 0.2f;
    public float HoleClearance { get; private set; } = 0.25f;
    internal float MinimumViaDiameter { get; private set; }
    internal float MinimumThroughDrill { get; private set; }
    internal float MinimumViaRing { get; private set; }
    internal float MinimumMicroDiameter { get; private set; }
    internal float MinimumMicroDrill { get; private set; }
    private readonly Dictionary<string, (float Size, float Drill, float Micro, float MicroDrill)> _viaSizes = new();

    internal (float Size, float Drill) RoutingVia(string net, bool micro, float size, float drill)
    {
        var selected = _viaSizes.GetValueOrDefault(ClassFor(net), _viaSizes.GetValueOrDefault("Default"));
        float diameter = micro ? selected.Micro : selected.Size;
        float hole = micro ? selected.MicroDrill : selected.Drill;
        return (diameter > 0 ? diameter : size, hole > 0 ? hole : drill);
    }

    internal (float Size, float Drill) ConstrainRoutingVia(bool micro, float size, float drill)
    {
        drill = Math.Max(drill, micro ? MinimumMicroDrill : MinimumThroughDrill);
        float ring = micro ? 0 : MinimumViaRing;
        size = Math.Max(size, micro ? MinimumMicroDiameter : MinimumViaDiameter);
        size = Math.Max(size, Math.Max(drill + ring * 2, MathF.BitIncrement(drill)));
        return (size, drill);
    }

    internal bool ValidVia(float size, float drill, bool micro) =>
        size > drill && (micro
            ? size >= MinimumMicroDiameter && drill >= MinimumMicroDrill
            : size >= MinimumViaDiameter && drill >= MinimumThroughDrill && (size - drill) / 2 + .000001 >= MinimumViaRing);

    internal IEnumerable<string> ClassNames => _classes.Keys;
    internal string ClassFor(string net) =>
        _namedAssignments.GetValueOrDefault(net)?.FirstOrDefault() ??
            _assignments.FirstOrDefault(entry => entry.Pattern.IsMatch(net)).Class ?? "Default";

    internal IEnumerable<string> ClassesFor(string net)
    {
        if (_resolvedClasses.TryGetValue(net, out var cached)) return cached;
        var classes = (_namedAssignments.GetValueOrDefault(net) ?? [])
            .Concat(_assignments.Where(entry => entry.Pattern.IsMatch(net)).Select(entry => entry.Class)).Distinct()
            .DefaultIfEmpty("Default").ToArray();
        _resolvedClasses[net] = classes;
        return classes;
    }

    internal bool IsInClass(string net, string name) => ClassesFor(net).Contains(name, StringComparer.Ordinal);
    internal float RoutingWidth(string net, float fallback)
    {
        float width = _routingWidths.GetValueOrDefault(ClassFor(net), _routingWidths.GetValueOrDefault("Default", fallback));
        return width > 0 ? width : fallback;
    }

    public float Clearance(string net) => _classes.GetValueOrDefault(ClassFor(net));

    internal static void ReadProject(PcbBoard board, string boardPath)
    {
        string path = Path.ChangeExtension(boardPath, ".kicad_pro");
        string rules = Path.ChangeExtension(boardPath, ".kicad_dru");
        try
        {
            if (File.Exists(path))
            {
                string contents = File.ReadAllText(path);
                PcbBoardSettings.Parse(contents);
                board.ProjectSettings = contents;
                board.TrackRules.ApplyProject(board);
            }
            if (File.Exists(rules)) board.CustomDesignRules = File.ReadAllText(rules);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException
            or ArgumentException or NotSupportedException) { }
    }

    internal void ApplyProject(PcbBoard board)
    {
        _routingWidths.Clear();
        _viaSizes.Clear();
        MinimumViaDiameter = MinimumThroughDrill = MinimumViaRing = MinimumMicroDiameter = MinimumMicroDrill = 0;
        _classes.Clear();
        _assignments.Clear();
        _namedAssignments.Clear();
        _resolvedClasses.Clear();
        MinimumWidth = 0;
        EdgeClearance = 0.2f;
        HoleClearance = 0.25f;
        if (board.ProjectSettings == null) return;
        using var document = JsonDocument.Parse(board.ProjectSettings);
        var root = document.RootElement;
        var settings = this;
            if (Child(root, "board", out var pcb) && Child(pcb, "design_settings", out var design) &&
                Child(design, "rules", out var rules))
            {
                board.DesignRuleMinClearance = Number(rules, "min_clearance", board.DesignRuleMinClearance);
                settings.MinimumWidth = Number(rules, "min_track_width", 0);
                settings.EdgeClearance = Number(rules, "min_copper_edge_clearance", settings.EdgeClearance);
                settings.HoleClearance = Number(rules, "min_hole_clearance", settings.HoleClearance);
                MinimumViaDiameter = Number(rules, "min_via_diameter", 0);
                MinimumThroughDrill = Number(rules, "min_through_hole_diameter", 0);
                MinimumViaRing = Number(rules, "min_via_annular_width", 0);
                MinimumMicroDiameter = Number(rules, "min_microvia_diameter", 0);
                MinimumMicroDrill = Number(rules, "min_microvia_drill", 0);
            }

            if (!Child(root, "net_settings", out var nets)) return;
            if (Child(nets, "classes", out var classes) && classes.ValueKind == JsonValueKind.Array)
                foreach (var entry in classes.EnumerateArray())
                    if (String(entry, "name") is { Length: > 0 } name)
                    {
                        settings._classes[name] = Number(entry, "clearance", 0);
                        float width = Number(entry, "track_width", 0);
                        if (width > 0) settings._routingWidths[name] = width;
                        _viaSizes[name] = (Number(entry, "via_diameter", 0), Number(entry, "via_drill", 0),
                            Number(entry, "microvia_diameter", 0), Number(entry, "microvia_drill", 0));
                    }
            if (Child(nets, "netclass_assignments", out var named) && named.ValueKind == JsonValueKind.Object)
                foreach (var pair in named.EnumerateObject())
                {
                    var value = pair.Value;
                    string[] classesForNet = value.ValueKind switch
                    {
                        JsonValueKind.String => [value.GetString() ?? ""],
                        JsonValueKind.Array => value.EnumerateArray().Where(entry => entry.ValueKind == JsonValueKind.String)
                            .Select(entry => entry.GetString() ?? "").ToArray(),
                        _ => []
                    };
                    classesForNet = classesForNet.Where(name => !string.IsNullOrWhiteSpace(name)).ToArray();
                    if (classesForNet.Length != 0) settings._namedAssignments[pair.Name] = classesForNet;
                }
            if (Child(nets, "netclass_patterns", out var assignments) && assignments.ValueKind == JsonValueKind.Array)
                foreach (var entry in assignments.EnumerateArray())
                    if (String(entry, "pattern") is { Length: > 0 } pattern &&
                        String(entry, "netclass") is { Length: > 0 } name)
                    {
                        var expression = "\\A" + Regex.Escape(pattern).Replace("\\*", ".*").Replace("\\?", ".") + "\\z";
                        settings._assignments.Add((new Regex(expression, RegexOptions.NonBacktracking), name));
                    }
        }
    private static bool Child(JsonElement element, string key, out JsonElement child)
    {
        child = default;
        return element.ValueKind == JsonValueKind.Object && element.TryGetProperty(key, out child);
    }

    private static string? String(JsonElement element, string key) =>
        Child(element, key, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static float Number(JsonElement element, string key, float fallback) =>
        Child(element, key, out var value) && value.ValueKind == JsonValueKind.Number &&
        value.TryGetSingle(out float number) && float.IsFinite(number) && number >= 0 ? number : fallback;
}
