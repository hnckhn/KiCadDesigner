using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;

namespace KiCadDesigner.PCB
{
    /// <summary>
    /// KiCad 8 .kicad_pcb (S-expression) 파일 입출력
    ///
    /// 주요 변경 (KiCad 8 / version 20240108):
    ///  - 좌표 precision F6 (1nm 해상도)
    ///  - segment/via/gr_line/gr_circle 에 uuid 토큰 사용
    ///  - net은 net_name 문자열이 아닌 net index (kicad_pcb 최상위 (net ...) 선언 필요)
    ///  - gr_line/gr_circle stroke: (stroke (width W) (type default))
    ///  - footprint property: Reference/Value/Footprint/Datasheet
    ///  - pad layers: 적합한 레이어 목록 명시 (F.Cu F.Paste F.Mask 등)
    ///  - zone: filled_areas_thickness, hatch 등 필수 필드
    /// </summary>
    public static partial class PcbFileIo
    {
        // ══════════════════════════════════════════════════════════
        // Save
        // ══════════════════════════════════════════════════════════
        public static void Save(PcbBoard board, string path) => File.WriteAllText(path, Serialize(board));

        internal static string Serialize(PcbBoard board) => SerializeCore(board, null);

        internal static int SaveFabricationCopy(PcbBoard board, string path)
        {
            int removed = 0;
            File.WriteAllText(path, SerializeCore(board, () => removed++));
            return removed;
        }

        private static string SerializeCore(PcbBoard board, Action? omittedEdge)
        {
            var sb = new StringBuilder();

            // ── 헤더
            sb.AppendLine("(kicad_pcb");
            sb.AppendLine("  (version 20240108)");
            sb.AppendLine("  (generator \"KiCadDesigner\")");
            sb.AppendLine("  (generator_version \"0.1\")");
            sb.AppendLine();

            // ── 일반 설정
            sb.AppendLine("  (general");
            sb.AppendLine($"    (thickness {F(board.Thickness)})");
            sb.AppendLine("    (legacy_teardrops no)");
            sb.AppendLine("  )");
            sb.AppendLine();

            // ── 페이지
            string paperDimensions = board.Paper == "User" && board.CustomPaperSize is { } custom
                ? $" {F(custom.Width)} {F(custom.Height)}" : "";
            sb.AppendLine($"  (paper {Quote(board.Paper)}{paperDimensions}{(board.Portrait ? " portrait" : "")})");
            sb.AppendLine();

            // ── 타이틀블록
            sb.AppendLine("  (title_block");
            sb.AppendLine($"    (title \"{EscStr(board.Title)}\")");
            sb.AppendLine($"    (date \"{EscStr(board.Date)}\")");
            sb.AppendLine($"    (rev \"{EscStr(board.Revision)}\")");
            sb.AppendLine($"    (company \"{EscStr(board.Company)}\")");
            sb.AppendLine("  )");
            sb.AppendLine();

            // ── 레이어 테이블 (KiCad 8 canonical)
            sb.AppendLine("  (layers");
            foreach (var copper in board.CopperStack())
                sb.AppendLine($"    ({(int)copper} {Quote(LayerName(copper))} {board.CopperLayerTypes.GetValueOrDefault(copper, "signal")}{LayerAlias(board, copper)})");
            sb.AppendLine("    (32 \"B.Adhes\" user \"B.Adhesive\")");
            sb.AppendLine("    (33 \"F.Adhes\" user \"F.Adhesive\")");
            sb.AppendLine("    (34 \"B.Paste\" user)");
            sb.AppendLine("    (35 \"F.Paste\" user)");
            sb.AppendLine("    (36 \"B.SilkS\" user \"B.Silkscreen\")");
            sb.AppendLine("    (37 \"F.SilkS\" user \"F.Silkscreen\")");
            sb.AppendLine("    (38 \"B.Mask\" user)");
            sb.AppendLine("    (39 \"F.Mask\" user)");
            sb.AppendLine("    (40 \"Dwgs.User\" user \"User.Drawings\")");
            sb.AppendLine("    (41 \"Cmts.User\" user \"User.Comments\")");
            sb.AppendLine("    (42 \"Eco1.User\" user \"User.Eco1\")");
            sb.AppendLine("    (43 \"Eco2.User\" user \"User.Eco2\")");
            sb.AppendLine("    (44 \"Edge.Cuts\" user)");
            sb.AppendLine("    (45 \"Margin\" user)");
            sb.AppendLine("    (46 \"B.CrtYd\" user \"B.Courtyard\")");
            sb.AppendLine("    (47 \"F.CrtYd\" user \"F.Courtyard\")");
            sb.AppendLine("    (48 \"B.Fab\" user)");
            sb.AppendLine("    (49 \"F.Fab\" user)");
            foreach (var layer in UsedUserLayers(board))
            {
                string alias = board.UserLayerNames.GetValueOrDefault(layer, "");
                sb.AppendLine($"    ({(int)layer} {Quote(LayerName(layer))} user{(alias.Length == 0 ? "" : " " + Quote(alias))})");
            }
            sb.AppendLine("  )");
            sb.AppendLine();

            var setup = ParseDocument(board.NativeSetup ?? DefaultSetup);
            setup.Replace("pad_to_mask_clearance", F(board.MaskMargin));
            SetOptional(setup, "pad_to_paste_clearance", board.PasteMargin);
            SetOptional(setup, "pad_to_paste_clearance_ratio", board.PasteRatio);
            setup.Children.RemoveAll(child => child.Name == "tenting");
            if (!board.FrontViasTented || !board.BackViasTented)
                setup.Children.Add(ParseDocument($"(tenting (front {YesNo(board.FrontViasTented)}) (back {YesNo(board.BackViasTented)}))"));
            sb.Append("  ").AppendLine(setup.Serialize());
            if (board.EmbeddedFiles != null) sb.Append("  ").AppendLine(board.EmbeddedFiles);
            sb.AppendLine();

            // ── 넷 목록 (index 기반)
            var netMap = BuildNetMap(board);
            sb.AppendLine("  (net 0 \"\")");
            foreach (var kv in netMap)
                sb.AppendLine($"  (net {kv.Value} \"{EscStr(kv.Key)}\")");
            sb.AppendLine();

            // ── 풋프린트
            foreach (var fp in board.Footprints)
                WriteFp(sb, fp, netMap, omittedEdge);

            // ── 그래픽 선
            foreach (var l in board.GLines)
            {
                if (omittedEdge != null && IsCollapsedEdge(l, default))
                {
                    omittedEdge();
                    continue;
                }
                sb.AppendLine($"  (gr_line");
                sb.AppendLine($"    (start {F(l.Start.X)} {F(l.Start.Y)})");
                sb.AppendLine($"    (end {F(l.End.X)} {F(l.End.Y)})");
                sb.AppendLine($"    (stroke (width {F(l.Width)}) (type default))");
                sb.AppendLine($"    (layer \"{LayerName(l.Layer)}\")");
                sb.AppendLine($"    (uuid \"{l.Uuid}\")");
                sb.AppendLine($"  )");
            }

            // ── 그래픽 원
            foreach (var c in board.GCircles)
            {
                // KiCad 8: gr_circle는 center + end (반지름 끝점)
                sb.AppendLine($"  (gr_circle");
                sb.AppendLine($"    (center {F(c.Center.X)} {F(c.Center.Y)})");
                sb.AppendLine($"    (end {F(c.Center.X + c.Radius)} {F(c.Center.Y)})");
                sb.AppendLine($"    (stroke (width {F(c.Width)}) (type default))");
                sb.AppendLine($"    (fill {(c.Filled ? "solid" : "none")})");
                sb.AppendLine($"    (layer \"{LayerName(c.Layer)}\")");
                sb.AppendLine($"    (uuid \"{c.Uuid}\")");
                sb.AppendLine($"  )");
            }

            // ── 텍스트
            foreach (var pathItem in board.GPaths)
                sb.Append("  ").AppendLine(pathItem.Definition);

            foreach (var text in board.Texts)
            {
                var node = text.NativeDefinition == null ? ParseDocument($"(gr_text {Quote(text.Text)} (uuid {Quote(text.Uuid)}))")
                    : ParseDocument(text.NativeDefinition);
                UpdateText(node, text, default, force: text.NativeDefinition == null);
                sb.Append("  ").AppendLine(node.Serialize());
            }

            // ── 트랙
            foreach (var tr in board.Tracks)
            {
                int netIdx = netMap.TryGetValue(tr.Net, out int ni) ? ni : 0;
                sb.AppendLine(tr.Mid == null ? "  (segment" : "  (arc");
                if (tr.Locked) sb.AppendLine("    (locked yes)");
                sb.AppendLine($"    (start {F(tr.Start.X)} {F(tr.Start.Y)})");
                if (tr.Mid is { } middle) sb.AppendLine($"    (mid {F(middle.X)} {F(middle.Y)})");
                sb.AppendLine($"    (end {F(tr.End.X)} {F(tr.End.Y)})");
                sb.AppendLine($"    (width {F(tr.Width)})");
                if (tr.MaskLayer is { } mask)
                {
                    sb.AppendLine($"    (layers {Quote(LayerName(tr.Layer))} {Quote(LayerName(mask))})");
                    if (tr.MaskExpansion is { } margin) sb.AppendLine($"    (solder_mask_margin {F(margin)})");
                }
                else sb.AppendLine($"    (layer {Quote(LayerName(tr.Layer))})");
                sb.AppendLine($"    (net {netIdx})");
                sb.AppendLine($"    (uuid \"{tr.Uuid}\")");
                sb.AppendLine($"  )");
            }

            // ── 비아
            foreach (var v in board.Vias)
            {
                int netIdx = netMap.TryGetValue(v.Net, out int ni) ? ni : 0;
                var node = v.NativeDefinition == null ? ParseDocument($"(via (uuid {Quote(v.Uuid)}))") :
                    ParseDocument(v.NativeDefinition);
                node.RawAtoms.RemoveAll(atom => atom is "blind" or "micro" or "locked");
                if (v.ViaKind.Length > 0) node.RawAtoms.Insert(0, v.ViaKind);
                SetLocked(node, v.Locked);
                node.Replace("at", F(v.At.X), F(v.At.Y));
                node.Replace("size", F(v.Size));
                node.Replace("drill", F(v.Drill));
                node.Replace("layers", Quote(LayerName(v.LayerFrom)), Quote(LayerName(v.LayerTo)));
                node.Replace("net", netIdx.ToString(System.Globalization.CultureInfo.InvariantCulture));
                node.Children.RemoveAll(child => child.Name == "tenting");
                if (v.FrontTented.HasValue || v.BackTented.HasValue)
                    node.Children.Add(ParseDocument($"(tenting (front {YesNo(v.FrontTented)}) (back {YesNo(v.BackTented)}))"));
                node.Children.RemoveAll(child => child.Name is "filling" or "capping");
                if (v.HoleTreatment.Filled is { } filled) node.Replace("filling", YesNo(filled));
                if (v.HoleTreatment.Capped is { } capped) node.Replace("capping", YesNo(capped));
                sb.Append("  ").AppendLine(node.Serialize());
            }

            foreach (var zone in board.Zones)
                sb.Append("  ").AppendLine(WriteZone(zone, netMap));

            sb.AppendLine(")");
            return sb.ToString();
        }

        private static bool IsCollapsedEdge(PcbGraphicLine line, PcbPoint origin) =>
            line.Layer == PcbLayer.EdgeCuts &&
            F(line.Start.X - origin.X) == F(line.End.X - origin.X) &&
            F(line.Start.Y - origin.Y) == F(line.End.Y - origin.Y);

        private static void WriteFp(StringBuilder sb, PcbFootprint fp, Dictionary<string, int> netMap, Action? omittedEdge = null)
        {
            if (fp.NativeDefinition != null)
            {
                WriteNativeFootprint(sb, fp, netMap, omittedEdge);
                return;
            }

            string layer = LayerName(fp.Layer);
            sb.AppendLine($"  (footprint \"{EscStr(fp.LibId)}\"");
            sb.AppendLine($"    (layer \"{layer}\")");
            sb.AppendLine($"    (uuid \"{fp.Uuid}\")");
            if (!string.IsNullOrEmpty(fp.SchematicPath))
                sb.AppendLine($"    (path {Quote(fp.SchematicPath)})");
            sb.Append($"    (at {F(fp.At.X)} {F(fp.At.Y)}");
            if (fp.Angle != 0) sb.Append($" {F(fp.Angle)}");
            sb.AppendLine(")");
            sb.AppendLine($"    (descr \"\")");
            sb.AppendLine($"    (tags \"\")");
            var metadata = new SNode { Name = "footprint" };
            UpdateFootprintMetadata(metadata, fp);
            foreach (var entry in metadata.Children) sb.Append("    ").AppendLine(entry.Serialize());
            if (fp.Datasheet.Length > 0) sb.AppendLine($"    (property \"Datasheet\" {Quote(fp.Datasheet)} (at 0 0) (layer \"{(fp.Layer == PcbLayer.BCu ? "B.Fab" : "F.Fab")}\") (hide yes) (effects (font (size 1 1))))");
            if (fp.Description.Length > 0) sb.AppendLine($"    (property \"Description\" {Quote(fp.Description)} (at 0 0) (layer \"{(fp.Layer == PcbLayer.BCu ? "B.Fab" : "F.Fab")}\") (hide yes) (effects (font (size 1 1))))");

            foreach (var (role, value, destination, offset) in new[]
            {
                ("reference", fp.Reference, fp.ReferenceLayer, -2f),
                ("value", fp.Value, fp.Layer == PcbLayer.BCu ? PcbLayer.BFab : PcbLayer.FFab, 2f)
            })
            {
                var field = fp.Texts.FirstOrDefault(text => text.FootprintField == role) ??
                    new PcbText { At = fp.At + new PcbPoint(0, offset), Layer = destination, Mirrored = fp.Layer == PcbLayer.BCu };
                string name = role == "reference" ? "Reference" : "Value";
                var node = ParseDocument($"(property {Quote(name)} {Quote(value)} (uuid {Quote(field.Uuid)}))");
                UpdateText(node, field, fp.At, force: true);
                node.RawAtoms[1] = Quote(value);
                sb.Append("    ").AppendLine(node.Serialize());
            }

            // ── Property: Footprint
            sb.AppendLine($"    (property \"Footprint\" \"{EscStr(fp.LibId)}\"");
            sb.AppendLine($"      (at 0 5 0)");
            sb.AppendLine($"      (layer \"{(layer == "F.Cu" ? "F.Fab" : "B.Fab")}\")");
            sb.AppendLine($"      (hide yes)");
            sb.AppendLine($"      (uuid \"{Guid.NewGuid():D}\")");
            sb.AppendLine($"      (effects (font (size 1 1) (thickness 0.15)))");
            sb.AppendLine($"    )");

            // ── 그래픽
            foreach (var item in fp.Graphics)
            {
                switch (item)
                {
                    case PcbGraphicLine l when omittedEdge != null && IsCollapsedEdge(l, fp.At):
                        omittedEdge();
                        break;
                    case PcbGraphicLine l:
                        sb.AppendLine($"    (fp_line");
                        sb.AppendLine($"      (start {F(l.Start.X - fp.At.X)} {F(l.Start.Y - fp.At.Y)})");
                        sb.AppendLine($"      (end {F(l.End.X - fp.At.X)} {F(l.End.Y - fp.At.Y)})");
                        sb.AppendLine($"      (stroke (width {F(l.Width)}) (type default))");
                        sb.AppendLine($"      (layer \"{LayerName(l.Layer)}\")");
                        sb.AppendLine($"      (uuid \"{l.Uuid}\")");
                        sb.AppendLine($"    )");
                        break;
                    case PcbGraphicCircle c:
                        sb.AppendLine($"    (fp_circle");
                        sb.AppendLine($"      (center {F(c.Center.X - fp.At.X)} {F(c.Center.Y - fp.At.Y)})");
                        sb.AppendLine($"      (end {F(c.Center.X - fp.At.X + c.Radius)} {F(c.Center.Y - fp.At.Y)})");
                        sb.AppendLine($"      (stroke (width {F(c.Width)}) (type default))");
                        sb.AppendLine($"      (fill {(c.Filled ? "solid" : "none")})");
                        sb.AppendLine($"      (layer \"{LayerName(c.Layer)}\")");
                        sb.AppendLine($"      (uuid \"{c.Uuid}\")");
                        sb.AppendLine($"    )");
                        break;
                }
            }

            foreach (var text in fp.Texts.Where(text => text.FootprintField == null))
            {
                var node = ParseDocument($"(fp_text user {Quote(text.Text)} (uuid {Quote(text.Uuid)}))");
                UpdateText(node, text, fp.At, force: true);
                sb.Append("    ").AppendLine(node.Serialize());
            }

            foreach (var pad in fp.Pads)
            {
                var node = ParseDocument($"(pad {Quote(pad.Number)} {PadTypeName(pad)} {PadShapeName(pad)} (uuid {Quote(pad.Uuid)}))");
                UpdatePad(node, pad, fp.Layer, netMap);
                sb.Append("    ").AppendLine(node.Serialize());
            }

            sb.AppendLine("  )");
        }

        private static string BuildPadLayers(PcbPad p, PcbLayer fpLayer)
        {
            return p.Type switch
            {
                PadType.SMD  => fpLayer == PcbLayer.FCu
                    ? "\"F.Cu\" \"F.Paste\" \"F.Mask\""
                    : "\"B.Cu\" \"B.Paste\" \"B.Mask\"",
                PadType.NPTH => "\"*.Cu\" \"*.Mask\"",
                _            => "\"*.Cu\" \"*.Mask\""    // Thru-hole
            };
        }

        // ── 넷 맵 (문자열 → 1 based index)
        private static Dictionary<string, int> BuildNetMap(PcbBoard board)
        {
            var nets = PcbRatsnest.Names(board).Order(StringComparer.Ordinal);

            var map = new Dictionary<string, int>();
            int idx = 1;
            foreach (var n in nets) map[n] = idx++;
            return map;
        }

        // ══════════════════════════════════════════════════════════
        // Load
        // ══════════════════════════════════════════════════════════
        internal static string RotateGraphicPath(string native, Func<PcbPoint, PcbPoint> rotate)
        {
            var root = ParseDocument(native);
            foreach (var node in root.Children.Where(node => node.Name is "start" or "mid" or "end")
                         .Concat(root.Child("pts")?.Children.Where(node => node.Name == "xy") ?? []))
            {
                var point = rotate(node.PtVal());
                node.RawAtoms[0] = F(point.X);
                node.RawAtoms[1] = F(point.Y);
            }
            return root.Serialize();
        }

        internal static PcbBoard ReadClipboardBoard(string native)
        {
            var document = ParseDocument(native);
            void Renew(SNode node)
            {
                if (node.Name is "uuid" or "tstamp" && node.RawAtoms.Count > 0)
                    node.RawAtoms[0] = Quote(Guid.NewGuid().ToString("D"));
                foreach (var child in node.Children) Renew(child);
            }
            Renew(document);
            return Deserialize(document.Serialize());
        }

        public static PcbBoard Load(string path)
        {
            var board = Deserialize(File.ReadAllText(path));
            PcbTrackRules.ReadProject(board, path);
            return board;
        }

        internal static PcbBoard Deserialize(string text)
        {
            var root = ParseDocument(text);
            if (root.Name != "kicad_pcb")
                throw new InvalidDataException("KiCad PCB 파일이 아닙니다.");
            return BuildBoard(root);
        }

        public static PcbFootprint LoadFootprint(string path)
        {
            var root = ParseDocument(File.ReadAllText(path));
            if (root.Name is not ("footprint" or "module") || string.IsNullOrWhiteSpace(root.StrAt(0)))
                throw new InvalidDataException("KiCad 풋프린트 파일이 아닙니다.");

            string folder = Path.GetFileName(Path.GetDirectoryName(Path.GetFullPath(path))) ?? "Imported";
            string library = folder.EndsWith(".pretty", StringComparison.OrdinalIgnoreCase) ? folder[..^7] : folder;
            NormalizeZoneFills(root, root.Child("version")?.F(0) ?? 0);
            UpgradeLegacyGraphicArcs(root);
            var footprint = ReadFootprint(root, new Dictionary<int, string>(), fromLibrary: true);
            footprint.LibId = $"{library}:{Path.GetFileNameWithoutExtension(path)}";
            return footprint;
        }

        internal static SNode ParseDocument(string text)
        {
            var tokens = Tokenize(text);
            int position = 0;
            var root = ParseNode(tokens, ref position);
            if (position != tokens.Count) throw new InvalidDataException("S-expression 끝에 추가 데이터가 있습니다.");
            return root;
        }

        private static string LayerAlias(PcbBoard board, PcbLayer layer) =>
            board.UserLayerNames.TryGetValue(layer, out var alias) && alias.Length != 0 ? " " + Quote(alias) : "";

        private static readonly string DefaultSetup = CreateDefaultSetup();

        private static string CreateDefaultSetup()
        {
            var sb = new StringBuilder("(setup ");
            sb.AppendLine("    (allow_soldermask_bridges_in_footprints no)");
            sb.AppendLine("    (pcbplotparams");
            sb.AppendLine("      (layerselection 0x00010fc_ffffffff)");
            sb.AppendLine("      (plot_on_all_layers_selection 0x0000000_00000000)");
            sb.AppendLine("      (disableapertmacros no)");
            sb.AppendLine("      (usegerberextensions no)");
            sb.AppendLine("      (usegerberattributes yes)");
            sb.AppendLine("      (usegerberadvancedattributes yes)");
            sb.AppendLine("      (creategerberjobfile yes)");
            sb.AppendLine("      (dashed_line_dash_ratio 12.000000)");
            sb.AppendLine("      (dashed_line_gap_ratio 3.000000)");
            sb.AppendLine("      (svgprecision 4)");
            sb.AppendLine("      (plotframeref no)");
            sb.AppendLine("      (viasonmask no)");
            sb.AppendLine("      (mode 1)");
            sb.AppendLine("      (useauxorigin no)");
            sb.AppendLine("      (hpglpennumber 1)");
            sb.AppendLine("      (hpglpenspeed 20)");
            sb.AppendLine("      (hpglpendiameter 15.000000)");
            sb.AppendLine("      (dxfpolygonmode yes)");
            sb.AppendLine("      (dxfimperialunits yes)");
            sb.AppendLine("      (dxfusepcbnewfont yes)");
            sb.AppendLine("      (psnegative no)");
            sb.AppendLine("      (psa4output no)");
            sb.AppendLine("      (plotreference yes)");
            sb.AppendLine("      (plotvalue yes)");
            sb.AppendLine("      (plotinvisibletext no)");
            sb.AppendLine("      (sketchpadsonfab no)");
            sb.AppendLine("      (subtractmaskfromsilk no)");
            sb.AppendLine("      (outputformat 1)");
            sb.AppendLine("      (mirror no)");
            sb.AppendLine("      (drillshape 0)");
            sb.AppendLine("      (scaleselection 1)");
            sb.AppendLine("      (outputdirectory \"Gerber/\")");
            sb.AppendLine("    )");
            sb.AppendLine("  )");

            return sb.ToString();
        }

        internal static string DefaultBoardSetup => DefaultSetup;

        internal static string ValidateNativeSetup(string content)
        {
            var node = ParseDocument(content);
            if (node.Name != "setup") throw new InvalidDataException("(setup …) 블록이 필요합니다.");
            return node.Serialize();
        }

        internal static (string Finish, bool Castellated, bool EdgePlating, bool Dielectric) ReadBoardFinish(string? source)
        {
            var stack = ParseDocument(source ?? DefaultSetup).Child("stackup");
            return (stack?.Child("copper_finish")?.StrAt(0) ?? "",
                stack?.Child("castellated_pads")?.StrAt(0) == "yes",
                stack?.Child("edge_plating")?.StrAt(0) == "yes",
                stack?.Child("dielectric_constraints")?.StrAt(0) == "yes");
        }

        internal static string WriteBoardFinish(string? source, string finish, bool castellated, bool edgePlating, bool dielectric)
        {
            var setup = ParseDocument(source ?? DefaultSetup);
            var stack = setup.Child("stackup") ?? new SNode { Name = "stackup" };
            if (!setup.Children.Contains(stack)) setup.Children.Add(stack);
            if (finish.Length == 0) stack.Children.RemoveAll(item => item.Name == "copper_finish");
            else stack.Replace("copper_finish", Quote(finish));
            stack.Replace("castellated_pads", YesNo(castellated));
            stack.Replace("edge_plating", YesNo(edgePlating));
            stack.Replace("dielectric_constraints", YesNo(dielectric));
            return setup.Serialize();
        }

        internal static (float Dash, float Gap) DashRatios(string? source)
        {
            var plot = ParseDocument(source ?? DefaultSetup).Child("pcbplotparams");
            return (plot?.Child("dashed_line_dash_ratio")?.F(0) ?? 12, plot?.Child("dashed_line_gap_ratio")?.F(0) ?? 3);
        }

        internal static string WriteDashRatios(string? source, float dash, float gap)
        {
            var setup = ParseDocument(source ?? DefaultSetup);
            var plot = setup.Child("pcbplotparams") ?? new SNode { Name = "pcbplotparams" };
            if (!setup.Children.Contains(plot)) setup.Children.Add(plot);
            plot.Replace("dashed_line_dash_ratio", F(dash));
            plot.Replace("dashed_line_gap_ratio", F(gap));
            return setup.Serialize();
        }

        internal static string SetupSection(string? setup, string name) =>
            ParseDocument(setup ?? DefaultSetup).Child(name)?.Serialize() ?? "";

        internal static string ReplaceSetupSection(string? setup, string name, string expression)
        {
            var root = ParseDocument(setup ?? DefaultSetup);
            var replacement = expression.Trim().Length == 0 ? null : ParseDocument(expression);
            if (replacement != null && replacement.Name != name)
                throw new InvalidDataException($"({name} …) 형식이 필요합니다.");
            root.Children.RemoveAll(entry => entry.Name == name);
            if (replacement != null) root.Children.Add(replacement);
            return root.Serialize();
        }

        internal static string? ValidateEmbedded(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            var section = ParseDocument(text);
            if (section.Name != "embedded_files") throw new InvalidDataException("(embedded_files …) 블록이 필요합니다.");
            return section.Serialize();
        }

        internal static void ValidateRulesSyntax(string rules) => ParseDocument("(rules " + rules + ")");

        private static PcbFootprint ReadFootprint(SNode node, Dictionary<int, string> nets, bool fromLibrary)
        {
            // Keep the native pad list aligned with the editable model.
            node.Children.RemoveAll(child => child.Name == "pad" && !HasValidPadSize(child));
            var at = node.Child("at");
            var fp = new PcbFootprint
            {
                Uuid = fromLibrary ? Guid.NewGuid().ToString("D") :
                    node.Child("uuid")?.StrAt(0) ?? node.Child("tstamp")?.StrAt(0) ?? Guid.NewGuid().ToString("D"),
                LibId = node.StrAt(0),
                NativeDefinition = node.Serialize(),
                Locked = IsLocked(node),
                Clearance = node.Child("clearance")?.F(0),
                ComponentType = node.Child("attr")?.Atoms.FirstOrDefault(atom => atom is "smd" or "through_hole") ?? "",
                BoardOnly = node.Child("attr")?.Atoms.Contains("board_only") == true,
                ExcludePosition = node.Child("attr")?.Atoms.Contains("exclude_from_pos_files") == true,
                ExcludeBom = node.Child("attr")?.Atoms.Contains("exclude_from_bom") == true,
                DoNotPopulate = node.Child("attr")?.Atoms.Contains("dnp") == true,
                MaskMargin = node.Child("solder_mask_margin")?.F(0),
                PasteMargin = node.Child("solder_paste_margin")?.F(0),
                PasteRatio = node.Child("solder_paste_margin_ratio")?.F(0),
                SchematicPath = fromLibrary ? null : node.Child("path")?.StrAt(0),
                SchematicSheetFile = fromLibrary ? null : node.Child("sheetfile")?.StrAt(0),
                SchematicSheetName = fromLibrary ? null : node.Child("sheetname")?.StrAt(0),
                At = fromLibrary ? default : at?.PtVal() ?? default,
                Angle = fromLibrary ? 0 : at?.F(2) ?? 0,
                Layer = ParseLayer(node.Child("layer")?.StrAt(0) ?? "F.Cu"),
                Reference = "REF**",
                Value = node.StrAt(0)
            };
            int textIndex = -1;
            foreach (var child in node.Children)
            {
                if (child.Name is "property" or "fp_text") textIndex++;
                switch (child.Name)
                {
                    case "property":
                        ParseFpProperty(child, fp, textIndex);
                        break;
                    case "pad":
                        fp.Pads.Add(ParsePad(child, nets));
                        break;
                    case "fp_line":
                        fp.Graphics.Add(ParseFpLine(child, fp.At));
                        break;
                    case "fp_circle":
                        if (ReadCircle(child, fp.At) is { } footprintCircle) fp.Graphics.Add(footprintCircle);
                        break;
                    case "fp_rect":
                        var start = child.Child("start")?.PtVal() ?? default;
                        var end = child.Child("end")?.PtVal() ?? default;
                        AddPreviewPolygon(fp, child, [start, new(end.X, start.Y), end, new(start.X, end.Y)], true);
                        break;
                    case "fp_poly":
                        var points = child.Child("pts")?.Children.Where(c => c.Name == "xy").Select(c => c.PtVal()).ToArray();
                        if (points != null) AddPreviewPolygon(fp, child, points, true);
                        break;
                    case "fp_arc":
                        AddPreviewPolygon(fp, child, ReadGraphicPath(child), false);
                        break;
                    case "fp_text":
                        var role = child.StrAt(0);
                        if (role == "reference" && fp.Reference == "REF**") fp.Reference = child.StrAt(1);
                        if (role == "value" && fp.Value == node.StrAt(0)) fp.Value = child.StrAt(1);
                        if (role is "reference" or "value" && !fp.Texts.Any(text => text.FootprintField == role))
                        {
                            var text = ParseFpText(child, fp.At);
                            text.FootprintField = role;
                            text.NativeTextIndex = textIndex;
                            fp.Texts.Add(text);
                        }
                        else if (role == "user" && !child.StrAt(1).Contains("${"))
                            fp.Texts.Add(ParseFpText(child, fp.At, textIndex));
                        break;
                }
            }
            return fp;
        }

        private static bool HasValidPadSize(SNode pad) => pad.Child("size") is { } size &&
            size.F(0) >= .0000005f && size.F(1) >= .0000005f &&
            float.IsFinite(size.F(0)) && float.IsFinite(size.F(1));

        private static void NormalizeZoneFills(SNode parent, float version)
        {
            foreach (var child in parent.Children)
            {
                if (child.Name is "footprint" or "module") NormalizeZoneFills(child, version);
                if (child.Name != "zone") continue;
                string? thickness = child.Child("filled_areas_thickness")?.StrAt(0);
                bool legacy = child.Child("fill_segments") != null || thickness == "yes" ||
                    thickness == null && version < 20250210;
                if (legacy) child.Children.RemoveAll(node => node.Name is "filled_polygon" or "fill_segments");
                child.Replace("filled_areas_thickness", "no");
            }
        }

        private static void UpgradeLegacyGraphicArcs(SNode parent)
        {
            foreach (var child in parent.Children)
            {
                if (child.Name is "footprint" or "module") UpgradeLegacyGraphicArcs(child);
                if (child.Name is not ("gr_arc" or "fp_arc") || child.Child("mid") != null ||
                    child.Child("start") is not { } center || child.Child("end") is not { } start ||
                    child.Child("angle") is not { } angle) continue;
                var origin = center.PtVal();
                var initial = start.PtVal();
                var sweep = angle.F(0);
                if (!float.IsFinite(sweep)) continue;
                child.Children.RemoveAll(node => node.Name is "start" or "end" or "angle");
                if (Math.Abs(sweep) >= 360)
                {
                    child.Name = child.Name == "gr_arc" ? "gr_circle" : "fp_circle";
                    center.Name = "center";
                    child.Children.InsertRange(0, [center, start]);
                    continue;
                }
                var delta = initial - origin;
                start.Name = "start";
                child.Children.InsertRange(0, [start, Point("mid", sweep / 2), Point("end", sweep)]);

                SNode Point(string name, float degrees)
                {
                    var (sin, cos) = Math.SinCos(degrees * Math.PI / 180);
                    var point = new SNode { Name = name };
                    point.RawAtoms.AddRange([
                        (origin.X + delta.X * cos - delta.Y * sin).ToString("F6", System.Globalization.CultureInfo.InvariantCulture),
                        (origin.Y + delta.X * sin + delta.Y * cos).ToString("F6", System.Globalization.CultureInfo.InvariantCulture)
                    ]);
                    return point;
                }
            }
        }

        private static void AddPreviewPolygon(PcbFootprint fp, SNode source, PcbPoint[] points, bool closed)
        {
            if (points.Length < 2) return;
            var layer = ParseLayer(source.Child("layer")?.StrAt(0) ?? "F.SilkS");
            float width = source.Child("stroke")?.Child("width")?.F(0) ?? source.Child("width")?.F(0) ?? 0.1f;
            int segments = closed ? points.Length : points.Length - 1;
            for (int i = 0; i < segments; i++)
                fp.Graphics.Add(new PcbGraphicLine
                {
                    Start = fp.At + points[i],
                    End = fp.At + points[(i + 1) % points.Length],
                    Layer = layer,
                    Width = width
                });
        }

        internal static PcbGraphicPath CreateGraphicPath(string kind, PcbLayer layer, float width, IReadOnlyList<PcbPoint> points)
        {
            string Coord(string name, PcbPoint p) => $"({name} {F(p.X)} {F(p.Y)})";
            var coordinates = kind switch
            {
                "gr_rect" => Coord("start", points[0]) + " " + Coord("end", points[1]),
                "gr_arc" => Coord("start", points[0]) + " " + Coord("mid", points[1]) + " " + Coord("end", points[2]),
                _ => "(pts " + string.Join(" ", points.Select(point => Coord("xy", point))) + ")"
            };
            var uuid = Guid.NewGuid().ToString("D");
            var node = ParseDocument($"({kind} {coordinates} (stroke (width {F(width)}) (type default)) " +
                (kind is "gr_rect" or "gr_poly" ? "(fill none) " : "") +
                $"(layer {Quote(LayerName(layer))}) (uuid {Quote(uuid)}))");
            return new PcbGraphicPath { Uuid = uuid, Definition = node.Serialize(), Width = width,
                Vertices = ReadGraphicPath(node), Layer = layer };
        }

        internal static PcbPoint ReadPlacementOrigin(string? setup, string key) =>
            ParseDocument(setup ?? DefaultSetup).Child(key)?.PtVal() ?? default;

        internal static string SetPlacementOrigin(string? setup, string key, PcbPoint point)
        {
            var node = ParseDocument(setup ?? DefaultSetup);
            node.Replace(key, F(point.X), F(point.Y));
            return node.Serialize();
        }

        private static PcbPoint[] ReadGraphicPath(SNode source)
        {
            if (source.Name == "gr_rect")
            {
                var startPoint = source.Child("start")?.PtVal() ?? default;
                var endPoint = source.Child("end")?.PtVal() ?? default;
                return [startPoint, new(endPoint.X, startPoint.Y), endPoint,
                    new(startPoint.X, endPoint.Y), startPoint];
            }
            if (source.Name == "gr_poly")
            {
                var polygon = source.Child("pts")?.Children.Where(c => c.Name == "xy").Select(c => c.PtVal()).ToArray() ?? [];
                return polygon.Length > 1 ? [.. polygon, polygon[0]] : [];
            }
            if (source.Name == "gr_curve")
            {
                var points = source.Child("pts")?.Children.Where(c => c.Name == "xy").Select(c => c.PtVal()).ToArray();
                if (points is not { Length: 4 }) return [];
                var curve = new PcbPoint[65];
                for (int i = 0; i < curve.Length; i++)
                {
                    float t = i / (float)(curve.Length - 1), u = 1 - t;
                    float Blend(float a, float b, float c, float d) => u * u * u * a + 3 * u * u * t * b + 3 * u * t * t * c + t * t * t * d;
                    curve[i] = new(Blend(points[0].X, points[1].X, points[2].X, points[3].X),
                        Blend(points[0].Y, points[1].Y, points[2].Y, points[3].Y));
                }
                return curve;
            }
            if (source.Child("start") is not { } first || source.Child("mid") is not { } middle ||
                source.Child("end") is not { } last) return [];
            var a = first.PtVal();
            var b = middle.PtVal() - a;
            var c = last.PtVal() - a;
            float determinant = 2 * (b.X * c.Y - b.Y * c.X);
            if (Math.Abs(determinant) < 0.00001f)
                return [a, a + b, a + c];
            float bb = b.X * b.X + b.Y * b.Y, cc = c.X * c.X + c.Y * c.Y;
            var center = new PcbPoint((bb * c.Y - cc * b.Y) / determinant, (b.X * cc - c.X * bb) / determinant);
            float Angle(PcbPoint p) => MathF.Atan2(p.Y - center.Y, p.X - center.X);
            float turn = 2 * MathF.PI;
            float start = Angle(default);
            float sweep = (Angle(c) - start + turn) % turn;
            if ((Angle(b) - start + turn) % turn > sweep) sweep -= turn;
            float radius = center.DistanceTo(default);
            // Keep enough samples for copper-shape contact checks, including the exact three file anchors.
            float middleSweep = (Angle(b) - start + turn) % turn;
            if (sweep < 0) middleSweep -= turn;
            if (!float.IsFinite(radius) || radius <= 0) return [a, middle.PtVal(), last.PtVal()];
            double step = Math.Max(0.000001, 2 * Math.Acos(Math.Clamp(1 - 0.001 / radius, -1, 1)));
            var vertices = new List<PcbPoint> { a };
            AddArc(0, middleSweep, middle.PtVal());
            AddArc(middleSweep, sweep, last.PtVal());
            return vertices.ToArray();

            void AddArc(float from, float to, PcbPoint endpoint)
            {
                int count = (int)Math.Clamp(Math.Ceiling(Math.Abs(to - from) / step), 1, 256);
                for (int i = 1; i < count; i++)
                {
                    float angle = start + from + (to - from) * i / count;
                    vertices.Add(a + center + new PcbPoint(MathF.Cos(angle) * radius, MathF.Sin(angle) * radius));
                }
                vertices.Add(endpoint);
            }
        }

        private static void WriteNativeFootprint(StringBuilder output, PcbFootprint fp, Dictionary<string, int> netMap, Action? omittedEdge)
        {
            var root = ParseDocument(fp.NativeDefinition!);
            NormalizeLayerNames(root);
            if (omittedEdge != null)
                root.Children.RemoveAll(child =>
                {
                    if (child.Name != "fp_line" || child.Child("layer")?.StrAt(0) != "Edge.Cuts" ||
                        child.Child("start") is not { } start || child.Child("end") is not { } end ||
                        !SameNanometer(start, end, 0) || !SameNanometer(start, end, 1)) return false;
                    omittedEdge();
                    return true;
                });
            root.Name = "footprint";
            root.RawAtoms.Clear();
            root.RawAtoms.Add(Quote(fp.LibId));
            root.Children.RemoveAll(c => c.Name is "version" or "generator" or "generator_version");
            if (fp.RekeyNativeIds)
                root.Children.RemoveAll(c => c.Name is "path" or "sheetname" or "sheetfile");
            if (!string.IsNullOrEmpty(fp.SchematicPath)) root.Replace("path", Quote(fp.SchematicPath));
            if (!string.IsNullOrEmpty(fp.SchematicSheetFile)) root.Replace("sheetfile", Quote(fp.SchematicSheetFile));
            if (!string.IsNullOrEmpty(fp.SchematicSheetName)) root.Replace("sheetname", Quote(fp.SchematicSheetName));
            root.Replace("at", F(fp.At.X), F(fp.At.Y), F(fp.Angle));
            root.Replace("layer", Quote(LayerName(fp.Layer)));
            root.Replace("uuid", Quote(fp.Uuid));
            root.Children.RemoveAll(c => c.Name == "tstamp");

            UpdateFootprintMetadata(root, fp);
            var padNodes = root.Children.Where(c => c.Name == "pad").ToArray();
            for (int i = 0; i < padNodes.Length; i++)
            {
                var pad = fp.Pads[i];
                var node = padNodes[i];
                if (pad.PadEdited) UpdatePad(node, pad, fp.Layer, netMap);
                else
                {
                    if (node.Child("at") is { } at && Math.Abs(at.F(2) - pad.Angle) > 0.001f)
                        node.Replace("at", F(pad.At.X), F(pad.At.Y), F(pad.Angle));
                    UpdatePadNet(node, pad, netMap);
                }
            }

            var textNodes = root.Children.Where(child => child.Name is "property" or "fp_text").ToArray();
            foreach (var text in fp.Texts.Where(text => text.NativeTextIndex >= 0 && text.NativeTextIndex < textNodes.Length))
                UpdateText(textNodes[text.NativeTextIndex], text, fp.At, force: false);
            SetField("Reference", fp.Reference);
            SetField("Value", fp.Value);
            if (fp.Datasheet.Length > 0 || root.Children.Any(c => c.Name == "property" && c.StrAt(0) == "Datasheet"))
                SetField("Datasheet", fp.Datasheet);
            if (fp.Description.Length > 0 || root.Children.Any(c => c.Name == "property" && c.StrAt(0) == "Description"))
                SetField("Description", fp.Description);
            foreach (var child in root.Children)
                RewriteInstanceIds(child);
            output.Append("  ").AppendLine(root.Serialize());

            void SetField(string name, string value)
            {
                var field = root.Children.FirstOrDefault(c => c.Name == "property" && c.StrAt(0) == name)
                    ?? root.Children.FirstOrDefault(c => c.Name == "fp_text" &&
                        c.StrAt(0).Equals(name, StringComparison.OrdinalIgnoreCase));
                if (field != null && field.RawAtoms.Count >= 2)
                {
                    field.RawAtoms[1] = Quote(value);
                    return;
                }

                if (name is "Reference" or "Value" &&
                    fp.Texts.FirstOrDefault(text => text.FootprintField == name.ToLowerInvariant()) is { } generated)
                {
                    var node = ParseDocument($"(property {Quote(name)} {Quote(value)} (uuid {Quote(generated.Uuid)}))");
                    UpdateText(node, generated, fp.At, force: true);
                    node.RawAtoms[1] = Quote(value);
                    root.Children.Add(node);
                    return;
                }

                string side = fp.Layer == PcbLayer.BCu ? "B" : "F";
                string layer = name == "Reference" ? $"{side}.SilkS" : $"{side}.Fab";
                string offset = name == "Reference" ? "-2" : "2";
                root.Children.Add(ParseDocument($"(property {Quote(name)} {Quote(value)} " +
                    $"(at 0 {offset} 0) (layer {Quote(layer)}) {(name is "Datasheet" or "Description" ? "(hide yes)" : "")} (effects (font (size 1 1) (thickness 0.15))))"));
            }

            void RewriteInstanceIds(SNode node)
            {
                if ((node.Name is "uuid" or "tstamp" or "id") && node.RawAtoms.Count == 1 &&
                    Guid.TryParse(node.StrAt(0), out var id) && id.ToString("D") != fp.Uuid)
                    node.RawAtoms[0] = Quote(InstanceId(id));
                if (node.Name == "members")
                    for (int i = 0; i < node.RawAtoms.Count; i++)
                        if (Guid.TryParse(node.StrAt(i), out var member))
                            node.RawAtoms[i] = Quote(InstanceId(member));
                foreach (var child in node.Children) RewriteInstanceIds(child);
            }

            string InstanceId(Guid id)
            {
                if (!fp.RekeyNativeIds) return id.ToString("D");
                byte[] key = Encoding.UTF8.GetBytes(fp.Uuid + id.ToString("D"));
                var hash = System.Security.Cryptography.SHA256.HashData(key);
                return new Guid(hash.AsSpan(0, 16)).ToString("D");
            }
        }

        private static bool SameNanometer(SNode start, SNode end, int axis) =>
            decimal.TryParse(start.StrAt(axis), System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var a) &&
            decimal.TryParse(end.StrAt(axis), System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var b) &&
            Math.Round(a, 6, MidpointRounding.AwayFromZero) == Math.Round(b, 6, MidpointRounding.AwayFromZero);

        private static string WriteZone(PcbZone zone, Dictionary<string, int> nets)
        {
            var node = zone.NativeDefinition == null ? ParseDocument($"(zone (uuid {Quote(zone.Uuid)}))") :
                ParseDocument(zone.NativeDefinition);
            node.Replace("filled_areas_thickness", "no");
            var settings = zone.Settings;
            node.Replace("net", nets.GetValueOrDefault(zone.Net).ToString(System.Globalization.CultureInfo.InvariantCulture));
            node.Replace("net_name", Quote(zone.Net));
            node.Children.RemoveAll(child => child.Name is "layer" or "layers");
            if (zone.ZoneLayers.Length > 1)
                node.Replace("layers", zone.ZoneLayers.Select(layer => Quote(LayerName(layer))).ToArray());
            else node.Replace("layer", Quote(LayerName(zone.Layer)));
            if (zone.IsCopperZone)
            {
                SetLocked(node, zone.Locked);
                if (settings.Name.Length != 0 || node.Child("name") != null) node.Replace("name", Quote(settings.Name));
                node.Replace("hatch", settings.OutlineHatch, F(settings.OutlinePitch));
                node.Replace("min_thickness", F(zone.MinWidth));
                var connect = node.Child("connect_pads") ?? new SNode { Name = "connect_pads" };
                connect.RawAtoms.Clear();
                if (settings.PadConnection.Length > 0) connect.RawAtoms.Add(settings.PadConnection);
                connect.Replace("clearance", F(zone.Clearance));
                if (!node.Children.Contains(connect)) node.Children.Add(connect);
                var fill = node.Child("fill") ?? new SNode { Name = "fill" };
                if (!fill.RawAtoms.Contains("yes")) fill.RawAtoms.Insert(0, "yes");
                if (settings.Hatched) fill.Replace("mode", "hatched");
                else fill.Children.RemoveAll(child => child.Name == "mode");
                fill.Replace("thermal_gap", F(settings.ThermalGap));
                fill.Replace("thermal_bridge_width", F(settings.ThermalWidth));
                if (settings.Smoothing.Length > 0)
                {
                    fill.Replace("smoothing", settings.Smoothing);
                    fill.Replace("radius", F(settings.Radius));
                }
                else fill.Children.RemoveAll(child => child.Name is "smoothing" or "radius");
                fill.Replace("island_removal_mode", settings.IslandMode.ToString());
                fill.Replace("island_area_min", F(settings.IslandArea));
                if (settings.Hatched)
                {
                    fill.Replace("hatch_thickness", F(settings.HatchWidth));
                    fill.Replace("hatch_gap", F(settings.HatchGap));
                    fill.Replace("hatch_orientation", F(settings.HatchAngle));
                    fill.Replace("hatch_smoothing_level", settings.HatchSmoothing.ToString());
                    fill.Replace("hatch_smoothing_value", F(settings.HatchSmoothingValue));
                    fill.Replace("hatch_min_hole_area", F(settings.HatchMinHoleArea));
                }
                if (!node.Children.Contains(fill)) node.Children.Add(fill);
            }
            if (zone.IsRuleArea && node.Child("keepout") == null)
            {
                node.Replace("hatch", "edge", "0.5");
                node.Children.Add(ParseDocument("(keepout (tracks " +
                    (zone.TracksProhibited ? "not_allowed" : "allowed") + ") (vias " +
                    (zone.ViasProhibited ? "not_allowed" : "allowed") +
                    ") (pads allowed) (copperpour not_allowed) (footprints allowed))"));
            }
            if (zone.Polygon.Count >= 3)
            {
                var outline = node.Child("polygon");
                if (outline == null)
                {
                    outline = ParseDocument("(polygon (pts))");
                    node.Children.Add(outline);
                }
                if (outline.Child("pts") is { } points) SetPoints(points, zone.Polygon);
            }
            node.Children.RemoveAll(child => child.Name is "filled_polygon" or "fill_segments");
            foreach (var fill in zone.Fills)
            {
                var polygon = fill.Native == null ? ParseDocument("(filled_polygon (pts))") : ParseDocument(fill.Native);
                // KiCad expects the layer before the point list, which terminates the polygon.
                polygon.Children.RemoveAll(child => child.Name == "layer");
                var layer = new SNode { Name = "layer" };
                layer.RawAtoms.Add(Quote(LayerName(fill.Layer)));
                polygon.Children.Insert(0, layer);
                if (polygon.Child("pts") is { } points) SetPoints(points, fill.Points);
                node.Children.Add(polygon);
            }
            return node.Serialize();
        }

        private static CopperZoneSettings ReadZoneSettings(SNode zone)
        {
            var fill = zone.Child("fill");
            var hatch = zone.Child("hatch");
            return new CopperZoneSettings(
                Name: zone.Child("name")?.StrAt(0) ?? "",
                PadConnection: zone.Child("connect_pads")?.StrAt(0) switch { "full" => "yes", { } value => value, _ => "" },
                ThermalGap: fill?.Child("thermal_gap")?.F(0) ?? 0.2f,
                ThermalWidth: fill?.Child("thermal_bridge_width")?.F(0) ?? 0.3f,
                Smoothing: fill?.Child("smoothing")?.StrAt(0) ?? "",
                Radius: fill?.Child("radius")?.F(0) ?? 0,
                IslandMode: (int)(fill?.Child("island_removal_mode")?.F(0) ?? 0),
                IslandArea: fill?.Child("island_area_min")?.F(0) ?? 10,
                OutlineHatch: hatch?.StrAt(0) ?? "edge",
                OutlinePitch: hatch?.F(1) ?? 0.508f,
                Hatched: fill?.Child("mode")?.StrAt(0) == "hatched",
                HatchWidth: fill?.Child("hatch_thickness")?.F(0) ?? 0.5f,
                HatchGap: fill?.Child("hatch_gap")?.F(0) ?? 0.5f,
                HatchAngle: fill?.Child("hatch_orientation")?.F(0) ?? 0,
                HatchSmoothing: (int)(fill?.Child("hatch_smoothing_level")?.F(0) ?? 0),
                HatchSmoothingValue: fill?.Child("hatch_smoothing_value")?.F(0) ?? 0,
                HatchMinHoleArea: fill?.Child("hatch_min_hole_area")?.F(0) ?? 0.3f);
        }

        private static bool IsLocked(SNode node) =>
            node.RawAtoms.Contains("locked") || node.Child("locked") is { } locked && locked.StrAt(0) != "no";

        private static void SetLocked(SNode node, bool locked)
        {
            node.RawAtoms.RemoveAll(atom => atom == "locked");
            node.Children.RemoveAll(child => child.Name == "locked");
            if (locked) node.Replace("locked", "yes");
        }

        private static void SetOptional(SNode node, string field, float? value)
        {
            node.Children.RemoveAll(child => child.Name == field);
            if (value is { } number) node.Replace(field, F(number));
        }

        private static void UpdateFootprintMetadata(SNode node, PcbFootprint fp)
        {
            SetLocked(node, fp.Locked);
            SetOptional(node, "clearance", fp.Clearance);
            SetOptional(node, "solder_mask_margin", fp.MaskMargin);
            SetOptional(node, "solder_paste_margin", fp.PasteMargin);
            SetOptional(node, "solder_paste_margin_ratio", fp.PasteRatio);
            var flags = node.Child("attr")?.Atoms.Where(flag => flag is not ("smd" or "through_hole" or "board_only" or
                "exclude_from_pos_files" or "exclude_from_bom" or "dnp")).ToList() ?? [];
            if (fp.ComponentType.Length > 0) flags.Add(fp.ComponentType);
            if (fp.BoardOnly) flags.Add("board_only");
            if (fp.ExcludePosition) flags.Add("exclude_from_pos_files");
            if (fp.ExcludeBom) flags.Add("exclude_from_bom");
            if (fp.DoNotPopulate) flags.Add("dnp");
            node.Children.RemoveAll(child => child.Name == "attr");
            if (flags.Count > 0) node.Replace("attr", flags.ToArray());
        }

        private static string PadTypeName(PcbPad pad) => pad.Type switch
        { PadType.SMD => "smd", PadType.NPTH => "np_thru_hole", _ => "thru_hole" };
        private static string PadShapeName(PcbPad pad) => pad.Shape switch
        { PadShape.Round => "circle", PadShape.Oval => "oval", PadShape.RoundedRect => "roundrect", PadShape.Custom => "custom", _ => "rect" };

        private static void UpdatePad(SNode node, PcbPad pad, PcbLayer side, Dictionary<string, int> netMap)
        {
            node.RawAtoms[0] = Quote(pad.Number);
            if (node.StrAt(1) != "connect" || pad.Type != PadType.Thru) node.RawAtoms[1] = PadTypeName(pad);
            if (pad.ShapeEdited || string.IsNullOrEmpty(node.StrAt(2))) node.RawAtoms[2] = PadShapeName(pad);
            SetLocked(node, pad.Locked);
            node.Replace("at", F(pad.At.X), F(pad.At.Y), F(pad.Angle));
            node.Replace("size", F(pad.Size.Width), F(pad.Size.Height));
            node.Children.RemoveAll(child => child.Name == "drill");
            if (pad.Type != PadType.SMD && pad.Drill > 0)
            {
                float height = pad.DrillHeight > 0 ? pad.DrillHeight : pad.Drill;
                string diameter = height == pad.Drill ? F(pad.Drill) : $"oval {F(pad.Drill)} {F(height)}";
                var offset = pad.DrillOffset == default ? "" : $" (offset {F(pad.DrillOffset.X)} {F(pad.DrillOffset.Y)})";
                node.Children.Add(ParseDocument($"(drill {diameter}{offset})"));
            }
            node.Children.RemoveAll(child => child.Name == "layers");
            node.Children.Add(ParseDocument($"(layers {BuildPadLayers(pad, side)})"));
            UpdatePadNet(node, pad, netMap);
            SetOptional(node, "clearance", pad.Clearance);
            SetOptional(node, "solder_mask_margin", pad.MaskMargin);
            SetOptional(node, "solder_paste_margin", pad.PasteMargin);
            SetOptional(node, "solder_paste_margin_ratio", pad.PasteRatio);
            if (pad.ShapeEdited && pad.Shape != PadShape.Custom)
                node.Children.RemoveAll(child => child.Name is "options" or "primitives" or "rect_delta" or "chamfer" or "chamfer_ratio");
            if (pad.Shape == PadShape.RoundedRect) node.Replace("roundrect_rratio", F(pad.RoundRectRatio));
            else if (pad.ShapeEdited) node.Children.RemoveAll(child => child.Name == "roundrect_rratio");
        }

        private static void UpdatePadNet(SNode node, PcbPad pad, Dictionary<string, int> netMap)
        {
            node.Children.RemoveAll(child => child.Name == "net");
            if (pad.Type != PadType.NPTH && netMap.TryGetValue(pad.Net, out int index))
                node.Replace("net", index.ToString(System.Globalization.CultureInfo.InvariantCulture), Quote(pad.Net));
        }

        private static void UpdateText(SNode node, PcbText text, PcbPoint origin, bool force)
        {
            if (force || text.StyleEdited) node.RawAtoms[node.Name == "gr_text" ? 0 : 1] = Quote(text.Text);
            bool footprint = node.Name != "gr_text";
            var at = new List<string> { F(text.At.X - origin.X), F(text.At.Y - origin.Y), F(text.Angle) };
            if (footprint && !text.KeepUpright) at.Add("unlocked");
            node.Replace("at", at.ToArray());
            if (!force && !text.StyleEdited) return;
            node.Children.RemoveAll(child => child.Name == "unlocked");
            if (text.Knockout) node.Replace("layer", Quote(LayerName(text.Layer)), "knockout");
            else node.Replace("layer", Quote(LayerName(text.Layer)));
            SetLocked(node, text.Locked);
            node.RawAtoms.RemoveAll(atom => atom == "hide");
            node.Children.RemoveAll(child => child.Name is "hide" or "render_cache");
            if (text.Hidden) node.Replace("hide", "yes");
            var effects = node.Child("effects") ?? new SNode { Name = "effects" };
            if (!node.Children.Contains(effects)) node.Children.Add(effects);
            var font = effects.Child("font") ?? new SNode { Name = "font" };
            if (!effects.Children.Contains(font)) effects.Children.Add(font);
            font.Replace("size", F(text.TextWidth), F(text.Size));
            font.Replace("thickness", F(text.Thickness));
            font.RawAtoms.RemoveAll(atom => atom is "bold" or "italic");
            font.Children.RemoveAll(child => child.Name is "face" or "bold" or "italic");
            if (text.FontName.Length > 0) font.Replace("face", Quote(text.FontName));
            if (text.Bold) font.Replace("bold", "yes");
            if (text.Italic) font.Replace("italic", "yes");
            var alignment = new[] { text.Horizontal, text.Vertical, text.Mirrored ? "mirror" : "center" }
                .Where(value => value != "center").ToArray();
            effects.RawAtoms.RemoveAll(atom => atom == "hide");
            effects.Children.RemoveAll(child => child.Name is "justify" or "hide");
            if (alignment.Length > 0) effects.Replace("justify", alignment);
        }

        private static IEnumerable<PcbLayer> UsedUserLayers(PcbBoard board)
        {
            var layers = new HashSet<PcbLayer>(board.UserLayerNames.Keys);
            foreach (var item in board.AllItems())
                switch (item)
                {
                    case PcbGraphicLine line: layers.Add(line.Layer); break;
                    case PcbGraphicCircle circle: layers.Add(circle.Layer); break;
                    case PcbGraphicPath path: layers.Add(path.Layer); break;
                    case PcbText text: layers.Add(text.Layer); break;
                    case PcbZone zone: layers.Add(zone.Layer); layers.UnionWith(zone.ZoneLayers); break;
                    case PcbFootprint { NativeDefinition: { } native }:
                        layers.UnionWith(ParseDocument(native).Children
                            .Select(child => child.Child("layer"))
                            .OfType<SNode>().Select(layer => ParseLayer(layer.StrAt(0))));
                        break;
                }
            return layers.Where(PcbLayerInfo.IsUserLayer).Order();
        }

        private static void NormalizeLayerNames(SNode node, Dictionary<string, string>? aliases = null)
        {
            if (node.Name is "layer" or "layers")
                for (int index = 0; index < node.RawAtoms.Count; index++)
                {
                    string layer = node.StrAt(index);
                    if (aliases?.TryGetValue(layer, out var canonical) == true)
                        node.RawAtoms[index] = Quote(canonical);
                    else if (IsKnownLayer(layer))
                        node.RawAtoms[index] = Quote(PcbLayerInfo.Name(ParseLayer(layer)));
                }
            foreach (var child in node.Children) NormalizeLayerNames(child, aliases);
        }

        private static PcbBoard BuildBoard(SNode root)
        {
            // Earlier application releases wrote modern polygon fills under an older file version.
            float version = root.Child("generator")?.StrAt(0) == "KiCadDesigner"
                ? 20250210 : root.Child("version")?.F(0) ?? 0;
            NormalizeZoneFills(root, version);
            UpgradeLegacyGraphicArcs(root);
            var setup = root.Child("setup");
            var paper = root.Child("paper");
            var board = new PcbBoard
            {
                Paper = paper?.StrAt(0) ?? "A4",
                NativeSetup = setup?.Serialize(),
                Thickness = root.Child("general")?.Child("thickness")?.F(0) ?? 1.6f,
                EmbeddedFiles = root.Child("embedded_files")?.Serialize(),
                Portrait = paper?.Atoms.Contains("portrait") == true,
                CustomPaperSize = paper?.StrAt(0) == "User" && paper.F(1) > 0 && paper.F(2) > 0 ? new SizeF(paper.F(1), paper.F(2)) : null,
                FrontViasTented = ReadTenting(setup, "front") ?? true,
                BackViasTented = ReadTenting(setup, "back") ?? true,
                MaskMargin = setup?.Child("pad_to_mask_clearance")?.F(0) ?? 0,
                PasteMargin = setup?.Child("pad_to_paste_clearance")?.F(0) ?? 0,
                PasteRatio = setup?.Child("pad_to_paste_clearance_ratio")?.F(0) ?? 0,
                InnerLayerCount = root.Child("layers")?.Children.Count(layer =>
                    layer.StrAt(0).StartsWith("In", StringComparison.Ordinal) &&
                    layer.StrAt(0).EndsWith(".Cu", StringComparison.Ordinal)) ?? 0
            };
            var aliases = new Dictionary<string, string>(StringComparer.Ordinal);
            if (root.Child("layers") is { } declared)
                foreach (var entry in declared.Children)
                {
                    string canonical = entry.StrAt(0), alias = entry.StrAt(2);
                    var layer = ParseLayer(canonical);
                    if (PcbLayerInfo.IsUserLayer(layer) || PcbLayerInfo.IsCopper(layer) && alias.Length != 0)
                        board.UserLayerNames[layer] = alias;
                    if (PcbLayerInfo.IsCopper(layer) && entry.StrAt(1) is "signal" or "power" or "mixed" or "jumper")
                        board.CopperLayerTypes[layer] = entry.StrAt(1);
                    if (alias.Length > 0 && alias != canonical && !IsKnownLayer(alias))
                        aliases.TryAdd(alias, PcbLayerInfo.Name(layer));
                }
            foreach (var child in root.Children.Where(node => node.Name != "layers"))
                NormalizeLayerNames(child, aliases);

            // net index → name
            var netById = new Dictionary<int, string> { [0] = "" };

            foreach (var child in root.Children)
            {
                switch (child.Name)
                {
                    case "net":
                        if (child.Atoms.Count >= 2 &&
                            int.TryParse(child.Atoms[0], out int nid))
                            netById[nid] = child.Atoms[1];
                        break;

                    case "arc":
                    case "segment":
                    {
                        var maskLayers = child.Child("layers")?.Atoms;
                        var track = new PcbTrack
                        {
                            MaskOpening = maskLayers?.Any(layer => layer is "F.Mask" or "B.Mask") == true,
                            MaskExpansion = child.Child("solder_mask_margin")?.F(0),
                            Layer = ParseLayer(maskLayers?.FirstOrDefault(name => name.EndsWith(".Cu")) ?? "F.Cu"),
                            Uuid = child.Child("uuid")?.StrAt(0) ?? Guid.NewGuid().ToString("D"),
                            Locked = child.Child("locked") is { } locked && locked.StrAt(0) != "no" ||
                                child.Atoms.Contains("locked")
                        };
                        foreach (var c in child.Children)
                        {
                            if (c.Name == "start")  track.Start = c.PtVal();
                            if (c.Name == "end")    track.End   = c.PtVal();
                            if (c.Name == "width")  track.Width = c.F(0);
                            if (c.Name == "layer")  track.Layer = ParseLayer(c.StrAt(0));
                            if (c.Name == "net")    track.Net   = ResolveNet(c, netById);
                        }
                        if (child.Child("mid") is { } mid)
                        {
                            track.Mid = mid.PtVal();
                            track.ArcVertices = ReadGraphicPath(child);
                        }
                        board.Tracks.Add(track);
                        break;
                    }
                    case "via":
                    {
                        var via = new PcbVia
                        {
                            NativeDefinition = child.Serialize(),
                            Uuid = child.Child("uuid")?.StrAt(0) ?? Guid.NewGuid().ToString("D"),
                            ViaKind = child.Atoms.FirstOrDefault(atom => atom is "blind" or "micro") ?? "",
                            Locked = IsLocked(child),
                            FrontTented = ReadTenting(child, "front"),
                            BackTented = ReadTenting(child, "back"),
                            HoleTreatment = ReadViaHoleTreatment(child)
                        };
                        foreach (var c in child.Children)
                        {
                            if (c.Name == "at")    via.At    = c.PtVal();
                            if (c.Name == "size")  via.Size  = c.F(0);
                            if (c.Name == "drill") via.Drill = c.F(0);
                            if (c.Name == "net")   via.Net   = ResolveNet(c, netById);
                            if (c.Name == "layers" && c.Atoms.Count >= 2)
                            {
                                via.LayerFrom = ParseLayer(c.Atoms[0]);
                                via.LayerTo   = ParseLayer(c.Atoms[1]);
                            }
                        }
                        board.Vias.Add(via);
                        break;
                    }
                    case "gr_line":
                    {
                        var line = new PcbGraphicLine();
                        foreach (var c in child.Children)
                        {
                            if (c.Name == "start")  line.Start = c.PtVal();
                            if (c.Name == "end")    line.End   = c.PtVal();
                            if (c.Name == "layer")  line.Layer = ParseLayer(c.StrAt(0));
                            if (c.Name == "stroke")
                                foreach (var sc in c.Children)
                                    if (sc.Name == "width") line.Width = sc.F(0);
                            if (c.Name == "width")  line.Width = c.F(0); // 호환
                        }
                        board.GLines.Add(line);
                        break;
                    }
                    case "gr_circle":
                        if (ReadCircle(child, default) is { } boardCircle) board.GCircles.Add(boardCircle);
                        break;
                    case "gr_rect":
                    case "gr_poly":
                    case "gr_arc":
                    case "gr_curve":
                    {
                        var points = ReadGraphicPath(child);
                        if (points.Length >= 2)
                            board.Add(new PcbGraphicPath
                            {
                                Uuid = child.Child("uuid")?.StrAt(0) ?? Guid.NewGuid().ToString("D"),
                                Vertices = points, Definition = child.Serialize(),
                                Layer = ParseLayer(child.Child("layer")?.StrAt(0) ?? "F.SilkS"),
                                Width = child.Child("stroke")?.Child("width")?.F(0) ?? child.Child("width")?.F(0) ?? 0.15f,
                                Filled = child.Child("fill")?.StrAt(0) is "solid" or "yes"
                            });
                        break;
                    }
                    case "gr_text":
                    {
                        var txt = new PcbText { Text = child.StrAt(0), NativeDefinition = child.Serialize(),
                            Uuid = child.Child("uuid")?.StrAt(0) ?? Guid.NewGuid().ToString("D") };  // 첫 Atom이 텍스트
                        foreach (var c in child.Children)
                        {
                            if (c.Name == "at")
                            {
                                txt.At = c.PtVal();
                                if (c.Atoms.Count > 2) txt.Angle = c.F(2);
                            }
                            if (c.Name == "layer") txt.Layer = ParseLayer(c.StrAt(0));
                        }
                        ApplyPcbTextEffects(child, txt);
                        board.Texts.Add(txt);
                        break;
                    }
                    case "footprint":
                    case "module":
                    {
                        board.Footprints.Add(ReadFootprint(child, netById, fromLibrary: false));
                        break;
                    }
                    case "zone":
                    {
                        var zone = new PcbZone
                        {
                            NativeDefinition = child.Serialize(),
                            Uuid = child.Child("uuid")?.StrAt(0) ?? Guid.NewGuid().ToString("D"),
                            Net = child.Child("net_name")?.StrAt(0) ??
                                (child.Child("net") is { } net ? ResolveNet(net, netById) : ""),
                            Locked = IsLocked(child),
                            Settings = ReadZoneSettings(child),
                            IsRuleArea = child.Child("keepout") != null,
                            TracksProhibited = child.Child("keepout")?.Child("tracks")?.StrAt(0) == "not_allowed",
                            ViasProhibited = child.Child("keepout")?.Child("vias")?.StrAt(0) == "not_allowed",
                            Clearance = child.Child("connect_pads")?.Child("clearance")?.F(0) ?? 0.2f,
                            MinWidth = child.Child("min_thickness")?.F(0) ?? 0.25f,
                            ZoneLayers = child.Child("layers")?.Atoms.SelectMany(name => name switch
                            {
                                "*.Cu" => board.CopperStack(),
                                "F&B.Cu" => new[] { PcbLayer.FCu, PcbLayer.BCu },
                                _ => new[] { ParseLayer(name) }
                            }).Distinct().ToArray() ?? []
                        };
                        zone.Layer = child.Child("layer") is { } layer ? ParseLayer(layer.StrAt(0)) :
                            zone.ZoneLayers.FirstOrDefault();
                        if (child.Child("polygon")?.Child("pts") is { } outline)
                            zone.Polygon.AddRange(outline.Children.Where(point => point.Name == "xy").Select(point => point.PtVal()));
                        foreach (var fill in child.Children.Where(item => item.Name == "filled_polygon"))
                            if (fill.Child("pts") is { } points)
                                zone.Fills.Add(new PcbZoneFill(fill.Child("layer") is { } fillLayer ?
                                    ParseLayer(fillLayer.StrAt(0)) : zone.Layer,
                                    points.Children.Where(point => point.Name == "xy").Select(point => point.PtVal()).ToArray(), fill.Serialize()));
                        zone.Filled = zone.Fills.Any(fill => fill.Points.Length >= 3);
                        zone.NeedsRefill = zone.IsCopperZone && !zone.Filled;
                        board.Zones.Add(zone);
                        break;
                    }
                }
            }
            board.DeclaredNets.UnionWith(netById.Values.Where(net => net.Length > 0));
            return board;
        }

        // ── Property 파싱 (footprint 내부)
        private static void ParseFpProperty(SNode c, PcbFootprint fp, int textIndex)
        {
            if (c.Atoms.Count < 2) return;
            string key = c.Atoms[0], val = c.Atoms[1];
            if (key == "Reference") fp.Reference = val;
            else if (key == "Value") fp.Value = val;
            else if (key == "Datasheet") fp.Datasheet = val;
            else if (key == "Description") fp.Description = val;
            if (c.Child("at") == null || key == "Footprint") return;
            var text = ParseFpText(c, fp.At, textIndex);
            text.FootprintField = key is "Reference" or "Value" ? key.ToLowerInvariant() : null;
            if (text.FootprintField != null) fp.Texts.RemoveAll(item => item.FootprintField == text.FootprintField);
            fp.Texts.Add(text);
        }

        private static PcbPad ParsePad(SNode n, Dictionary<int, string> netById)
        {
            var pad = new PcbPad
            {
                Drill = 0,
                Locked = IsLocked(n),
                Clearance = n.Child("clearance")?.F(0),
                MaskMargin = n.Child("solder_mask_margin")?.F(0),
                PasteMargin = n.Child("solder_paste_margin")?.F(0),
                PasteRatio = n.Child("solder_paste_margin_ratio")?.F(0),
                Number = n.StrAt(0),
                Type   = n.StrAt(1) switch { "smd" => PadType.SMD, "np_thru_hole" => PadType.NPTH, _ => PadType.Thru },
                Shape  = n.StrAt(2) switch { "circle" => PadShape.Round, "oval" => PadShape.Oval, "roundrect" => PadShape.RoundedRect, "custom" => PadShape.Custom, _ => PadShape.Rect }
            };
            foreach (var c in n.Children)
            {
                if (c.Name == "at") { pad.At = c.PtVal(); pad.Angle = c.F(2); }
                if (c.Name == "size")  pad.Size  = new SizeF(c.F(0), c.F(1));
                if (c.Name == "drill")
                {
                    bool oval = c.StrAt(0) == "oval";
                    pad.Drill = c.F(oval ? 1 : 0);
                    pad.DrillHeight = oval ? c.F(2) : pad.Drill;
                    pad.DrillOffset = c.Child("offset")?.PtVal() ?? default;
                }
                if (c.Name == "layers") pad.Layers = c.Atoms.ToArray();
                if (c.Name == "roundrect_rratio") pad.RoundRectRatio = c.F(0);
                if (c.Name == "net")   pad.Net   = ResolveNet(c, netById);
            }
            return pad;
        }

        private static PcbGraphicLine ParseFpLine(SNode c, PcbPoint origin)
        {
            var l = new PcbGraphicLine { Layer = PcbLayer.FCrtYd };
            foreach (var ch in c.Children)
            {
                if (ch.Name == "start")  l.Start = new PcbPoint(ch.F(0) + origin.X, ch.F(1) + origin.Y);
                if (ch.Name == "end")    l.End   = new PcbPoint(ch.F(0) + origin.X, ch.F(1) + origin.Y);
                if (ch.Name == "layer")  l.Layer = ParseLayer(ch.StrAt(0));
                if (ch.Name == "stroke")
                    foreach (var sc in ch.Children)
                        if (sc.Name == "width") l.Width = sc.F(0);
                if (ch.Name == "width") l.Width = ch.F(0);
            }
            return l;
        }

        private static PcbGraphicCircle? ReadCircle(SNode node, PcbPoint origin)
        {
            if (node.Child("center") is not { } centerNode) return null;
            var center = centerNode.PtVal();
            float radius = node.Child("end") is { } endNode ? center.DistanceTo(endNode.PtVal()) :
                node.Child("radius")?.F(0) ?? 0;
            if (!float.IsFinite(radius) || radius <= 0) return null;

            return new PcbGraphicCircle
            {
                Center = origin + center,
                Radius = radius,
                Layer = ParseLayer(node.Child("layer")?.StrAt(0) ?? "F.SilkS"),
                Filled = node.Child("fill")?.StrAt(0) is "solid" or "yes",
                Width = node.Child("stroke")?.Child("width")?.F(0) ?? node.Child("width")?.F(0) ?? 0.1f
            };
        }

        private static PcbText ParseFpText(SNode c, PcbPoint origin, int nativeIndex = -1)
        {
            string text = c.Atoms.Count > 1 ? c.Atoms[1] : (c.Atoms.Count > 0 ? c.Atoms[0] : "");
            var t = new PcbText { Text = text, Layer = PcbLayer.FSilkS, NativeTextIndex = nativeIndex, KeepUpright = true };
            foreach (var ch in c.Children)
            {
                if (ch.Name == "at")
                {
                    t.At = new PcbPoint(ch.F(0) + origin.X, ch.F(1) + origin.Y);
                    if (ch.Atoms.Count > 2) t.Angle = ch.F(2);
                }
                if (ch.Name == "layer") t.Layer = ParseLayer(ch.StrAt(0));
            }
            ApplyPcbTextEffects(c, t);
            return t;
        }

        private static void ApplyPcbTextEffects(SNode node, PcbText text)
        {
            var effects = node.Child("effects");
            var font = effects?.Child("font");
            var size = font?.Child("size");
            if (size?.F(1) is > 0 and var height) text.Size = height;
            text.TextWidth = size?.F(0) is > 0 and var width ? width : text.Size;
            text.Thickness = font?.Child("thickness")?.F(0) ?? 0.15f;
            text.FontName = font?.Child("face")?.StrAt(0) ?? "";
            text.Bold = font?.Atoms.Contains("bold") == true || font?.Child("bold")?.StrAt(0) == "yes";
            text.Italic = font?.Atoms.Contains("italic") == true || font?.Child("italic")?.StrAt(0) == "yes";
            var justify = effects?.Child("justify")?.Atoms;
            if (justify != null || effects != null)
            {
                text.Horizontal = justify?.FirstOrDefault(token => token is "left" or "right") ?? "center";
                text.Vertical = justify?.FirstOrDefault(token => token is "top" or "bottom") ?? "center";
            }
            text.Locked = IsLocked(node);
            if (node.Child("unlocked") is { } unlocked) text.KeepUpright = unlocked.StrAt(0) == "no";
            else if (node.Child("at")?.Atoms.Contains("unlocked") == true) text.KeepUpright = false;
            text.Knockout = node.Child("layer")?.Atoms.Contains("knockout") == true ||
                node.Child("layer")?.Child("knockout") is { } knockout && knockout.StrAt(0) != "no";
            text.Mirrored = effects?.Child("justify")?.Atoms.Contains("mirror") == true;
            text.Hidden = node.Atoms.Contains("hide") ||
                (node.Child("hide") ?? node.Child("layer")?.Child("hide") ?? effects?.Child("hide")) is { } hide &&
                hide.StrAt(0) != "no";
        }

        // ── net 해석: 첫 Atom이 숫자면 index 조회, 아니면 문자열
        private static void SetPoints(SNode node, IEnumerable<PcbPoint> points)
        {
            node.Children.Clear();
            foreach (var point in points)
            {
                var xy = new SNode { Name = "xy" };
                xy.RawAtoms.AddRange([F(point.X), F(point.Y)]);
                node.Children.Add(xy);
            }
        }

        private static string ResolveNet(SNode c, Dictionary<int, string> netById)
        {
            if (c.Atoms.Count == 0) return "";
            if (!c.RawAtoms[0].StartsWith('"') && int.TryParse(c.StrAt(0), out int idx))
                return netById.GetValueOrDefault(idx, c.StrAt(1));
            return c.StrAt(0);
        }

        // ════════════════════════════════════════════════
        // S-expression 파서
        // ════════════════════════════════════════════════
        private static List<string> Tokenize(string text)
        {
            var tokens = new List<string>();
            int i = 0;
            while (i < text.Length)
            {
                char c = text[i];

                // 주석 무시
                if (c == ';') { while (i < text.Length && text[i] != '\n') i++; continue; }

                if (c == '(' || c == ')') { tokens.Add(c.ToString()); i++; continue; }

                if (c == '"')
                {
                    int start = i++;
                    while (i < text.Length && text[i] != '"')
                        i += text[i] == '\\' ? 2 : 1;
                    if (i >= text.Length) throw new InvalidDataException("닫히지 않은 문자열입니다.");
                    i++;
                    tokens.Add(text[start..i]);
                    continue;
                }

                if (char.IsWhiteSpace(c)) { i++; continue; }

                // 일반 토큰
                int k = i;
                while (k < text.Length && text[k] != '(' && text[k] != ')' &&
                       !char.IsWhiteSpace(text[k]) && text[k] != '"') k++;
                tokens.Add(text.Substring(i, k - i));
                i = k;
            }
            return tokens;
        }

        private static SNode ParseNode(List<string> tokens, ref int pos, int depth = 0)
        {
            if (depth > 128 || pos + 1 >= tokens.Count || tokens[pos++] != "(" ||
                tokens[pos] is "(" or ")")
                throw new InvalidDataException("S-expression 구문이 올바르지 않습니다.");

            var node = new SNode { Name = tokens[pos++] };
            while (pos < tokens.Count && tokens[pos] != ")")
            {
                if (tokens[pos] == "(") node.Children.Add(ParseNode(tokens, ref pos, depth + 1));
                else node.RawAtoms.Add(tokens[pos++]);
            }
            if (pos == tokens.Count) throw new InvalidDataException("닫히지 않은 목록입니다.");
            pos++;
            return node;
        }

        // ── 헬퍼
        private static string F(float v) =>
            v.ToString("F6", System.Globalization.CultureInfo.InvariantCulture);

        private static string YesNo(bool? value) => value switch { true => "yes", false => "no", _ => "none" };

        internal static ViaHoleTreatment ReadBoardViaHoleTreatment(string? setup) =>
            ReadViaHoleTreatment(ParseDocument(setup ?? DefaultSetup));

        private static ViaHoleTreatment ReadViaHoleTreatment(SNode owner)
        {
            bool? Flag(SNode? node) => node?.StrAt(0) switch { "yes" => true, "no" => false, _ => null };
            return new(Flag(owner.Child("filling")), Flag(owner.Child("capping")),
                Flag(owner.Child("plugging")?.Child("front")), Flag(owner.Child("plugging")?.Child("back")),
                Flag(owner.Child("covering")?.Child("front")), Flag(owner.Child("covering")?.Child("back")));
        }

        private static bool? ReadTenting(SNode? owner, string side) =>
            owner?.Child("tenting")?.Child(side)?.StrAt(0) switch { "yes" => true, "no" => false, _ => null };

        internal static string Quote(string value) => "\"" + EscStr(value) + "\"";
        private static string EscStr(string s) => s.Replace("\\", "\\\\").Replace("\"", "\\\"")
            .Replace("\n", "\\n").Replace("\r", "\\r").Replace("\t", "\\t");

        private static string Unquote(string atom)
        {
            if (!atom.StartsWith('"')) return atom;
            var value = new StringBuilder();
            for (int i = 1; i < atom.Length - 1; i++)
            {
                char c = atom[i];
                if (c == '\\' && i < atom.Length - 2)
                    c = atom[++i] switch { 'n' => '\n', 'r' => '\r', 't' => '\t', var escaped => escaped };
                value.Append(c);
            }
            return value.ToString();
        }
        private static string LayerName(PcbLayer l) => PcbLayerInfo.Name(l);

        internal static PcbLayer ParseLayer(string s) => s switch
        {
            "F.Cu"      => PcbLayer.FCu,
            "B.Cu"      => PcbLayer.BCu,
            "In1.Cu"    => PcbLayer.In1Cu,
            "In2.Cu"    => PcbLayer.In2Cu,
            "In3.Cu"    => PcbLayer.In3Cu,
            "In4.Cu"    => PcbLayer.In4Cu,
            "F.SilkS" or "F.Silkscreen" => PcbLayer.FSilkS,
            "B.SilkS" or "B.Silkscreen" => PcbLayer.BSilkS,
            "F.Paste"   => PcbLayer.FPaste,
            "B.Paste"   => PcbLayer.BPaste,
            "F.Adhes" or "F.Adhesive" => PcbLayer.FAdhes,
            "B.Adhes" or "B.Adhesive" => PcbLayer.BAdhes,
            "F.Mask"    => PcbLayer.FMask,
            "B.Mask"    => PcbLayer.BMask,
            "Edge.Cuts" => PcbLayer.EdgeCuts,
            "Dwgs.User" or "User.Drawings" => PcbLayer.Dwgs,
            "Cmts.User" or "User.Comments" => PcbLayer.Cmts,
            "Eco1.User" or "User.Eco1" => PcbLayer.ECO1,
            "Eco2.User" or "User.Eco2" => PcbLayer.ECO2,
            "Margin" => PcbLayer.Margin,
            "F.Fab"     => PcbLayer.FFab,
            "B.Fab"     => PcbLayer.BFab,
            "F.CrtYd" or "F.Courtyard" => PcbLayer.FCrtYd,
            "B.CrtYd" or "B.Courtyard" => PcbLayer.BCrtYd,
            _ when s.Length >= 6 && s.StartsWith("In", StringComparison.Ordinal) && s.EndsWith(".Cu", StringComparison.Ordinal) &&
                int.TryParse(s.AsSpan(2, s.Length - 5), out int inner) && inner is >= 5 and <= 30 => (PcbLayer)inner,
            _ when s.StartsWith("User.", StringComparison.Ordinal) &&
                int.TryParse(s.AsSpan(5), out int user) && user is >= 1 and <= 45 => (PcbLayer)(49 + user),
            _ => PcbLayer.Dwgs
        };

        internal static bool IsKnownLayer(string name) =>
            ParseLayer(name) != PcbLayer.Dwgs || name is "Dwgs.User" or "User.Drawings";

        internal class SNode
        {
            public string Name { get; set; } = "";
            public List<string> RawAtoms { get; } = new();
            public List<string> Atoms => RawAtoms.ConvertAll(Unquote);
            public List<SNode> Children { get; } = new();
            public SNode? Child(string name) => Children.Find(c => c.Name == name);
            public string StrAt(int i) => i >= 0 && i < RawAtoms.Count ? Unquote(RawAtoms[i]) : "";

            public void Replace(string name, params string[] rawAtoms)
            {
                Children.RemoveAll(child => child.Name == name);
                var child = new SNode { Name = name };
                child.RawAtoms.AddRange(rawAtoms);
                Children.Add(child);
            }

            public string Serialize()
            {
                var output = new StringBuilder();
                Write(output);
                return output.ToString();
            }

            private void Write(StringBuilder output)
            {
                output.Append('(').Append(Name);
                foreach (var atom in RawAtoms) output.Append(' ').Append(atom);
                foreach (var child in Children)
                {
                    output.Append(' ');
                    child.Write(output);
                }
                output.Append(')');
            }

            public float F(int i) => float.TryParse(StrAt(i), System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out float v) && float.IsFinite(v) ? v : 0f;

            public PcbPoint PtVal() => new(F(0), F(1));
        }
    }
}
