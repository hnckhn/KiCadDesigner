using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace KiCadDesigner.PCB;

internal sealed record PcbLayerPairPreset(PcbLayer First, PcbLayer Second, bool Enabled, string Label);

internal static class PcbBoardSettings
{
    private static readonly JsonSerializerOptions Format = new() { WriteIndented = true, TypeInfoResolver = new System.Text.Json.Serialization.Metadata.DefaultJsonTypeInfoResolver() };

    internal static JsonObject Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new();
        return JsonNode.Parse(json) as JsonObject ?? throw new InvalidDataException("KiCad 프로젝트 데이터는 JSON 객체여야 합니다.");
    }

    internal static JsonObject Object(JsonObject parent, string key)
    {
        if (parent[key] is JsonObject result) return result;
        result = new JsonObject();
        parent[key] = result;
        return result;
    }

    internal static JsonObject Design(JsonObject root) => Object(Object(root, "board"), "design_settings");
    internal static JsonObject Rules(JsonObject root) => Object(Design(root), "rules");
    internal static string Serialize(JsonNode value) => value.ToJsonString(Format);

    internal static float Number(JsonNode? value, float fallback)
    {
        if (value is not JsonValue scalar || !float.TryParse(scalar.ToJsonString(),
            System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var result) ||
            !float.IsFinite(result)) return fallback;
        return result;
    }

    internal static bool Bool(JsonNode? value, bool fallback) =>
        value is JsonValue scalar && scalar.TryGetValue<bool>(out bool result) ? result : fallback;

    internal static string ReadRules(string content)
    {
        content = content.Trim();
        if (content.Length == 0) return "(version 1)" + Environment.NewLine;
        if (!Regex.IsMatch(content, @"(?m)^\s*\(version\s+1\s*\)\s*$"))
            throw new InvalidDataException("사용자 정의 규칙에 (version 1) 선언이 필요합니다.");
        PcbFileIo.ValidateRulesSyntax(content);
        return content + Environment.NewLine;
    }

    internal static void WriteCompanions(PcbBoard board, string pcbPath)
    {
        if (board.ProjectSettings is { } project)
        {
            string path = Path.ChangeExtension(pcbPath, ".kicad_pro");
            var target = File.Exists(path) ? Parse(File.ReadAllText(path)) : new JsonObject();
            var source = Parse(project);
            foreach (string section in new[] { "net_settings", "text_variables", "component_class_settings",
                "time_domain_parameters" })
                if (source[section] is { } settings)
                    target[section] = settings.DeepClone();
            if ((source["board"] as JsonObject)?["design_settings"] is JsonObject design)
                foreach (var (key, node) in design) Design(target)[key] = node?.DeepClone();
            if (source["board"] is JsonObject boardSettings)
                foreach (var key in new[] { "layer_pairs", "greenenco_active_layer_pair", "greenenco_routing_sizes" })
                    if (boardSettings[key] is { } value) Object(target, "board")[key] = value.DeepClone();
            WriteFile(path, Serialize(target));
        }
        if (board.CustomDesignRules is { } rules)
            WriteFile(Path.ChangeExtension(pcbPath, ".kicad_dru"), rules);
    }

    // KiCad 9+ assigns copper IDs independently of both stack order and older PCB file IDs.
    private static int LayerPairId(PcbLayer layer) => layer switch
    {
        PcbLayer.FCu => 0,
        PcbLayer.BCu => 2,
        _ => 2 * Array.IndexOf(PcbLayerInfo.CopperLayers, layer) + 2
    };

    private static PcbLayerPairPreset? DecodeLayerPair(JsonNode? node)
    {
        if (node is not JsonObject entry) return null;
        int top = (int)Number(entry["topLayer"], -1);
        int bottom = (int)Number(entry["bottomLayer"], -1);
        var first = PcbLayerInfo.CopperLayers.Where(layer => LayerPairId(layer) == top).Cast<PcbLayer?>().FirstOrDefault();
        var second = PcbLayerInfo.CopperLayers.Where(layer => LayerPairId(layer) == bottom).Cast<PcbLayer?>().FirstOrDefault();
        if (first is not { } a || second is not { } b || a == b) return null;
        string name = entry["name"] is JsonValue value && value.TryGetValue<string>(out var label) ? label : "";
        return new(a, b, Bool(entry["enabled"], true), name);
    }

    internal static PcbLayerPairPreset[] LayerPairPresets(PcbBoard board)
    {
        var settings = Parse(board.ProjectSettings)["board"] as JsonObject;
        return settings?["layer_pairs"] is JsonArray pairs
            ? pairs.Select(DecodeLayerPair).OfType<PcbLayerPairPreset>().ToArray() : [];
    }

    internal static (PcbLayer First, PcbLayer Second) ActiveLayerPair(PcbBoard board)
    {
        var data = Parse(board.ProjectSettings)["board"] as JsonObject;
        var pair = DecodeLayerPair(data?["greenenco_active_layer_pair"]);
        return pair != null && board.CopperStack().Contains(pair.First) && board.CopperStack().Contains(pair.Second)
            ? (pair.First, pair.Second) : (PcbLayer.FCu, PcbLayer.BCu);
    }

    internal static void SetLayerPairs(PcbBoard board, (PcbLayer First, PcbLayer Second) active,
        IReadOnlyList<PcbLayerPairPreset> presets)
    {
        static JsonObject Pair(PcbLayer first, PcbLayer second) =>
            new() { ["topLayer"] = LayerPairId(first), ["bottomLayer"] = LayerPairId(second) };
        var project = Parse(board.ProjectSettings);
        var settings = Object(project, "board");
        var rows = new JsonArray();
        foreach (var preset in presets)
        {
            var row = Pair(preset.First, preset.Second);
            row["enabled"] = preset.Enabled;
            if (preset.Label.Length > 0) row["name"] = preset.Label;
            rows.Add(row);
        }

        settings["layer_pairs"] = rows;
        settings["greenenco_active_layer_pair"] = Pair(active.First, active.Second);
        board.ProjectSettings = Serialize(project);
    }

    private static void WriteFile(string path, string contents)
    {
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, contents);
            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
    }

    internal static float[] PresetTrackWidths(PcbBoard board)
    {
        var design = Design(Parse(board.ProjectSettings));
        return design["track_widths"] is JsonArray list ? list.Select(value => Number(value, 0))
            .Where(value => value > 0).Distinct().ToArray() : [];
    }

    internal static (float Size, float Drill)[] PresetVias(PcbBoard board)
    {
        var design = Design(Parse(board.ProjectSettings));
        return design["via_dimensions"] is JsonArray list ? list.OfType<JsonObject>()
            .Select(entry => (Size: Number(entry["diameter"], 0), Drill: Number(entry["drill"], 0)))
            .Where(entry => entry.Size > entry.Drill && entry.Drill > 0).Distinct().ToArray() : [];
    }

    internal static void SetPresetVias(PcbBoard board, IEnumerable<(float Size, float Drill)> presets)
    {
        var project = Parse(board.ProjectSettings);
        var dimensions = new JsonArray(new JsonObject { ["diameter"] = 0, ["drill"] = 0 });
        foreach (var (size, drill) in presets)
            dimensions.Add(new JsonObject { ["diameter"] = size, ["drill"] = drill });
        Design(project)["via_dimensions"] = dimensions;
        board.ProjectSettings = Serialize(project);
    }

    internal static void SetPresetTrackWidths(PcbBoard board, IEnumerable<float> presets)
    {
        var project = Parse(board.ProjectSettings);
        var widths = new JsonArray(JsonValue.Create(0));
        foreach (float width in presets) widths.Add(width);
        Design(project)["track_widths"] = widths;
        board.ProjectSettings = Serialize(project);
    }

    internal sealed record RoutingSelection(float? Width, (float Size, float Drill)? Via, (float Size, float Drill)? Micro);
    private const string RoutingSizeKey = "greenenco_routing_sizes";
    private static string DraftRoutingSizesPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "GreenEnco", "KiCadDesigner", "routing-size-presets.json");

    internal static RoutingSelection ActiveRoutingSizes(PcbBoard board)
    {
        var settings = (Parse(board.ProjectSettings)["board"] as JsonObject)?[RoutingSizeKey] as JsonObject;
        float width = Number(settings?["width"], 0);
        (float Size, float Drill)? ReadVia(string key)
        {
            var value = settings?[key] as JsonObject;
            float size = Number(value?["diameter"], 0), drill = Number(value?["drill"], 0);
            return size > drill && drill > 0 ? (size, drill) : null;
        }
        return new(width > 0 ? width : null, ReadVia("via"), ReadVia("microvia"));
    }

    internal static void SetActiveRoutingSizes(PcbBoard board, RoutingSelection selection)
    {
        static JsonObject? Via((float Size, float Drill)? size) => size is { } pair
            ? new JsonObject { ["diameter"] = pair.Size, ["drill"] = pair.Drill } : null;
        var project = Parse(board.ProjectSettings);
        Object(project, "board")[RoutingSizeKey] = new JsonObject
        {
            ["width"] = selection.Width, ["via"] = Via(selection.Via), ["microvia"] = Via(selection.Micro)
        };
        board.ProjectSettings = Serialize(project);
    }

    internal static JsonObject RoutingSizes(string? json)
    {
        var source = Parse(json);
        var subset = new JsonObject();
        foreach (string key in new[] { "track_widths", "via_dimensions" })
            if (Design(source)[key] is { } value) Design(subset)[key] = value.DeepClone();
        if ((source["board"] as JsonObject)?[RoutingSizeKey] is { } selection)
            Object(subset, "board")[RoutingSizeKey] = selection.DeepClone();
        return subset;
    }

    internal static void PersistRoutingSizes(PcbBoard board, string? boardPath)
    {
        var settings = RoutingSizes(board.ProjectSettings);
        if (boardPath == null)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(DraftRoutingSizesPath)!);
            WriteFile(DraftRoutingSizesPath, Serialize(settings));
            return;
        }
        string targetPath = Path.ChangeExtension(boardPath, ".kicad_pro");
        var target = File.Exists(targetPath) ? Parse(File.ReadAllText(targetPath)) : new JsonObject();
        var sourceBoard = settings["board"] as JsonObject;
        foreach (string key in new[] { "track_widths", "via_dimensions" })
        {
            var targetDesign = Design(target);
            if ((sourceBoard?["design_settings"] as JsonObject)?[key] is { } value) targetDesign[key] = value.DeepClone();
            else targetDesign.Remove(key);
        }
        if (sourceBoard?[RoutingSizeKey] is { } selection)
            Object(target, "board")[RoutingSizeKey] = selection.DeepClone();
        else Object(target, "board").Remove(RoutingSizeKey);
        WriteFile(targetPath, Serialize(target));
    }

    internal static void LoadDraftRoutingSizes(PcbBoard board)
    {
        try
        {
            if (board.ProjectSettings == null && File.Exists(DraftRoutingSizesPath))
                board.ProjectSettings = Serialize(RoutingSizes(File.ReadAllText(DraftRoutingSizesPath)));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        {
            // A damaged user preset file must not prevent an empty board from opening.
        }
    }

    private static string GraphicsGroup(PcbLayer layer) => layer switch
    {
        PcbLayer.FSilkS or PcbLayer.BSilkS => "silk",
        PcbLayer.FFab or PcbLayer.BFab => "fab",
        _ when PcbLayerInfo.IsCopper(layer) => "copper",
        _ => "other"
    };

    internal static float GraphicWidth(PcbBoard board, PcbLayer layer)
    {
        string key = layer == PcbLayer.EdgeCuts ? "board_outline_line_width" :
            layer is PcbLayer.FCrtYd or PcbLayer.BCrtYd ? "courtyard_line_width" : GraphicsGroup(layer) + "_line_width";
        var defaults = Object(Design(Parse(board.ProjectSettings)), "defaults");
        return Math.Max(.001f, Number(defaults[key], layer == PcbLayer.EdgeCuts ? .05f : .15f));
    }

    internal static PcbText CreateText(PcbBoard board, PcbLayer layer, PcbPoint at, string text)
    {
        string category = GraphicsGroup(layer);
        var defaults = Object(Design(Parse(board.ProjectSettings)), "defaults");
        return new PcbText { At = at, Layer = layer, Text = text, TextWidth = Number(defaults[category + "_text_size_h"], 1),
            Size = Number(defaults[category + "_text_size_v"], 1), Thickness = Number(defaults[category + "_text_thickness"], .15f),
            Italic = Bool(defaults[category + "_text_italic"], false) };
    }

    internal static Func<string, string>? VariableResolver(PcbBoard board)
    {
        if (board.ProjectSettings == null || Parse(board.ProjectSettings)["text_variables"] is not JsonObject values ||
            values.Count == 0) return null;
        return text => text.Contains("${", StringComparison.Ordinal) ? Regex.Replace(text, @"\$\{([^{}]+)\}", match =>
            values[match.Groups[1].Value] is JsonValue value && value.TryGetValue<string>(out var replacement) ?
                replacement : match.Value) : text;
    }

    internal static string ExpandVariables(PcbBoard board, string text) => text.Contains("${", StringComparison.Ordinal)
        ? VariableResolver(board)?.Invoke(text) ?? text : text;
}
