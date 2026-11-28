using KiCadDesigner.Controls;
using KiCadDesigner.PCB;
using KiCadDesigner.Schematic;

namespace KiCadDesigner;

public partial class MainForm
{
    private void ReplaceBomFootprints(IReadOnlyList<PcbFootprint> parts)
    {
        using var chooser = new PcbFootprintChooser(_pcbCanvas.Board, _activeBoard.Path) { Text = $"풋프린트 교체 · 부품 {parts.Count}개" };
        if (chooser.ShowDialog(this) != DialogResult.OK || chooser.SelectedFootprint is not { } template) return;
        SettingsAction(() =>
        {
            int count = _pcbCanvas.ReplaceBomFootprints(parts, template);
            _bomView.SetBoard(_pcbCanvas.Board, DocumentName(_activeBoard));
            UpdateStatus($"풋프린트 {count}개 교체 · {template.LibId}");
        });
    }

    private void ShowBomFootprintsOnPcb(IReadOnlyList<PcbFootprint> picked)
    {
        var parts = picked.Where(_pcbCanvas.Board.Footprints.Contains).ToArray();
        if (parts.Length == 0) return;
        _editorTabs.SelectedIndex = 1;
        foreach (var kind in parts.Select(PcbCanvas.ObjectKind).OfType<PcbObjectKind>().Distinct())
            if (!_pcbCanvas.ObjectChecked(kind)) _pcbCanvas.SetObjectVisibility(kind, true);
        var layersToReveal = parts.Where(fp => !fp.IsVisible(_pcbCanvas.IsLayerVisible)).Select(fp => fp.Layer).Distinct().ToArray();
        if (layersToReveal.Length > 0 && parts.Select(fp => fp.Layer).Distinct().Skip(1).Any())
            _pcbCanvas.SetLayerDisplay(PcbLayerDisplay.Normal);
        foreach (var layer in layersToReveal) _pcbLayerPanel.RevealComponentLayer(layer);
        _pcbCanvas.FocusFootprints(parts, fitBoard: true);
        UpdateStatus($"BOM → PCB · 부품 {parts.Length}개 선택");
    }

    private void OpenPcbComponent(PcbFootprint footprint)
    {
        if (!_pcbCanvas.Board.Footprints.Contains(footprint)) return;
        if (_pcbPropertiesTool.Position == ToolPosition.Hidden) _pcbPropertiesTool.SetPosition(ToolPosition.Left);
        _pcbPropertiesTool.SetActive(true);
        if (PcbCanvas.ObjectKind(footprint) is { } kind && !_pcbCanvas.ObjectChecked(kind))
            _pcbCanvas.SetObjectVisibility(kind, true);
        if (!footprint.IsVisible(_pcbCanvas.IsLayerVisible))
            _pcbLayerPanel.RevealComponentLayer(footprint.Layer);
        _pcbCanvas.FocusFootprint(footprint);
        UpdateStatus($"부품 선택 · {footprint.Reference} · {footprint.LibId}");
    }

    private Func<PcbFootprint, string> BuildComponentLocations()
    {
        var locations = new List<(string? Path, string Title, SchComponent Symbol)>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var opened = Documents.Where(doc => !doc.IsPcb && doc.Path != null)
            .ToDictionary(doc => Path.GetFullPath(doc.Path!), doc => (SchSheet)doc.Model, StringComparer.OrdinalIgnoreCase);
        foreach (var doc in Documents.Where(doc => !doc.IsPcb))
        {
            var path = doc.Path == null ? null : Path.GetFullPath(doc.Path);
            Add((SchSheet)doc.Model, path, path == null ? null : Path.GetDirectoryName(path), DocumentName(doc));
        }
        var byId = locations.ToLookup(entry => entry.Symbol.Uuid, StringComparer.OrdinalIgnoreCase);
        var byRef = locations.ToLookup(entry => entry.Symbol.Reference, StringComparer.OrdinalIgnoreCase);
        return footprint =>
        {
            var matches = byId[footprint.SchematicPath?.TrimEnd('/').Split('/').Last() ?? ""].Take(2).ToArray();
            if (matches.Length != 1)
            {
                var filename = footprint.SchematicSheetFile;
                string name = PartName(footprint.LibId);
                var candidates = byRef[footprint.Reference].Where(entry => entry.Symbol.OnBoard &&
                    (name.Length > 0 && string.Equals(PartName(entry.Symbol.Footprint), name, StringComparison.OrdinalIgnoreCase) ||
                     !string.IsNullOrWhiteSpace(filename) && string.Equals(Path.GetFileName(entry.Path),
                         Path.GetFileName(filename), StringComparison.OrdinalIgnoreCase) ||
                     _activeBoard?.Path is { } boardPath && entry.Path is { } sheetPath &&
                         string.Equals(Path.ChangeExtension(boardPath, null), Path.ChangeExtension(sheetPath, null),
                             StringComparison.OrdinalIgnoreCase))).ToArray();
                if (candidates.Length == 1) matches = candidates;
            }
            if (matches is [var match]) return $"{match.Title} · {match.Symbol.At.X:0.##}, {match.Symbol.At.Y:0.##} mm";
            if (!string.IsNullOrWhiteSpace(footprint.SchematicSheetFile)) return footprint.SchematicSheetFile;
            return string.IsNullOrWhiteSpace(footprint.SchematicSheetName) ? "연결된 회로도 없음" : footprint.SchematicSheetName;
        };

        void Add(SchSheet sheet, string? path, string? root, string title)
        {
            if (path != null && !seen.Add(path)) return;
            locations.AddRange(sheet.Components.Select(symbol => (path, title, symbol)));
            if (path == null || root == null) return;
            foreach (var child in sheet.ChildSheets)
            {
                if (Path.IsPathRooted(child)) continue;
                try
                {
                    string file = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(path)!, child));
                    string relative = Path.GetRelativePath(root, file);
                    if (relative == ".." || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) ||
                        Path.IsPathRooted(relative) || seen.Contains(file)) continue;
                    var loaded = opened.GetValueOrDefault(file) ?? (File.Exists(file) ? SchFileIo.Load(file) : null);
                    if (loaded != null) Add(loaded, file, root, relative);
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException) { }
            }
        }

        static string PartName(string id) => id[(id.LastIndexOf(':') + 1)..];
    }
}
