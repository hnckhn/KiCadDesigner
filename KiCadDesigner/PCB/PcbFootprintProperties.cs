using System.Text;

namespace KiCadDesigner.PCB;

internal sealed record FootprintFieldEdit(string Original, string Name, string Value, bool Visible,
    float Width, float Height, float Thickness, PcbLayer Layer);

internal sealed record FootprintModelEdit(int Original, string Path, bool Visible,
    float X, float Y, float Z, float ScaleX, float ScaleY, float ScaleZ, float RotateX, float RotateY, float RotateZ);

internal sealed record FootprintNativeEdit(IReadOnlyList<FootprintFieldEdit> Fields, IReadOnlyList<FootprintModelEdit> Models,
    string? Embedded, int? ZoneConnection, float? ThermalGap, float? ThermalWidth);

public static partial class PcbFileIo
{
    internal static PcbFootprint ReplacementFootprint(PcbFootprint original, PcbFootprint template)
    {
        var root = FootprintSnapshot(template, out var nets);
        root.Replace("uuid", Quote(original.Uuid));
        root.Children.RemoveAll(node => node.Name is "path" or "sheetfile" or "sheetname");
        if (original.SchematicPath is { Length: > 0 } path) root.Replace("path", Quote(path));
        if (original.SchematicSheetFile is { Length: > 0 } file) root.Replace("sheetfile", Quote(file));
        if (original.SchematicSheetName is { Length: > 0 } sheet) root.Replace("sheetname", Quote(sheet));
        var replacement = ReadFootprint(root, nets, fromLibrary: false);
        var changes = ReadFootprintEditor(replacement);
        ApplyFootprintEditor(replacement, changes, original.At, original.Angle, original.Layer);
        replacement.Reference = original.Reference;
        replacement.Value = original.Value;
        replacement.Datasheet = original.Datasheet;
        replacement.Description = original.Description;
        replacement.Locked = original.Locked;
        replacement.BoardOnly = original.BoardOnly;
        replacement.ExcludeBom = original.ExcludeBom;
        replacement.ExcludePosition = original.ExcludePosition;
        replacement.DoNotPopulate = original.DoNotPopulate;
        replacement.Clearance = original.Clearance;
        replacement.MaskMargin = original.MaskMargin;
        replacement.PasteMargin = original.PasteMargin;
        replacement.PasteRatio = original.PasteRatio;
        replacement.RekeyNativeIds = true;

        var mapping = original.Pads.Where(pad => pad.Type != PadType.NPTH && pad.Net.Length != 0)
            .ToLookup(pad => pad.Number, pad => pad.Net, StringComparer.Ordinal);
        var numbers = replacement.Pads.Where(pad => pad.Type != PadType.NPTH).Select(pad => pad.Number)
            .ToHashSet(StringComparer.Ordinal);
        foreach (var pin in mapping)
            if (!numbers.Contains(pin.Key) || pin.Distinct(StringComparer.Ordinal).Skip(1).Any())
                throw new InvalidDataException($"{original.Reference} · 패드 {pin.Key}의 넷을 새 풋프린트에 그대로 옮길 수 없습니다.");
        foreach (var pad in replacement.Pads)
            pad.Net = pad.Type == PadType.NPTH ? "" : mapping[pad.Number].FirstOrDefault() ?? "";
        return replacement;
    }

    internal static string? MigrateFootprintModelPaths(PcbFootprint footprint, string targetVariable, string directory)
    {
        if (footprint.NativeDefinition is not { } definition) return null;
        var root = ParseDocument(definition);
        var changed = false;
        foreach (var model in root.Children.Where(child => child.Name == "model" && child.RawAtoms.Count > 0))
        {
            var path = model.StrAt(0).Replace('\\', '/');
            var match = System.Text.RegularExpressions.Regex.Match(path,
                @"^\$\{(KISYS3DMOD|KICAD\d+_3DMODEL_DIR)\}/(.+)$");
            if (!match.Success || match.Groups[1].Value == targetVariable) continue;
            var relativePath = match.Groups[2].Value;
            if (relativePath.Split('/').Any(part => part is "" or "." or "..") ||
                Path.IsPathRooted(relativePath) || !File.Exists(Path.Combine(directory, relativePath))) continue;
            model.RawAtoms[0] = Quote("$" + "{" + targetVariable + "}/" + relativePath);
            changed = true;
        }
        return changed ? root.Serialize() : null;
    }

    internal static FootprintNativeEdit ReadFootprintEditor(PcbFootprint footprint)
    {
        var root = FootprintSnapshot(footprint, out _);
        string[] standard = ["Reference", "Value", "Datasheet", "Description"];
        var fields = root.Children.Where(child => child.Name == "property" && child.StrAt(0) != "Footprint")
            .Concat(root.Children.Where(child => child.Name == "fp_text" && child.StrAt(0) is "reference" or "value"))
            .GroupBy(FieldName, StringComparer.OrdinalIgnoreCase).ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);
        var rows = standard.Concat(fields.Keys.Where(name => !standard.Contains(name, StringComparer.OrdinalIgnoreCase)))
            .Select(name =>
            {
                var node = fields.GetValueOrDefault(name);
                if (node == null)
                    return new FootprintFieldEdit(name, name, name == "Datasheet" ? footprint.Datasheet : footprint.Description,
                        false, 1.27f, 1.27f, .15f, footprint.Layer == PcbLayer.BCu ? PcbLayer.BFab : PcbLayer.FFab);
                var text = ParseFpText(node, footprint.At);
                return new FootprintFieldEdit(name, name, node.StrAt(1), !text.Hidden,
                    text.TextWidth, text.Size, text.Thickness, text.Layer);
            }).ToArray();

        var models = root.Children.Where(child => child.Name == "model").Select((model, index) =>
        {
            var offset = model.Child("offset")?.Child("xyz") ?? model.Child("at")?.Child("xyz");
            float unit = model.Child("offset") == null && model.Child("at") != null ? 25.4f : 1;
            var scale = model.Child("scale")?.Child("xyz");
            var rotate = model.Child("rotate")?.Child("xyz");
            return new FootprintModelEdit(index, model.StrAt(0), !model.Atoms.Contains("hide") && model.Child("hide")?.StrAt(0) != "yes",
                (offset?.F(0) ?? 0) * unit, (offset?.F(1) ?? 0) * unit, (offset?.F(2) ?? 0) * unit,
                scale?.F(0) ?? 1, scale?.F(1) ?? 1, scale?.F(2) ?? 1,
                rotate?.F(0) ?? 0, rotate?.F(1) ?? 0, rotate?.F(2) ?? 0);
        }).ToArray();
        return new(rows, models, root.Child("embedded_files")?.Serialize(),
            root.Child("zone_connect") is { } connection ? (int)connection.F(0) : null,
            root.Child("thermal_gap")?.F(0), root.Child("thermal_bridge_width")?.F(0));
    }

    internal static void ApplyFootprintEditor(PcbFootprint footprint, FootprintNativeEdit changes,
        PcbPoint position, float angle, PcbLayer side)
    {
        var root = FootprintSnapshot(footprint, out var nets);
        bool flip = side != footprint.Layer;
        root.Replace("at", F(position.X), F(position.Y), F(angle));
        root.Replace("layer", Quote(LayerName(side)));
        var existingFields = root.Children.Where(child => child.Name == "property" && child.StrAt(0) != "Footprint")
            .Concat(root.Children.Where(child => child.Name == "fp_text" && child.StrAt(0) is "reference" or "value"))
            .ToArray();
        var originalModels = root.Children.Where(child => child.Name == "model").ToArray();
        foreach (var child in existingFields.Concat(originalModels)) root.Children.Remove(child);

        foreach (var change in changes.Fields)
        {
            var node = existingFields.FirstOrDefault(item => FieldName(item).Equals(change.Original, StringComparison.OrdinalIgnoreCase)) ??
                ParseDocument($"(property {Quote(change.Name)} {Quote(change.Value)} (uuid {Quote(Guid.NewGuid().ToString("D"))}) (at 0 0 {F(footprint.Angle)}))");
            node.Name = "property";
            node.RawAtoms[0] = Quote(change.Name);
            var text = ParseFpText(node, footprint.At);
            text.Text = change.Value;
            text.Hidden = !change.Visible;
            text.TextWidth = change.Width;
            text.Size = change.Height;
            text.Thickness = change.Thickness;
            text.Layer = change.Layer;
            UpdateText(node, text, footprint.At, force: true);
            root.Children.Add(node);
        }

        foreach (var node in root.Children.Where(node => node.Name is "pad" or "property" or "fp_text" ||
            node.Name.StartsWith("fp_", StringComparison.Ordinal) || node.Name == "zone"))
            TransformFootprintChild(node);

        foreach (var change in changes.Models)
        {
            var model = change.Original >= 0 && change.Original < originalModels.Length
                ? originalModels[change.Original] : ParseDocument("(model \"\")");
            model.RawAtoms[0] = Quote(change.Path);
            model.RawAtoms.RemoveAll(atom => atom == "hide");
            model.Children.RemoveAll(child => child.Name is "hide" or "at");
            if (!change.Visible) model.Replace("hide", "yes");
            ModelVector(model, "offset", change.X, change.Y, change.Z);
            ModelVector(model, "scale", change.ScaleX, change.ScaleY, change.ScaleZ);
            ModelVector(model, "rotate", change.RotateX, change.RotateY, change.RotateZ);
            root.Children.Add(model);
        }

        root.Children.RemoveAll(child => child.Name == "zone_connect");
        if (changes.ZoneConnection is { } connection)
            root.Replace("zone_connect", connection.ToString(System.Globalization.CultureInfo.InvariantCulture));
        SetOptional(root, "thermal_gap", changes.ThermalGap);
        SetOptional(root, "thermal_bridge_width", changes.ThermalWidth);
        root.Children.RemoveAll(child => child.Name == "embedded_files");
        if (changes.Embedded != null) root.Children.Add(ParseDocument(changes.Embedded));
        var updated = ReadFootprint(root, nets, fromLibrary: false);
        footprint.NativeDefinition = updated.NativeDefinition;
        footprint.RekeyNativeIds = false;
        footprint.Reference = updated.Reference;
        footprint.Value = updated.Value;
        footprint.Datasheet = updated.Datasheet;
        footprint.Description = updated.Description;
        footprint.At = updated.At;
        footprint.Angle = updated.Angle;
        footprint.Layer = updated.Layer;
        footprint.Pads = updated.Pads;
        footprint.Graphics = updated.Graphics;
        footprint.Texts = updated.Texts;
        footprint.EnsureFields();

        void TransformFootprintChild(SNode child)
        {
            if (child.Child("at") is { } at)
            {
                float relative = at.F(2) - footprint.Angle;
                var atoms = new List<string> { F(at.F(0)), F(at.F(1)), F(angle + (flip ? -relative : relative)) };
                atoms.AddRange(at.RawAtoms.Skip(3));
                child.Replace("at", atoms.ToArray());
            }
            if (!flip) return;
            MirrorNode(child);
            if (child.Name is "property" or "fp_text" && child.Child("effects") is { } effects)
            {
                var alignment = effects.Child("justify")?.Atoms.ToList() ?? [];
                if (!alignment.Remove("mirror")) alignment.Add("mirror");
                effects.Children.RemoveAll(node => node.Name == "justify");
                if (alignment.Count > 0) effects.Replace("justify", alignment.ToArray());
            }
        }
    }

    private static string FieldName(SNode node) => node.Name == "fp_text" ? node.StrAt(0) switch
    {
        "reference" => "Reference", "value" => "Value", var role => role
    } : node.StrAt(0);

    internal static string EditorDefinition(PcbFootprint footprint) => FootprintSnapshot(footprint, out _).Serialize();

    internal static PcbFootprint ReadEditedFootprint(string definition) =>
        ReadFootprint(ParseDocument(definition), new Dictionary<int, string>(), fromLibrary: false);

    private static SNode FootprintSnapshot(PcbFootprint footprint, out Dictionary<int, string> nets)
    {
        var forward = footprint.Pads.Select(pad => pad.Net).Where(net => net.Length > 0)
            .Distinct(StringComparer.Ordinal).Select((name, index) => (name, id: index + 1))
            .ToDictionary(net => net.name, net => net.id, StringComparer.Ordinal);
        nets = forward.ToDictionary(net => net.Value, net => net.Key);
        var builder = new StringBuilder();
        WriteFp(builder, footprint, forward);
        return ParseDocument(builder.ToString());
    }

    private static void ModelVector(SNode model, string name, float x, float y, float z)
    {
        model.Children.RemoveAll(child => child.Name == name);
        model.Children.Add(ParseDocument($"({name} (xyz {F(x)} {F(y)} {F(z)}))"));
    }

    private static void MirrorNode(SNode node)
    {
        if (node.Name is "at" or "offset" or "start" or "end" or "mid" or "center" or "xy" && node.RawAtoms.Count >= 2)
            node.RawAtoms[0] = F(-node.F(0));
        if (node.Name is "layer" or "layers")
            for (int i = 0; i < node.RawAtoms.Count; i++)
            {
                string layer = node.StrAt(i);
                if (layer.StartsWith("F.", StringComparison.Ordinal)) node.RawAtoms[i] = Quote("B." + layer[2..]);
                else if (layer.StartsWith("B.", StringComparison.Ordinal)) node.RawAtoms[i] = Quote("F." + layer[2..]);
            }
        foreach (var child in node.Children) MirrorNode(child);
    }
}
