using System.Runtime.InteropServices;
using KiCadDesigner.Schematic;

namespace KiCadDesigner.Controls;

public partial class SchematicCanvas
{
    private const string SchematicClipboard = "GreenEnco.SchematicItems.v1";
    private bool _menuZoomArea;
    private SchItem[]? _pastedItems;
    private SchPoint _pastedOrigin;
    private SchPoint _pastedOffset;
    internal bool HasSelection => _selected.Count != 0;
    internal bool CanUndoEdit => DocumentHistory.For(Sheet).CanUndo;
    internal bool CanRedoEdit => DocumentHistory.For(Sheet).CanRedo;
    internal IReadOnlyList<SchComponent> SelectedSymbols => _selected.OfType<SchComponent>().ToArray();
    internal void ClearMenuSelection() { ClearSelection(); Invalidate(); }
    internal bool IsHidden(SchFilter filter) => _hiddenItems.Contains(filter);
    internal void DeleteFromMenu()
    {
        if (_selected.Count == 0)
        {
            Point cursor = PointToClient(Cursor.Position);
            if (ClientRectangle.Contains(cursor)) SelectAt(_vt.ToWorld(cursor), toggle: false);
        }
        DeleteSelected();
    }

    internal void ZoomFromMenu(bool zoomIn) => OnMouseWheel(this, new MouseEventArgs(MouseButtons.None, 0,
        ClientSize.Width / 2, ClientSize.Height / 2, zoomIn ? 120 : -120));

    internal void FitFromMenu(bool page, bool selection)
    {
        if (page) FitMenuBounds(new RectangleF(0, 0, PageW, PageH));
        else if (!selection) ZoomFit();
        else if (_selected.Count > 0) FitMenuBounds(_selected.Select(item => item.Bounds).Aggregate(RectangleF.Union));
    }

    internal void StartZoomArea()
    {
        SetTool(SchTool.Select);
        _menuZoomArea = true;
        Focus();
        StatusChanged?.Invoke(this, "확대할 영역을 드래그하세요.");
    }

    private void FitMenuBounds(RectangleF bounds)
    {
        _fitOnResize = false;
        bounds.Inflate(0.5f, 0.5f);
        (_vt.Scale, _vt.OffsetX, _vt.OffsetY) = CanvasSelection.Fit(ClientSize, bounds);
        Invalidate();
    }

    internal void FindFromMenu(string query)
    {
        if (string.IsNullOrWhiteSpace(query)) return;
        ClearSelection();
        foreach (var item in Sheet.AllItems().Where(CanSelectItem))
        {
            var text = item switch
            {
                SchComponent component => $"{component.Reference} {component.Value} {component.LibId} {component.Footprint}",
                SchLabel label => label.Text, SchDrawing drawing => drawing.Text, _ => null
            };
            if (text?.Contains(query, StringComparison.OrdinalIgnoreCase) != true) continue;
            item.Selected = true;
            _selected.Add(item);
        }
        if (_selected.Count != 0) FitFromMenu(false, true);
        SelectionChanged?.Invoke(this, EventArgs.Empty);
        StatusChanged?.Invoke(this, $"검색 결과 {_selected.Count}개 · {query}");
        Invalidate();
    }

    internal int ReplaceSchematicText(string search, string replacement)
    {
        if (string.IsNullOrEmpty(search)) return 0;
        int changed = 0;
        foreach (var item in Sheet.AllItems().Where(CanSelectItem))
        {
            string? current = item switch { SchDrawing drawing => drawing.Text, SchComponent symbol => symbol.Value, _ => null };
            if (current == null) continue;
            string next = current.Replace(search, replacement, StringComparison.OrdinalIgnoreCase);
            if (current == next) continue;
            if (item is SchDrawing drawingItem) { drawingItem.Text = next; drawingItem.TextEdited = true; }
            else if (item is SchComponent symbolItem) symbolItem.Value = next;
            changed++;
        }
        if (changed != 0) NotifySymbolsChanged();
        return changed;
    }

    internal void CopySelectionFromMenu(bool cut, bool asText = false)
    {
        if (_selected.Count == 0) return;
        var fragment = new SchSheet();
        foreach (var item in _selected.Where(CanSelectItem)) AddTo(fragment, item);
        if (!fragment.AllItems().Any()) return;
        try
        {
            var text = SchFileIo.Serialize(fragment);
            if (asText) Clipboard.SetText(text);
            else
            {
                var data = new DataObject(SchematicClipboard, text);
                data.SetText(text);
                Clipboard.SetDataObject(data, true);
                if (cut) DeleteSelected();
            }
        }
        catch (ExternalException error) { MessageBox.Show(this, error.Message, "클립보드"); }
    }

    internal void PasteSelectionFromMenu(bool originalPosition)
    {
        try
        {
            Clipboard.TryGetData<string>(SchematicClipboard, out var text);
            if (text == null && Clipboard.ContainsText())
            {
                var plain = Clipboard.GetText();
                if (plain.TrimStart().StartsWith("(kicad_sch", StringComparison.Ordinal)) text = plain;
            }
            if (text == null)
            {
                BeginPasteWires();
                return;
            }
            var pasted = SchFileIo.ReadClipboardFragment(text);
            var items = pasted.AllItems().ToArray();
            if (items.Length == 0) return;
            SetTool(SchTool.Select);
            if (originalPosition) CommitPastedItems(items, default);
            else
            {
                var bounds = items.Select(item => item.Bounds).Aggregate(RectangleF.Union);
                _pastedItems = items;
                _pastedOrigin = new(bounds.Left, bounds.Top);
                var mouse = PointToClient(Cursor.Position);
                UpdateSelectionPaste(ClientRectangle.Contains(mouse) ? mouse : new Point(Width / 2, Height / 2));
                StatusChanged?.Invoke(this, "붙여넣기 · 클릭으로 배치 · Esc로 취소");
                Invalidate();
            }
            Focus();
        }
        catch (Exception error) when (error is ExternalException or InvalidDataException or FormatException or ArgumentException)
        {
            MessageBox.Show(this, error.Message, "회로도 붙여넣기");
        }
    }

    private void UpdateSelectionPaste(Point mouse)
    {
        var point = SnapToGrid(_vt.ToWorld(mouse));
        _pastedOffset = new(point.X - _pastedOrigin.X, point.Y - _pastedOrigin.Y);
    }

    private void DrawSelectionPaste(Graphics graphics)
    {
        if (_pastedItems == null) return;
        var state = graphics.Save();
        graphics.TranslateTransform(_pastedOffset.X * _vt.Scale, _pastedOffset.Y * _vt.Scale);
        foreach (var item in _pastedItems) item.Draw(graphics, _vt);
        graphics.Restore(state);
    }

    private void CommitPastedItems(SchItem[] items, SchPoint offset)
    {
        _pastedItems = null;
        ClearSelection();
        foreach (var item in items)
        {
            switch (item)
            {
                case SchWire wire: wire.Start = Move(wire.Start); wire.End = Move(wire.End); break;
                case SchComponent component: component.At = Move(component.At); break;
                case SchLabel label:
                    label.At = Move(label.At);
                    foreach (var field in label.Fields.Values)
                        if (field.At is { } point) field.At = Move(point);
                    break;
                case SchDrawing drawing: drawing.Points = drawing.Points.Select(Move).ToArray(); break;
                case SchJunction junction: junction.At = Move(junction.At); break;
                case SchNoConnect marker: marker.At = Move(marker.At); break;
            }
            AddTo(Sheet, item);
            if (CanSelectItem(item)) { item.Selected = true; _selected.Add(item); }
        }
        NotifySymbolsChanged();
        SelectionChanged?.Invoke(this, EventArgs.Empty);
        SchPoint Move(SchPoint point) => new(point.X + offset.X, point.Y + offset.Y);
    }

    private static void AddTo(SchSheet sheet, SchItem item)
    {
        switch (item)
        {
            case SchWire wire: sheet.Wires.Add(wire); break;
            case SchComponent symbol: sheet.Components.Add(symbol); break;
            case SchLabel label: sheet.Labels.Add(label); break;
            case SchDrawing drawing: sheet.Drawings.Add(drawing); break;
            case SchJunction junction: sheet.Junctions.Add(junction); break;
            case SchNoConnect marker: sheet.NoConnects.Add(marker); break;
        }
    }
}
