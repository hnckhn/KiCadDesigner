using System.Xml.Linq;
using KiCadDesigner.Schematic;

namespace KiCadDesigner.PCB;

internal sealed record SchematicUpdateResult(int Added, int Updated, IReadOnlyList<string> Issues);

internal static class SchematicBoardSync
{
    public static async Task<SchematicUpdateResult> UpdateAsync(SchSheet schematic, string? schematicPath,
        PcbBoard board, Func<string, SchSheet?> openSheet)
    {
        var workspace = Directory.CreateTempSubdirectory("GreenEncoNetlist-");
        try
        {
            string input = PrepareWorkspace(schematic, schematicPath, openSheet, workspace.FullName);

            string report = Path.Combine(workspace.FullName, "netlist.xml");
            await PcbManufacturing.RunAsync(["sch", "export", "netlist", "--format", "kicadxml", "--output", report, input]);
            var netlist = XDocument.Load(report);
            return Apply(netlist, board);
        }
        finally
        {
            try { workspace.Delete(recursive: true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    internal static string PrepareWorkspace(SchSheet schematic, string? schematicPath,
        Func<string, SchSheet?> openSheet, string workspace)
    {
        string rootName = schematicPath == null ? "schematic.kicad_sch" : Path.GetFileName(schematicPath);
        string input = Path.Combine(workspace, rootName);
        SchFileIo.Save(schematic, input);

        if (schematic.ChildSheets.Count > 0)
        {
            if (schematicPath == null)
                throw new InvalidDataException("계층 시트를 찾을 수 있도록 먼저 최상위 회로도를 저장하세요.");
            string projectRoot = Path.GetDirectoryName(Path.GetFullPath(schematicPath))!;
            var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Path.GetFullPath(schematicPath) };
            CopyChildren(schematic, projectRoot);

            void CopyChildren(SchSheet parent, string sourceDirectory)
            {
                foreach (string child in parent.ChildSheets)
                {
                    if (Path.IsPathRooted(child))
                        throw new InvalidDataException($"프로젝트 내 상대 경로의 하위 회로도가 필요합니다: {child}");
                    string source = Path.GetFullPath(Path.Combine(sourceDirectory, child));
                    string relative = Path.GetRelativePath(projectRoot, source);
                    if (relative == ".." || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                        || Path.IsPathRooted(relative))
                        throw new InvalidDataException($"프로젝트 폴더 밖의 하위 회로도는 불러올 수 없습니다: {child}");
                    if (!visited.Add(source)) continue;
                    string destination = Path.Combine(workspace, relative);
                    Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                    var edited = openSheet(source);
                    var sheet = edited ?? SchFileIo.Load(source);
                    if (edited != null) SchFileIo.Save(edited, destination);
                    else File.Copy(source, destination);
                    CopyChildren(sheet, Path.GetDirectoryName(source)!);
                }
            }
        }
        if (schematicPath != null && File.Exists(Path.ChangeExtension(schematicPath, ".kicad_pro")))
            File.Copy(Path.ChangeExtension(schematicPath, ".kicad_pro"), Path.ChangeExtension(input, ".kicad_pro"));
        return input;
    }

    internal static SchematicUpdateResult Apply(XDocument netlist, PcbBoard board)
    {
        var export = netlist.Root ?? throw new InvalidDataException("KiCad 넷리스트 내용이 비어 있습니다.");
        var issues = new List<string>();
        var netsByReference = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var net in export.Element("nets")?.Elements("net") ?? [])
        {
            string? name = (string?)net.Attribute("name");
            if (string.IsNullOrWhiteSpace(name) || name.StartsWith("unconnected-(", StringComparison.Ordinal)) continue;
            foreach (var node in net.Elements("node"))
            {
                string? reference = (string?)node.Attribute("ref");
                string? number = (string?)node.Attribute("pin");
                if (reference == null || number == null) continue;
                if (!netsByReference.TryGetValue(reference, out var pins))
                    netsByReference[reference] = pins = new Dictionary<string, string>();
                if (!pins.TryAdd(number, name) && pins[number] != name)
                    throw new InvalidDataException($"{reference} 핀 {number}에 서로 다른 넷이 지정되어 있습니다.");
            }
        }

        var oldFootprints = board.Footprints.ToArray();
        var existing = oldFootprints.ToLookup(fp => fp.Reference, StringComparer.OrdinalIgnoreCase);
        var links = oldFootprints.Where(fp => !string.IsNullOrEmpty(fp.SchematicPath))
            .ToLookup(fp => fp.SchematicPath!, StringComparer.OrdinalIgnoreCase);
        var staged = new List<(PcbFootprint Fp, string Reference, string? Link, string Value, Dictionary<string, string> Pins, bool New)>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var component in export.Element("components")?.Elements("comp") ?? [])
        {
            string reference = (string?)component.Attribute("ref") ?? "";
            if (reference.Length == 0 || reference.StartsWith('#') ||
                component.Elements("property").Any(p => (string?)p.Attribute("name") == "exclude_from_board"))
                continue;
            var matchingReference = existing[reference].ToArray();
            string? link = ComponentLink(component);
            var matchingLink = link == null ? Array.Empty<PcbFootprint>() : links[link].ToArray();
            if (!seen.Add(reference) || matchingReference.Length > 1 || matchingLink.Length > 1)
            {
                issues.Add($"{reference}: 참조 번호가 중복됩니다.");
                staged.RemoveAll(entry => entry.Reference.Equals(reference, StringComparison.OrdinalIgnoreCase));
                continue;
            }

            var fpByReference = matchingReference.SingleOrDefault();
            var fpByLink = matchingLink.SingleOrDefault();
            if (fpByReference != null && ((fpByLink != null && fpByReference != fpByLink) ||
                (fpByLink == null && link != null && !string.IsNullOrEmpty(fpByReference.SchematicPath))))
            {
                issues.Add($"{reference}: 회로도 연결 식별자가 기존 PCB 풋프린트와 충돌합니다.");
                continue;
            }
            var fp = fpByLink ?? fpByReference;
            bool isNew = fp == null;
            string id = component.Element("footprint")?.Value.Trim() ?? "";
            if (fp != null && id.Length > 0 && !string.Equals(fp.LibId, id, StringComparison.OrdinalIgnoreCase))
            {
                issues.Add($"{reference}: 보드의 풋프린트 {fp.LibId}와 회로도의 {id}가 다릅니다.");
                continue;
            }
            if (fp == null)
            {
                if (id.Length == 0)
                {
                    issues.Add($"{reference}: 회로도에 풋프린트를 지정하세요.");
                    continue;
                }
                fp = PcbFootprintLibrary.FindForSchematic(id);
                if (fp == null)
                {
                    issues.Add($"{reference}: 라이브러리에서 {id}를 찾을 수 없습니다.");
                    continue;
                }
                fp.Reference = reference;
            }

            var pins = netsByReference.GetValueOrDefault(reference) ?? new Dictionary<string, string>();
            var padNumbers = fp.Pads.Where(p => p.Type != PadType.NPTH).Select(p => p.Number).ToHashSet();
            var missing = pins.Keys.Where(pin => !padNumbers.Contains(pin)).ToArray();
            if (missing.Length > 0)
            {
                issues.Add($"{reference}: {fp.LibId}에 해당하는 패드가 없습니다 ({string.Join(", ", missing)}).");
                continue;
            }
            staged.Add((fp, reference, link, component.Element("value")?.Value ?? fp.Value, pins, isNew));
        }

        var padUpdates = staged.SelectMany(entry => entry.Fp.Pads.Where(p => p.Type != PadType.NPTH)
            .Select(p => (Pad: p, Net: entry.Pins.GetValueOrDefault(p.Number, "")))).ToDictionary(x => x.Pad, x => x.Net);
        var existingNets = oldFootprints.SelectMany(fp => fp.Pads).Where(p => p.Net.Length > 0).ToLookup(p => p.Net);
        var routedNets = board.Tracks.Select(t => t.Net).Concat(board.Vias.Select(v => v.Net))
            .Concat(board.Zones.Select(z => z.Net)).Where(n => n.Length > 0).ToHashSet();
        var renames = new Dictionary<string, string>();
        foreach (var old in existingNets)
        {
            var targets = old.Select(p => padUpdates.GetValueOrDefault(p, p.Net)).Distinct().ToArray();
            if (!routedNets.Contains(old.Key) || targets.All(n => n == old.Key)) continue;
            if (targets.Length == 1 && targets[0].Length > 0)
                renames[old.Key] = targets[0];
            else
                issues.Add($"{old.Key}: 넷이 분리되거나 제거되어 기존 배선과 존을 확인해야 합니다.");
        }

        int added = 0;
        var existingBounds = board.AllItems().Select(item => item.BoundingBox).ToArray();
        float startX = existingBounds.Length == 0 ? 20 : existingBounds.Max(b => b.Right) + 6;
        float startY = existingBounds.Length == 0 ? 20 : existingBounds.Min(b => b.Top);
        float x = startX, y = startY, rowHeight = 0;
        foreach (var entry in staged)
        {
            entry.Fp.Reference = entry.Reference;
            entry.Fp.SchematicPath = entry.Link ?? entry.Fp.SchematicPath;
            entry.Fp.Value = entry.Value;
            if (!entry.New) continue;
            var bounds = entry.Fp.BoundingBox;
            if (x > startX && x - startX + bounds.Width > 100)
            {
                x = startX;
                y += rowHeight + 5;
                rowHeight = 0;
            }
            entry.Fp.MoveTo(entry.Fp.At + new PcbPoint(x - bounds.Left, y - bounds.Top));
            x += bounds.Width + 5;
            rowHeight = Math.Max(rowHeight, bounds.Height);
            board.Add(entry.Fp);
            added++;
        }
        foreach (var (pad, net) in padUpdates) pad.Net = net;
        foreach (var track in board.Tracks) track.Net = renames.GetValueOrDefault(track.Net, track.Net);
        foreach (var via in board.Vias) via.Net = renames.GetValueOrDefault(via.Net, via.Net);
        foreach (var zone in board.Zones) zone.Net = renames.GetValueOrDefault(zone.Net, zone.Net);
        return new SchematicUpdateResult(added, staged.Count - added, issues);
    }

    private static string? ComponentLink(XElement component)
    {
        string? timestamps = component.Element("tstamps")?.Value;
        string? identifier = timestamps?.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        if (!Guid.TryParse(identifier, out var uuid)) return null;
        string sheet = ((string?)component.Element("sheetpath")?.Attribute("tstamps") ?? "/").Trim('/');
        return sheet.Length == 0 ? "/" + uuid.ToString("D") : $"/{sheet}/{uuid:D}";
    }
}

