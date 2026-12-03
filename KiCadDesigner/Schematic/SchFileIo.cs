using KiCadDesigner.PCB;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace KiCadDesigner.Schematic
{
    // ══════════════════════════════════════════════════════════════
    // .kicad_sch S-expression 읽기/쓰기
    // KiCad 8 / version 20231120 호환
    //
    // 주요 형식:
    //   (kicad_sch (version 20231120) (generator "...") (uuid "...")
    //     (paper "A4")
    //     (title_block (title "...") (date "...") (rev "...") (company "..."))
    //     (wire (pts (xy X Y) (xy X Y)) (stroke ...) (uuid "..."))
    //     (bus  (pts (xy X Y) (xy X Y)) (stroke ...) (uuid "..."))
    //     (junction (at X Y) (diameter D) (color R G B A) (uuid "..."))
    //     (no_connect (at X Y) (uuid "..."))
    //     (net_label (text "NAME") (at X Y ANGLE) (effects ...) (uuid "..."))
    //     (global_label (text "NAME") (shape input|output|...) (at X Y ANGLE) ...)
    //     (symbol (lib_id "LIB:NAME") (at X Y ANGLE) (unit N)
    //             (in_bom yes) (on_board yes) (uuid "...")
    //             (property "Reference" "R1" (at X Y ANGLE) (effects ...))
    //             (property "Value" "10k" ...)
    //             (pin "1" (uuid "...")))
    //   )
    // ══════════════════════════════════════════════════════════════
    public static class SchFileIo
    {
        private static readonly System.Globalization.CultureInfo Inv =
            System.Globalization.CultureInfo.InvariantCulture;

        // ══════════════════════════════════════════════════════════
        // SAVE
        // ══════════════════════════════════════════════════════════
        public static void Save(SchSheet sheet, string path) => File.WriteAllText(path, Serialize(sheet));

        internal static string Serialize(SchSheet sheet)
        {
            var sb = new StringBuilder();
            sb.AppendLine("(kicad_sch");
            sb.AppendLine("  (version 20231120)");
            sb.AppendLine("  (generator \"KiCadDesigner\")");
            sb.AppendLine($"  (uuid \"{Esc(sheet.Uuid)}\")");
            sb.AppendLine();
            string dimensions = sheet.Paper == "User" && sheet.CustomPaperSize is { } paper
                ? $" {Ff(paper.Width)} {Ff(paper.Height)}" : "";
            sb.AppendLine($"  (paper {Quote(sheet.Paper)}{dimensions}{(sheet.Portrait ? " portrait" : "")})");
            sb.AppendLine();
            sb.AppendLine("  (title_block");
            sb.AppendLine($"    (title \"{Esc(sheet.Title)}\")");
            sb.AppendLine($"    (date \"{Esc(sheet.Date)}\")");
            sb.AppendLine($"    (rev \"{Esc(sheet.Revision)}\")");
            sb.AppendLine($"    (company \"{Esc(sheet.Company)}\")");
            sb.AppendLine("  )");
            sb.AppendLine();

            sb.AppendLine("  (lib_symbols");
            foreach (var group in sheet.Components.Where(c => c.Def != null).GroupBy(c => c.Def!.LibId))
            {
                var definition = group.First().Def!;
                sb.AppendLine("    " + (definition.KiCadDefinition ?? WriteBuiltInDefinition(group.Key, definition)));
            }
            sb.AppendLine("  )");

            // ── Wires
            foreach (var w in sheet.Wires)
            {
                string tok = w.IsBusEntry ? "bus_entry" : w.IsBus ? "bus" : "wire";
                sb.AppendLine($"  ({tok}");
                if (w.IsBusEntry)
                {
                    sb.AppendLine($"    (at {Ff(w.Start.X)} {Ff(w.Start.Y)})");
                    sb.AppendLine($"    (size {Ff(w.End.X - w.Start.X)} {Ff(w.End.Y - w.Start.Y)})");
                }
                else
                    sb.AppendLine($"    (pts (xy {Ff(w.Start.X)} {Ff(w.Start.Y)}) (xy {Ff(w.End.X)} {Ff(w.End.Y)}))");
                string strokeType = w.Stroke.Type switch
                {
                    StrokeType.Solid => "solid", StrokeType.Dash => "dash", StrokeType.Dot => "dot",
                    StrokeType.DashDot => "dash_dot", StrokeType.DashDotDot => "dash_dot_dot", _ => "default"
                };
                var color = w.Stroke.Color;
                    string colorTag = color.IsEmpty ? "" : $" (color {color.R} {color.G} {color.B} {Ff(color.A / 255f)})";
                    sb.AppendLine($"    (stroke (width {Ff(w.Stroke.Width)}) (type {strokeType}){colorTag})");
                sb.AppendLine($"    (uuid \"{w.Uuid}\")");
                sb.AppendLine("  )");
            }

            // ── Junctions
            foreach (var j in sheet.Junctions)
            {
                float d = j.Diameter > 0f ? j.Diameter : 0f;   // 0 = system default
                sb.AppendLine($"  (junction (at {Ff(j.At.X)} {Ff(j.At.Y)}) (diameter {Ff(d)}) (color 0 0 0 0) (uuid \"{j.Uuid}\"))");
            }

            // ── No-Connects
            foreach (var n in sheet.NoConnects)
                sb.AppendLine($"  (no_connect (at {Ff(n.At.X)} {Ff(n.At.Y)}) (uuid \"{n.Uuid}\"))");

            // ── Labels
            foreach (var lbl in sheet.Labels)
            {
                string tok = lbl.Kind switch
                {
                    LabelKind.Global       => "global_label",
                    LabelKind.Hierarchical => "hierarchical_label",
                    _                      => "label"
                };
                sb.AppendLine($"  ({tok} {Quote(lbl.Text)}");
                if (lbl.Kind != LabelKind.Local)
                {
                    string shape = lbl.Shape switch
                    {
                        LabelShape.Input         => "input",
                        LabelShape.Output        => "output",
                        LabelShape.Bidirectional => "bidirectional",
                        LabelShape.TriState      => "tri_state",
                        _                        => "passive"
                    };
                    sb.AppendLine($"    (shape {shape})");
                }
                sb.AppendLine($"    (at {Ff(lbl.At.X)} {Ff(lbl.At.Y)} {Ff(lbl.Angle)})");
                if (lbl.FieldsAutoplaced) sb.AppendLine("    (fields_autoplaced yes)");
                sb.Append("    ");
                WriteEffects(sb, lbl.Style);
                sb.AppendLine();
                foreach (var entry in lbl.Fields.Values)
                    WriteField(sb, entry, entry.At ?? lbl.At);
                sb.AppendLine($"    (uuid \"{lbl.Uuid}\")");
                sb.AppendLine("  )");
            }

            // ── Symbol instances
            foreach (var comp in sheet.Components)
            {
                sb.AppendLine("  (symbol");
                sb.AppendLine($"    (lib_id \"{Esc(comp.LibId)}\")");
                if (comp.Def is { } embeddedDefinition && embeddedDefinition.LibId != comp.LibId)
                    sb.AppendLine($"    (lib_name \"{Esc(embeddedDefinition.LibId)}\")");
                sb.AppendLine($"    (at {Ff(comp.At.X)} {Ff(comp.At.Y)} {Ff(comp.Angle)})");
                if (comp.MirrorX) sb.AppendLine("    (mirror x)");
                if (comp.MirrorY) sb.AppendLine("    (mirror y)");
                sb.AppendLine($"    (unit {comp.Unit})");
                if (comp.BodyStyle > 1) sb.AppendLine($"    (body_style {comp.BodyStyle})");
                sb.AppendLine($"    (in_bom {(comp.InBom ? "yes" : "no")})");
                sb.AppendLine($"    (on_board {(comp.OnBoard ? "yes" : "no")})");
                sb.AppendLine($"    (uuid \"{comp.Uuid}\")");

                sb.AppendLine($"    (dnp {(comp.DoNotPopulate ? "yes" : "no")})");
                sb.AppendLine($"    (exclude_from_sim {(comp.ExcludeSimulation ? "yes" : "no")})");
                if (comp.ExcludePositionFiles) sb.AppendLine("    (in_pos_files no)");
                if (comp.ShowPinNames is { } pn) WritePinPreference("GreenEnco_PinNames", pn);
                if (comp.ShowPinNumbers is { } pb) WritePinPreference("GreenEnco_PinNumbers", pb);
                void WritePinPreference(string name, bool enabled) =>
                    sb.AppendLine($"    (property {Quote(name)} {Quote(enabled ? "yes" : "no")} (at 0 0 0) (effects (font (size 1 1)) (hide yes)))");
                foreach (var entry in comp.Fields.Values)
                    WriteField(sb, entry, comp.FieldPosition(entry));
                foreach (var extra in comp.ExtraProperties) sb.AppendLine("    " + extra);

                // 핀 uuid
                if (comp.Def != null)
                {
                    foreach (var pin in comp.Def.Pins.DistinctBy(p => p.Number))
                    {
                        if (!comp.PinUuids.TryGetValue(pin.Number, out string? pinId))
                        {
                            var hash = System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(comp.Uuid + ":" + pin.Number));
                            pinId = new Guid(hash.AsSpan(0, 16)).ToString("D");
                        }
                        var alternate = comp.PinFunctions.GetValueOrDefault(pin.Number);
                        sb.AppendLine($"    (pin {Quote(pin.Number)} (uuid {Quote(pinId)})" +
                            (string.IsNullOrEmpty(alternate) ? ")" : $" (alternate {Quote(alternate)}))"));
                    }
                }

                if (comp.Instances != null) sb.AppendLine("    " + comp.Instances);
                sb.AppendLine("  )");
            }

            foreach (var drawing in sheet.Drawings) sb.AppendLine("  " + WriteDrawing(drawing));
            foreach (var item in sheet.ExtraItems) sb.AppendLine("  " + item);
            sb.AppendLine(")");
            return sb.ToString();
        }

        private static void WriteField(StringBuilder output, SchField entry, SchPoint origin)
        {
            output.Append($"    (property {Quote(entry.Name)} {Quote(entry.Value)} (at {Ff(origin.X)} {Ff(origin.Y)} {Ff(entry.Angle)})");
            if (entry.ShowName) output.Append(" (show_name yes)");
            output.Append(' ');
            WriteEffects(output, entry);
            output.AppendLine(")");
        }

        private static void WriteEffects(StringBuilder output, SchField entry)
        {
            output.Append("(effects (font");
            if (!string.IsNullOrWhiteSpace(entry.FontName)) output.Append($" (face {Quote(entry.FontName)})");
            output.Append($" (size {Ff(entry.Size)} {Ff(entry.Size)})");
            if (entry.Bold) output.Append(" (bold yes)");
            if (entry.Italic) output.Append(" (italic yes)");
            if (!entry.Color.IsEmpty) output.Append($" (color {entry.Color.R} {entry.Color.G} {entry.Color.B} {Ff(entry.Color.A / 255f)})");
            output.Append(')');
            var keywords = string.Join(" ", new[] { entry.Horizontal, entry.Vertical }.Where(value => value != "center"));
            if (keywords.Length > 0) output.Append($" (justify {keywords})");
            if (entry.Hidden) output.Append(" (hide yes)");
            output.Append(')');
        }

        internal static string EditorDefinition(SchSymbolDef definition) =>
            definition.KiCadDefinition ?? WriteBuiltInDefinition(definition.LibId, definition);

        internal static SchSymbolDef ReadEditedDefinition(string data, string id, int unit, int style)
        {
            var node = PcbFileIo.ParseDocument(data);
            node.RawAtoms[0] = PcbFileIo.Quote(id);
            foreach (var group in node.Children.Where(item => item.Name == "symbol" && item.RawAtoms.Count > 0))
                group.RawAtoms[0] = PcbFileIo.Quote(id.Split(':').Last() + UnitSuffix(group.StrAt(0)));
            var parsed = ParseSExpr(node.Serialize()) ?? throw new InvalidDataException("심볼 정의가 올바르지 않습니다.");
            return ReadSymbolDefs(parsed, style).FirstOrDefault(symbol => symbol.Unit == unit)
                ?? throw new InvalidDataException($"편집한 심볼에 유닛 {unit}이 없습니다.");
        }

        private static string WriteBuiltInDefinition(string id, SchSymbolDef def)
        {
            var body = new StringBuilder();
            string Point(SchPoint point) => $"{Ff(point.X)} {Ff(-point.Y)}";
            string Stroke(SchStroke stroke, bool fill) =>
                $"(stroke (width {Ff(stroke.Width)}) (type default)) (fill (type {(fill ? "background" : "none")}))";
            foreach (var line in def.Polylines)
                if (line.Points.Count >= 2)
                    body.Append($"(polyline (pts {string.Join(" ", line.Points.Select(p => $"(xy {Point(p)})"))}) {Stroke(line.Stroke, line.Fill)}) ");
            foreach (var rect in def.Rects)
                body.Append($"(rectangle (start {Point(rect.Start)}) (end {Point(rect.End)}) {Stroke(rect.Stroke, rect.Fill)}) ");
            foreach (var circle in def.Circles)
                body.Append($"(circle (center {Point(circle.Center)}) (radius {Ff(circle.Radius)}) {Stroke(circle.Stroke, circle.Fill)}) ");
            foreach (var pin in def.Pins)
            {
                string electric = pin.ElecType switch
                {
                    PinElecType.PowerIn => "power_in",
                    PinElecType.PowerOut => "power_out",
                    PinElecType.Input => "input",
                    PinElecType.Output => "output",
                    PinElecType.Bidirectional => "bidirectional",
                    _ => "passive"
                };
                float angle = (-pin.Angle % 360 + 360) % 360;
                body.Append($"(pin {electric} line (at {Point(pin.At)} {Ff(angle)}) (length {Ff(pin.Length)}) " +
                    $"(name {Quote(pin.Name)} (effects (font (size 1 1)))) " +
                    $"(number {Quote(pin.Number)} (effects (font (size 1 1))))) ");
            }
            string name = id[(id.IndexOf(':') + 1)..];
            return $"(symbol {Quote(id)} (in_bom yes) (on_board yes) (symbol {Quote(name + "_1_1")} {body}))";
        }

        // ══════════════════════════════════════════════════════════
        // LOAD
        // ══════════════════════════════════════════════════════════
        public static SchSheet Load(string path) => Deserialize(File.ReadAllText(path));

        internal static SchSheet ReadClipboardFragment(string text)
        {
            var root = ParseSExpr(text);
            if (root?.Name != "kicad_sch") throw new InvalidDataException("회로도 클립보드 형식을 읽을 수 없습니다.");
            foreach (var item in root.Children.Where(node => node.Name is "wire" or "bus" or "bus_entry" or "junction"
                or "no_connect" or "symbol" or "label" or "global_label" or "hierarchical_label" or "text"
                or "polyline" or "rectangle" or "circle" or "arc" or "bezier"))
            {
                Rekey(item);
                if (item.Name != "symbol") continue;
                item.Children.RemoveAll(node => node.Name == "instances");
                foreach (var pin in item.ChildrenNamed("pin")) Rekey(pin);
                var reference = item.ChildrenNamed("property").FirstOrDefault(property => property.StrAt(0) == "Reference");
                if (reference is { Atoms.Count: >= 2 })
                    reference.Atoms[1] = Quote(reference.StrAt(1).TrimEnd("0123456789?".ToCharArray()) + "?");
            }
            return Deserialize(root.Serialize());

            static void Rekey(SNode item)
            {
                item.Children.RemoveAll(node => node.Name == "uuid");
                item.Children.Add(ParseSExpr($"(uuid {Quote(Guid.NewGuid().ToString("D"))})")!);
            }
        }

        internal static SchSheet Deserialize(string text)
        {
            var sheet = new SchSheet();
            var root  = ParseSExpr(text);
            if (root?.Name != "kicad_sch") throw new InvalidDataException("KiCad 회로도 파일이 아닙니다.");
            sheet.Uuid = root.Child("uuid")?.StrAt(0) ?? sheet.Uuid;

            var sourceDefinitions = root.Child("lib_symbols")?.ChildrenNamed("symbol") ?? [];
            var embedded = sourceDefinitions.SelectMany(n => ReadSymbolDefs(n)).ToDictionary(d => (d.LibId, d.Unit, 1));
            var specialStyles = root.ChildrenNamed("symbol")
                .Select(n => (Id: n.Child("lib_name")?.StrAt(0) ?? n.Child("lib_id")?.StrAt(0), Style: (int)(n.Child("body_style")?.FAt(0) ?? n.Child("convert")?.FAt(0) ?? 1)))
                .Where(s => s.Id != null && s.Style > 1).Distinct().ToLookup(s => s.Id!);
            foreach (var source in sourceDefinitions)
            foreach (var style in specialStyles[source.StrAt(0)])
                foreach (var definition in ReadSymbolDefs(source, style.Style))
                    embedded[(definition.LibId, definition.Unit, style.Style)] = definition;
            foreach (var node in root.Children)
            {
                switch (node.Name)
                {
                    case "paper":
                        sheet.Paper = node.StrAt(0);
                        sheet.Portrait = node.Atoms.Contains("portrait");
                        if (sheet.Paper == "User" && node.FAt(1) > 0 && node.FAt(2) > 0)
                            sheet.CustomPaperSize = new System.Drawing.SizeF(node.FAt(1), node.FAt(2));
                        break;
                    case "title_block":
                        foreach (var c in node.Children)
                        {
                            if      (c.Name == "title")   sheet.Title    = c.StrAt(0);
                            else if (c.Name == "date")    sheet.Date     = c.StrAt(0);
                            else if (c.Name == "rev")     sheet.Revision = c.StrAt(0);
                            else if (c.Name == "company") sheet.Company  = c.StrAt(0);
                        }
                        break;
                    case "sheet":
                        var child = node.ChildrenNamed("property").FirstOrDefault(p =>
                            p.StrAt(0) is "Sheetfile" or "Sheet file" or "Sheet File");
                        if (child is not null) sheet.ChildSheets.Add(child.StrAt(1));
                        sheet.ExtraItems.Add(node.Serialize());
                        break;
                    case "sheet_instances":
                    case "bus_alias":
                    case "text_box":
                        sheet.ExtraItems.Add(node.Serialize());
                        break;
                    case "text":
                        if (node.Child("at") is { } textAt)
                            sheet.Drawings.Add(new SchDrawing { NativeDefinition = node.Serialize(),
                                Text = node.StrAt(0), Points = [new SchPoint(textAt.FAt(0), textAt.FAt(1))],
                                Angle = textAt.FAt(2), Uuid = node.Child("uuid")?.StrAt(0) ?? Guid.NewGuid().ToString("D"),
                                TextStyle = ReadFieldStyle("Text", node), Link = node.Child("effects")?.Child("href")?.StrAt(0) ?? node.Child("href")?.StrAt(0) ?? "",
                                ExcludeSimulation = node.Child("exclude_from_sim")?.StrAt(0) == "yes" });
                        break;
                    case "polyline":
                    case "rectangle":
                    case "circle":
                    case "arc":
                    case "bezier":
                        if (ReadGraphicDrawing(node) is { } graphic) sheet.Drawings.Add(graphic);
                        else sheet.ExtraItems.Add(node.Serialize());
                        break;
                    case "bus_entry":
                        var at = node.Child("at");
                        var size = node.Child("size");
                        if (at != null && size != null)
                            sheet.Wires.Add(new SchWire
                            {
                                Uuid = node.Child("uuid")?.StrAt(0) ?? Guid.NewGuid().ToString("D"),
                                Start = new SchPoint(at.FAt(0), at.FAt(1)),
                                End = new SchPoint(at.FAt(0) + size.FAt(0), at.FAt(1) + size.FAt(1)),
                                IsBusEntry = true,
                                Stroke = ReadStroke(node.Child("stroke"))
                            });
                        break;
                    case "wire":
                        sheet.Wires.Add(ReadWire(node, false));
                        break;
                    case "bus":
                        sheet.Wires.Add(ReadWire(node, true));
                        break;
                    case "junction":
                        sheet.Junctions.Add(ReadJunction(node));
                        break;
                    case "no_connect":
                        sheet.NoConnects.Add(ReadNoConnect(node));
                        break;
                    case "label":
                    case "net_label":
                    case "global_label":
                    case "hierarchical_label":
                        sheet.Labels.Add(ReadLabel(node));
                        break;
                    case "symbol":
                        // lib_id 자식이 있으면 인스턴스, 아니면 내장 심볼 정의
                        if (node.Child("lib_id") != null)
                            sheet.Components.Add(ReadComponent(node, embedded));
                        break;
                }
            }
            return sheet;
        }

        // ── 개별 파서
        private static SchWire ReadWire(SNode n, bool isBus)
        {
            var pts = n.Child("pts");
            var xys = pts?.ReadPoints() ?? new List<SchPoint>();
            return new SchWire
            {
                Uuid = n.Child("uuid")?.StrAt(0) ?? Guid.NewGuid().ToString("D"),
                Stroke = ReadStroke(n.Child("stroke")),
                Start = xys.Count > 0 ? xys[0] : default,
                End   = xys.Count > 1 ? xys[1] : default,
                IsBus = isBus
            };
        }

        private static SchJunction ReadJunction(SNode n)
        {
            var at = n.Child("at");
            return new SchJunction
            {
                At       = new SchPoint(at?.FAt(0) ?? 0, at?.FAt(1) ?? 0),
                Diameter = n.Child("diameter")?.FAt(0) ?? 0f
            };
        }

        private static SchNoConnect ReadNoConnect(SNode n)
        {
            var at = n.Child("at");
            return new SchNoConnect
            {
                At = new SchPoint(at?.FAt(0) ?? 0, at?.FAt(1) ?? 0)
            };
        }

        private static SchLabel ReadLabel(SNode n)
        {
            var at    = n.Child("at");
            var kind  = n.Name switch
            {
                "global_label"       => LabelKind.Global,
                "hierarchical_label" => LabelKind.Hierarchical,
                _                    => LabelKind.Local
            };
            var shapeStr = n.Child("shape")?.StrAt(0) ?? "passive";
            var shape = shapeStr switch
            {
                "input"         => LabelShape.Input,
                "output"        => LabelShape.Output,
                "bidirectional" => LabelShape.Bidirectional,
                "tri_state"     => LabelShape.TriState,
                _               => LabelShape.Passive
            };
            var label = new SchLabel
            {
                Text  = n.Child("text")?.StrAt(0) ?? n.StrAt(0),
                At    = new SchPoint(at?.FAt(0) ?? 0, at?.FAt(1) ?? 0),
                Angle = at?.FAt(2) ?? 0,
                Kind  = kind,
                Uuid = n.Child("uuid")?.StrAt(0) ?? Guid.NewGuid().ToString("D"),
                Style = ReadFieldStyle("Label", n),
                FieldsAutoplaced = n.Child("fields_autoplaced") is { } auto && auto.StrAt(0) != "no",
                Shape = shape
            };
            foreach (var property in n.ChildrenNamed("property"))
                label.Fields[property.StrAt(0)] = ReadFieldStyle(property.StrAt(0), property);
            return label;
        }

        private static SchComponent ReadComponent(SNode n, Dictionary<(string, int, int), SchSymbolDef> embedded)
        {
            var libId = n.Child("lib_id")?.StrAt(0) ?? "";
            var embeddedId = n.Child("lib_name")?.StrAt(0) ?? libId;
            var at    = n.Child("at");
            int unit = (int)(n.Child("unit")?.FAt(0) ?? 1);
            int style = Math.Max(1, (int)(n.Child("body_style")?.FAt(0) ?? n.Child("convert")?.FAt(0) ?? 1));
            var comp  = new SchComponent
            {
                Uuid    = n.Child("uuid")?.StrAt(0) ?? Guid.NewGuid().ToString("D"),
                Instances = n.Child("instances")?.Serialize(),
                LibId   = libId,
                At      = new SchPoint(at?.FAt(0) ?? 0, at?.FAt(1) ?? 0),
                Angle   = at?.FAt(2) ?? 0,
                Unit    = unit,
                BodyStyle = style,
                InBom   = (n.Child("in_bom")?.StrAt(0) ?? "yes") == "yes",
                OnBoard = (n.Child("on_board")?.StrAt(0) ?? "yes") == "yes",
                Def     = embedded.GetValueOrDefault((embeddedId, unit, style)) ?? embedded.GetValueOrDefault((embeddedId, unit, 1)) ?? SchSymbolLibrary.Get(libId, unit)
            };
            // mirror
            foreach (var m in n.ChildrenNamed("mirror"))
            {
                var v = m.StrAt(0);
                if (v == "x") comp.MirrorX = true;
                if (v == "y") comp.MirrorY = true;
            }
            comp.DoNotPopulate = n.Child("dnp")?.StrAt(0) == "yes";
            comp.ExcludeSimulation = n.Child("exclude_from_sim")?.StrAt(0) == "yes";
            comp.ExcludePositionFiles = n.Child("in_pos_files")?.StrAt(0) == "no";
            if (n.Child("pin_names") is { } names) comp.ShowPinNames = !IsHidden(names);
            if (n.Child("pin_numbers") is { } numbers) comp.ShowPinNumbers = !IsHidden(numbers);
            foreach (var extra in n.Children.Where(node => node.Name is "embedded_files" or "embedded_fonts" or "pin_function"))
                comp.ExtraProperties.Add(extra.Serialize());

            foreach (var prop in n.ChildrenNamed("property"))
            {
                var name = prop.StrAt(0);
                if (name == "GreenEnco_PinNames") { comp.ShowPinNames = prop.StrAt(1) == "yes"; continue; }
                if (name == "GreenEnco_PinNumbers") { comp.ShowPinNumbers = prop.StrAt(1) == "yes"; continue; }
                comp.Fields[name] = ReadFieldStyle(name, prop);
            }
            foreach (var pin in n.ChildrenNamed("pin"))
            {
                var number = pin.StrAt(0);
                if (pin.Child("uuid") is { } uuid) comp.PinUuids[number] = uuid.StrAt(0);
                if (pin.Child("alternate") is { } alternate) comp.PinFunctions[number] = alternate.StrAt(0);
            }
            return comp;
        }

        private static SchField ReadFieldStyle(string name, SNode prop)
        {
            var effects = prop.Child("effects");
            var font = effects?.Child("font");
            var justify = effects?.Child("justify");
            var color = font?.Child("color") ?? effects?.Child("color");
            var entry = new SchField(name)
            {
                Value = prop.StrAt(1), At = PropertyPosition(prop), Angle = prop.Child("at")?.FAt(2) ?? 0,
                Size = font?.Child("size")?.FAt(1) is > 0 and var size ? size : 1.27f,
                FontName = font?.Child("face")?.StrAt(0) ?? "", Hidden = IsHidden(effects) || IsHidden(prop),
                ShowName = prop.Child("show_name")?.StrAt(0) == "yes",
                Bold = font?.Atoms.Contains("bold") == true || font?.Child("bold")?.StrAt(0) == "yes",
                Italic = font?.Atoms.Contains("italic") == true || font?.Child("italic")?.StrAt(0) == "yes",
                Horizontal = justify?.Atoms.FirstOrDefault(value => value is "left" or "right") ?? "center",
                Vertical = justify?.Atoms.FirstOrDefault(value => value is "top" or "bottom") ?? "center"
            };
            if (color != null && color.FAt(3) > 0)
                entry.Color = System.Drawing.Color.FromArgb(Math.Clamp((int)(color.FAt(3) * 255), 0, 255),
                    Math.Clamp((int)color.FAt(0), 0, 255), Math.Clamp((int)color.FAt(1), 0, 255),
                    Math.Clamp((int)color.FAt(2), 0, 255));
            return entry;
        }

        internal static string? UpdateInstanceReference(string? instances, string oldValue, string newValue)
        {
            if (instances == null) return null;
            var root = ParseSExpr(instances);
            if (root == null) return instances;
            foreach (var project in root.ChildrenNamed("project"))
            foreach (var path in project.ChildrenNamed("path"))
                if (path.Child("reference") is { } entry && entry.StrAt(0) == oldValue)
                    entry.Atoms[0] = Quote(newValue);
            return root.Serialize();
        }

        private static SchPoint? PropertyPosition(SNode property) =>
            property.Child("at") is { } at ? new SchPoint(at.FAt(0), at.FAt(1)) : null;

        // ══════════════════════════════════════════════════════════
        // Symbol Library (.kicad_sym) 파서
        // (kicad_symbol_lib (version ...) (generator ...)
        //   (symbol "NAME"
        //     (in_bom yes) (on_board yes)
        //     (property "Reference" "R" (at X Y ANGLE) (effects ...))
        //     (symbol "NAME_1_1"
        //       (polyline (pts (xy X Y) ...) (stroke ...) (fill (type none)))
        //       (rectangle (start X Y) (end X Y) (stroke ...) (fill (type none)))
        //       (circle (center X Y) (radius R) (stroke ...) (fill (type none)))
        //       (pin input line (at X Y ANGLE) (length L) (name "NAME" ...) (number "N" ...)))
        //   )
        // )
        // ══════════════════════════════════════════════════════════
        public static List<SchSymbolDef> LoadSymLib(string path)
        {
            var root = ParseSExpr(File.ReadAllText(path));
            if (root?.Name != "kicad_symbol_lib")
                throw new InvalidDataException("KiCad 심볼 라이브러리 파일이 아닙니다.");

            var symbols = root.ChildrenNamed("symbol").ToDictionary(n => n.StrAt(0));
            var resolved = new Dictionary<string, SNode>();
            var resolving = new HashSet<string>();
            var library = Path.GetFileNameWithoutExtension(path);

            SNode Resolve(string name)
            {
                if (resolved.TryGetValue(name, out var cached)) return cached;
                if (!symbols.TryGetValue(name, out var source) || !resolving.Add(name))
                    throw new InvalidDataException($"심볼 상속을 확인할 수 없습니다: {name}");

                var result = new SNode { Name = "symbol" };
                result.Atoms.Add(Quote($"{library}:{name}"));
                if (source.Child("extends") is { } extension)
                {
                    var parent = Resolve(extension.StrAt(0));
                    foreach (var child in parent.Children)
                    {
                        if (child.Name == "symbol")
                        {
                            var unit = new SNode { Name = "symbol" };
                            var suffix = UnitSuffix(child.StrAt(0));
                            unit.Atoms.Add(Quote(name + suffix));
                            unit.Children.AddRange(child.Children);
                            result.Children.Add(unit);
                        }
                        else
                        {
                            result.Children.Add(child);
                        }
                    }
                }

                foreach (var child in source.Children.Where(c => c.Name != "extends"))
                {
                    if (child.Name == "property")
                        result.Children.RemoveAll(c => c.Name == "property" && c.StrAt(0) == child.StrAt(0));
                    else if (child.Name == "symbol")
                        result.Children.RemoveAll(c => c.Name == "symbol" && c.StrAt(0) == child.StrAt(0));
                    else if (child.Name is "pin_names" or "pin_numbers" or "in_bom" or "on_board" or "power")
                        result.Children.RemoveAll(c => c.Name == child.Name);
                    result.Children.Add(child);
                }

                resolving.Remove(name);
                return resolved[name] = result;
            }

            return symbols.Keys.SelectMany(name => ReadSymbolDefs(Resolve(name))).ToList();
        }

        private static string UnitSuffix(string name)
        {
            var style = name.LastIndexOf('_');
            var unit = style > 0 ? name.LastIndexOf('_', style - 1) : -1;
            return unit >= 0 ? name[unit..] : "_1_1";
        }

        private static IEnumerable<SchSymbolDef> ReadSymbolDefs(SNode n, int style = 1)
        {
            var groups = n.ChildrenNamed("symbol").Select(node =>
            {
                var parts = UnitSuffix(node.StrAt(0)).Split('_');
                return (Node: node, Unit: int.TryParse(parts[1], out var unit) ? unit : 1,
                    Style: int.TryParse(parts[2], out var style) ? style : 1);
            }).ToList();
            var units = groups.Select(g => g.Unit).Where(unit => unit > 0).Distinct().Order().ToArray();
            if (units.Length == 0) units = [1];
            var definition = n.Serialize();
            foreach (var unit in units)
            {
                var def = ReadSymbolDef(n);
                def.Unit = unit;
                def.UnitCount = units.Length;
                def.KiCadDefinition = definition;
                ReadSymbolUnit(def, n);
                foreach (var group in groups.Where(g => (g.Unit == 0 || g.Unit == unit) && (g.Style == 0 || g.Style == style)))
                    ReadSymbolUnit(def, group.Node);
                yield return def;
            }
        }

        internal static IEnumerable<int> SymbolBodyStyles(SchSymbolDef? definition)
        {
            if (definition?.KiCadDefinition is not { } raw || ParseSExpr(raw) is not { } node) return [1];
            return node.ChildrenNamed("symbol").Select(group =>
                int.TryParse(UnitSuffix(group.StrAt(0)).Split('_')[2], out int style) ? style : 1)
                .Where(style => style > 0).Append(1).Distinct().ToArray();
        }

        internal static SchSymbolDef? ResolveSymbolVariant(SchSymbolDef? definition, int unit, int style)
        {
            if (definition?.KiCadDefinition is not { } raw || ParseSExpr(raw) is not { } node)
                return definition?.Unit == unit && style == 1 ? definition : null;
            return ReadSymbolDefs(node, style).FirstOrDefault(candidate => candidate.Unit == unit);
        }

        private static SchSymbolDef ReadSymbolDef(SNode n)
        {
            var id = n.StrAt(0);
            var def = new SchSymbolDef
            {
                Name = id[(id.IndexOf(':') + 1)..],
                LibId = id,
                InBom = (n.Child("in_bom")?.StrAt(0) ?? "yes") == "yes",
                OnBoard = (n.Child("on_board")?.StrAt(0) ?? "yes") == "yes",
                ShowPinNames = !IsHidden(n.Child("pin_names")),
                ShowPinNumbers = !IsHidden(n.Child("pin_numbers"))
            };

            foreach (var prop in n.ChildrenNamed("property"))
            {
                var pn = prop.StrAt(0); var pv = prop.StrAt(1);
                switch (pn)
                {
                    case "Reference": def.ReferencePrefix = pv.TrimEnd('?'); break;
                    case "Value": def.DefaultValue = pv; break;
                    case "Footprint": def.Footprint  = pv; break;
                    case "Datasheet": def.Datasheet  = pv; break;
                    case "Description":
                    case "ki_description": def.Desc  = pv; break;
                    case "ki_keywords":    def.Keyword = pv; break;
                }
            }

            return def;
        }

        private static void ReadSymbolUnit(SchSymbolDef def, SNode n)
        {
            ReadSymbolGraphics(def, n);
            foreach (var pin in n.ChildrenNamed("pin"))
                def.Pins.Add(ReadPin(pin));
        }

        private static void ReadSymbolGraphics(SchSymbolDef def, SNode n)
        {
            foreach (var pl in n.ChildrenNamed("polyline"))
            {
                var pts    = pl.Child("pts")?.ReadPoints(symbolLocal: true) ?? new List<SchPoint>();
                var stroke = ReadStroke(pl.Child("stroke"));
                bool fill  = (pl.Child("fill")?.Child("type")?.StrAt(0) ?? "none") != "none";
                def.Polylines.Add(new SymPolyline(pts, stroke, fill));
            }
            foreach (var r in n.ChildrenNamed("rectangle"))
            {
                var s  = r.Child("start"); var e = r.Child("end");
                var stroke = ReadStroke(r.Child("stroke"));
                bool fill  = (r.Child("fill")?.Child("type")?.StrAt(0) ?? "none") != "none";
                def.Rects.Add(new SymRectangle(
                    new SchPoint(s?.FAt(0) ?? 0, -(s?.FAt(1) ?? 0)),
                    new SchPoint(e?.FAt(0) ?? 0, -(e?.FAt(1) ?? 0)),
                    stroke, fill));
            }
            foreach (var c in n.ChildrenNamed("circle"))
            {
                var cen  = c.Child("center");
                float rad = c.Child("radius")?.FAt(0) ?? 1f;
                var stroke = ReadStroke(c.Child("stroke"));
                bool fill  = (c.Child("fill")?.Child("type")?.StrAt(0) ?? "none") != "none";
                def.Circles.Add(new SymCircle(
                    new SchPoint(cen?.FAt(0) ?? 0, -(cen?.FAt(1) ?? 0)), rad, stroke, fill));
            }
            foreach (var a in n.ChildrenNamed("arc"))
            {
                var s = a.Child("start"); var m = a.Child("mid"); var e = a.Child("end");
                var stroke = ReadStroke(a.Child("stroke"));
                bool fill  = (a.Child("fill")?.Child("type")?.StrAt(0) ?? "none") != "none";
                def.Arcs.Add(new SymArc(
                    new SchPoint(s?.FAt(0) ?? 0, -(s?.FAt(1) ?? 0)),
                    new SchPoint(m?.FAt(0) ?? 0, -(m?.FAt(1) ?? 0)),
                    new SchPoint(e?.FAt(0) ?? 0, -(e?.FAt(1) ?? 0)),
                    stroke, fill));
            }
            foreach (var t in n.ChildrenNamed("text"))
            {
                var at = t.Child("at");
                var effects = new SchEffects(new SchFont());
                def.Texts.Add(new SymText(t.StrAt(0),
                    new SchPoint(at?.FAt(0) ?? 0, -(at?.FAt(1) ?? 0)),
                    -(at?.FAt(2) ?? 0), effects));
            }
        }

        private static SchPin ReadPin(SNode n)
        {
            // (pin ELEC_TYPE GRAPHIC_STYLE (at X Y ANGLE) (length L) (name "N" ...) (number "N" ...))
            var elecStr  = n.StrAt(0);
            var graphStr = n.StrAt(1);
            var at = n.Child("at");
            var pin = new SchPin
            {
                ElecType     = ParsePinElecType(elecStr),
                GraphicStyle = ParsePinGraphicStyle(graphStr),
                At           = new SchPoint(at?.FAt(0) ?? 0, -(at?.FAt(1) ?? 0)),
                Angle        = -(at?.FAt(2) ?? 0),
                Length       = n.Child("length")?.FAt(0) ?? 2.54f,
                Name         = n.Child("name")?.StrAt(0) ?? "~",
                Number       = n.Child("number")?.StrAt(0) ?? "1",
                Hidden       = IsHidden(n)
            };
            pin.AlternateFunctions.AddRange(n.ChildrenNamed("alternate").Select(a => a.StrAt(0)));
            return pin;
        }

        private static bool IsHidden(SNode? node) =>
            node != null && (node.Atoms.Contains("hide") ||
                node.Child("hide") is { } hide && hide.StrAt(0) != "no");

        private static SchStroke ReadStroke(SNode? n)
        {
            if (n == null) return new SchStroke();
            float w    = n.Child("width")?.FAt(0) ?? 0f;
            var typeStr = n.Child("type")?.StrAt(0) ?? "default";
            var stype = typeStr switch
            {
                "dash"        => StrokeType.Dash,
                "dot"         => StrokeType.Dot,
                "dash_dot"    => StrokeType.DashDot,
                "dash_dot_dot"=> StrokeType.DashDotDot,
                "solid"       => StrokeType.Solid,
                _             => StrokeType.Default
            };
            var c = n.Child("color");
            var color = c == null || c.FAt(3) <= 0 ? System.Drawing.Color.Empty : System.Drawing.Color.FromArgb(
                Math.Clamp((int)MathF.Round(c.FAt(3) * 255), 0, 255),
                Math.Clamp((int)c.FAt(0), 0, 255), Math.Clamp((int)c.FAt(1), 0, 255), Math.Clamp((int)c.FAt(2), 0, 255));
            return new SchStroke(w, stype, color);
        }

        private static PinElecType ParsePinElecType(string s) => s switch
        {
            "input"           => PinElecType.Input,
            "output"          => PinElecType.Output,
            "bidirectional"   => PinElecType.Bidirectional,
            "tri_state"       => PinElecType.TriState,
            "passive"         => PinElecType.Passive,
            "free"            => PinElecType.Free,
            "unspecified"     => PinElecType.Unspecified,
            "power_in"        => PinElecType.PowerIn,
            "power_out"       => PinElecType.PowerOut,
            "open_collector"  => PinElecType.OpenCollector,
            "open_emitter"    => PinElecType.OpenEmitter,
            "no_connect"      => PinElecType.NoConnect,
            _                 => PinElecType.Passive
        };

        private static PinGraphicStyle ParsePinGraphicStyle(string s) => s switch
        {
            "line"            => PinGraphicStyle.Line,
            "inverted"        => PinGraphicStyle.Inverted,
            "clock"           => PinGraphicStyle.Clock,
            "inverted_clock"  => PinGraphicStyle.InvertedClock,
            "input_low"       => PinGraphicStyle.InputLow,
            "clock_low"       => PinGraphicStyle.ClockLow,
            "output_low"      => PinGraphicStyle.OutputLow,
            "edge_clock_high" => PinGraphicStyle.EdgeClockHigh,
            "non_logic"       => PinGraphicStyle.NonLogic,
            _                 => PinGraphicStyle.Line
        };

        // ══════════════════════════════════════════════════════════
        // S-expression mini-parser
        // ══════════════════════════════════════════════════════════
        private class SNode
        {
            public string       Name     { get; set; } = "";
            public List<string> Atoms    { get; }      = new();
            public List<SNode>  Children { get; }      = new();

            public SNode?       Child(string name) => Children.Find(c => c.Name == name);
            public List<SNode>  ChildrenNamed(string name) => Children.FindAll(c => c.Name == name);

            // 따옴표 제거한 Atom 값
            public string StrAt(int idx = 0) =>
                Atoms.Count > idx ? Unquote(Atoms[idx]) : "";

            public string Serialize() =>
                "(" + string.Join(" ", new[] { Name }.Concat(Atoms).Concat(Children.Select(c => c.Serialize()))) + ")";

            // float Atom 값
            public float FAt(int idx = 0) =>
                Atoms.Count > idx &&
                float.TryParse(Atoms[idx],
                    System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : 0f;

            // pts 하위 xy 목록
            public List<SchPoint> ReadPoints(bool symbolLocal = false)
            {
                var list = new List<SchPoint>();
                foreach (var c in Children)
                    if (c.Name == "xy")
                        list.Add(new SchPoint(c.FAt(0), symbolLocal ? -c.FAt(1) : c.FAt(1)));
                return list;
            }
        }

        private static SNode? ParseSExpr(string src)
        {
            var tokens = Tokenize(src);
            int idx    = 0;
            var root = ParseNode(tokens, ref idx);
            if (root == null || idx != tokens.Count)
                throw new InvalidDataException("S-expression 구문이 올바르지 않습니다.");
            return root;
        }

        private static List<string> Tokenize(string src)
        {
            var tokens = new List<string>();
            int i = 0, n = src.Length;
            while (i < n)
            {
                char ch = src[i];
                if (char.IsWhiteSpace(ch)) { i++; continue; }
                if (ch == ';') { while (i < n && src[i] != '\n') i++; continue; }   // 주석
                if (ch == '(' || ch == ')') { tokens.Add(ch.ToString()); i++; continue; }
                if (ch == '"')
                {
                    int j = i + 1;
                    while (j < n && src[j] != '"')
                        j += src[j] == '\\' ? 2 : 1;
                    if (j >= n) throw new InvalidDataException("닫히지 않은 문자열입니다.");
                    tokens.Add(src[i..(j + 1)]);
                    i = j + 1;
                    continue;
                }
                // atom
                int k = i;
                while (k < n && !char.IsWhiteSpace(src[k]) && src[k] != '(' && src[k] != ')') k++;
                tokens.Add(src[i..k]);
                i = k;
            }
            return tokens;
        }

        private static SNode? ParseNode(List<string> tokens, ref int idx, int depth = 0)
        {
            if (idx >= tokens.Count || tokens[idx] != "(") return null;
            if (depth >= 128) throw new InvalidDataException("파일 중첩이 너무 깊습니다.");
            idx++;
            if (idx >= tokens.Count || tokens[idx] is "(" or ")")
                throw new InvalidDataException("목록 이름이 없습니다.");
            var node = new SNode { Name = tokens[idx++].Trim('"') };
            while (idx < tokens.Count && tokens[idx] != ")")
            {
                if (tokens[idx] == "(")
                {
                    var child = ParseNode(tokens, ref idx, depth + 1);
                    if (child != null) node.Children.Add(child);
                }
                else
                    node.Atoms.Add(tokens[idx++]);
            }
            if (idx == tokens.Count) throw new InvalidDataException("닫히지 않은 목록입니다.");
            idx++;
            return node;
        }

        private static string Quote(string value) => "\"" + Esc(value) + "\"";

        private static string Unquote(string token)
        {
            if (!token.StartsWith('"')) return token;
            var value = new StringBuilder();
            for (int i = 1; i < token.Length - 1; i++)
            {
                var ch = token[i];
                if (ch == '\\' && i < token.Length - 2)
                {
                    ch = token[++i];
                    if (ch == 'n') ch = '\n';
                    else if (ch == 'r') ch = '\r';
                    else if (ch == 't') ch = '\t';
                }
                value.Append(ch);
            }
            return value.ToString();
        }

        // ── Helpers
        private static string WriteDrawing(SchDrawing drawing)
        {
            if (drawing.Points.Length == 0 || ParseSExpr(drawing.NativeDefinition) is not { } node)
                return drawing.NativeDefinition;
            if (drawing.Text != null && node.Child("at") is { } at)
            {
                at.Atoms.Clear();
                at.Atoms.AddRange([Ff(drawing.Points[0].X), Ff(drawing.Points[0].Y), Ff(drawing.Angle)]);
                if (!drawing.TextEdited) return node.Serialize();
                node.Atoms[0] = Quote(drawing.Text);
                var previousEffects = node.Child("effects");
                node.Children.RemoveAll(child => child.Name is "effects" or "href" or "exclude_from_sim");
                var effects = new StringBuilder();
                WriteEffects(effects, drawing.TextStyle);
                var updatedEffects = ParseSExpr(effects.ToString())!;
                if (previousEffects?.Child("font") is { } previousFont && updatedEffects.Child("font") is { } updatedFont)
                    updatedFont.Children.AddRange(previousFont.Children.Where(child =>
                        child.Name is not ("face" or "size" or "bold" or "italic" or "color")));
                if (previousEffects != null)
                    updatedEffects.Children.AddRange(previousEffects.Children.Where(child =>
                        child.Name is not ("font" or "justify" or "hide" or "color" or "href")));
                node.Children.Add(updatedEffects);
                if (drawing.ExcludeSimulation)
                    node.Children.Add(ParseSExpr("(exclude_from_sim yes)")!);
                if (drawing.Link.Length > 0)
                    updatedEffects.Children.Add(ParseSExpr($"(href {Quote(drawing.Link)})")!);
            }
            else if (drawing.Text == null && drawing.Kind is SchGraphicKind.Rectangle or SchGraphicKind.Circle or SchGraphicKind.Arc)
            {
                string[] fields = drawing.Kind switch
                {
                    SchGraphicKind.Rectangle => ["start", "end"],
                    SchGraphicKind.Arc => ["start", "mid", "end"],
                    _ => ["center"]
                };
                for (int i = 0; i < fields.Length; i++)
                    if (node.Child(fields[i]) is { } point)
                    {
                        point.Atoms.Clear();
                        point.Atoms.AddRange([Ff(drawing.Points[i].X), Ff(drawing.Points[i].Y)]);
                    }
                if (drawing.Kind == SchGraphicKind.Circle && node.Child("radius") is { } radius)
                {
                    radius.Atoms.Clear();
                    radius.Atoms.Add(Ff(drawing.Points[0].DistanceTo(drawing.Points[1])));
                }
            }
            else if (node.Child("pts") is { } points)
            {
                points.Children.Clear();
                foreach (var point in drawing.Points)
                {
                    var xy = new SNode { Name = "xy" };
                    xy.Atoms.AddRange([Ff(point.X), Ff(point.Y)]);
                    points.Children.Add(xy);
                }
            }
            return node.Serialize();
        }

        private static SchDrawing? ReadGraphicDrawing(SNode node)
        {
            var kind = node.Name switch
            {
                "rectangle" => SchGraphicKind.Rectangle,
                "circle" => SchGraphicKind.Circle,
                "arc" => SchGraphicKind.Arc,
                "bezier" => SchGraphicKind.Bezier,
                _ => SchGraphicKind.Polyline
            };
            static SchPoint Point(SNode item) => new(item.FAt(0), item.FAt(1));
            SchPoint[] points = kind switch
            {
                SchGraphicKind.Rectangle when node.Child("start") is { } start && node.Child("end") is { } end => [Point(start), Point(end)],
                SchGraphicKind.Circle when node.Child("center") is { } center && node.Child("radius") is { } radius =>
                    [Point(center), new(center.FAt(0) + radius.FAt(0), center.FAt(1))],
                SchGraphicKind.Arc when node.Child("start") is { } start && node.Child("mid") is { } mid && node.Child("end") is { } end =>
                    [Point(start), Point(mid), Point(end)],
                SchGraphicKind.Bezier or SchGraphicKind.Polyline => node.Child("pts")?.ReadPoints().ToArray() ?? [],
                _ => []
            };
            return points.Length < 2 ? null : new SchDrawing { Kind = kind, NativeDefinition = node.Serialize(),
                Points = points, Uuid = node.Child("uuid")?.StrAt(0) ?? Guid.NewGuid().ToString("D") };
        }

        internal static SchDrawing CreateGraphicDrawing(SchGraphicKind kind, SchPoint[] points)
        {
            string At(string field, SchPoint point) => $"({field} {Ff(point.X)} {Ff(point.Y)})";
            var body = kind switch
            {
                SchGraphicKind.Rectangle => $"rectangle {At("start", points[0])} {At("end", points[1])}",
                SchGraphicKind.Circle => $"circle {At("center", points[0])} (radius {Ff(points[0].DistanceTo(points[1]))})",
                SchGraphicKind.Arc => $"arc {At("start", points[0])} {At("mid", points[1])} {At("end", points[2])}",
                SchGraphicKind.Bezier => $"bezier (pts {string.Join(" ", points.Select(point => At("xy", point)))})",
                _ => throw new ArgumentOutOfRangeException(nameof(kind))
            };
            var id = Guid.NewGuid().ToString("D");
            string native = $"({body} (stroke (width 0) (type default)) (fill (type none)) (uuid {Quote(id)}))";
            return new SchDrawing { Uuid = id, NativeDefinition = native, Kind = kind, Points = points };
        }

        internal static SchDrawing CreateDrawing(SchPoint[] points, string? text = null)
        {
            var id = Guid.NewGuid().ToString("D");
            string definition = text == null
                ? $"(polyline (pts {string.Join(" ", points.Select(p => $"(xy {Ff(p.X)} {Ff(p.Y)})"))}) (stroke (width 0) (type default)) (fill (type none)) (uuid {Quote(id)}))"
                : $"(text {Quote(text)} (at {Ff(points[0].X)} {Ff(points[0].Y)} 0) (effects (font (size 1.27 1.27))) (uuid {Quote(id)}))";
            return new SchDrawing { Uuid = id, NativeDefinition = definition, Points = points, Text = text };
        }

        private static string Ff(float v) =>
            v.ToString("F6", Inv);

        private static string Esc(string s) =>
            s.Replace("\\", "\\\\").Replace("\"", "\\\"")
                .Replace("\r", "\\r").Replace("\n", "\\n").Replace("\t", "\\t");
    }
}

