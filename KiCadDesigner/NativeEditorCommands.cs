using KiCadDesigner.Controls;
using KiCadDesigner.PCB;
using KiCadDesigner.Schematic;

namespace KiCadDesigner;

public partial class MainForm
{
    private void OpenLibraryEditor(bool footprint, string? path = null, string? name = null)
    {
        int index = footprint ? FootprintTabIndex : SymbolTabIndex;
        var editor = _editorTabs.TabPages[index].Controls.OfType<LibraryEditor>().Single();
        string? project = (footprint ? _activeBoard.Path : _activeSheet.Path);
        editor.InitializeLibrary(project == null ? null : Path.GetDirectoryName(project));
        if (path != null && !editor.OpenLibraryItem(path, name)) return;
        _editorTabs.SelectedIndex = index;
        editor.Focus();
    }

    private void EditSelectedSchematicGraphics(bool fromLibrary)
    {
        if (_schCanvas.SelectedSymbol is { } symbol) SettingsAction(() => EditPlacedSymbol(symbol, fromLibrary));
        else if (fromLibrary) OpenLibraryEditor(false);
        else UpdateStatus("편집할 회로도 심볼을 선택하세요.");
    }

    private void EditSchematicSettings()
    {
        using var dialog = new ThemedDialog { Text = "회로도 설정", ClientSize = new Size(345, 126),
            StartPosition = FormStartPosition.CenterParent };
        var paper = new Button { Text = "용지 및 제목란 설정…", Dock = DockStyle.Top, Height = 36 };
        var grid = new Button { Text = "그리드 및 스냅 설정…", Dock = DockStyle.Top, Height = 36 };
        paper.Click += (_, _) => SetSchematicPage();
        grid.Click += (_, _) => EditCanvasGrid(false);
        dialog.Controls.Add(grid);
        dialog.Controls.Add(paper);
        dialog.ShowDialog(this);
    }

    private void CopySchematicDrawing()
    {
        var sheet = _schCanvas.Sheet;
        var size = sheet.PageSize;
        float scale = 1800 / Math.Max(size.Width, size.Height);
        using var bitmap = new Bitmap(Math.Max(1, (int)(size.Width * scale)), Math.Max(1, (int)(size.Height * scale)));
        using (var graphics = Graphics.FromImage(bitmap))
        {
            graphics.Clear(CanvasColors.Paper);
            graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            var view = new SchViewTransform { Scale = scale };
            foreach (var item in sheet.AllItems()) item.Draw(graphics, view);
        }
        Clipboard.SetImage(bitmap);
        UpdateStatus("회로도 이미지를 클립보드에 복사했습니다.");
    }

    private void ExportPlacedSymbolLibrary()
    {
        using var dialog = new SaveFileDialog { Filter = "KiCad 심볼 라이브러리 (*.kicad_sym)|*.kicad_sym" };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        SettingsAction(() =>
        {
            var definitions = _schCanvas.Sheet.Components.Select(item => item.Def).OfType<SchSymbolDef>()
                .DistinctBy(item => item.LibId).Select(item =>
                {
                    var node = PcbFileIo.ParseDocument(SchFileIo.EditorDefinition(item));
                    node.RawAtoms[0] = PcbFileIo.Quote(item.LibId.Replace(':', '_'));
                    foreach (var group in node.Children.Where(child => child.Name == "symbol" && child.RawAtoms.Count > 0))
                        group.RawAtoms[0] = PcbFileIo.Quote(node.StrAt(0) + System.Text.RegularExpressions.Regex.Match(group.StrAt(0), @"_\d+_\d+$").Value);
                    return node.Serialize();
                });
            File.WriteAllText(dialog.FileName, "(kicad_symbol_lib (version 20241209) (generator KiCadDesigner)\n"
                + string.Join("\n", definitions) + "\n)\n");
        });
    }

    private void EditLibraryFootprint()
    {
        if (_pcbCanvas.ToolbarFootprint is not { } footprint) { OpenLibraryEditor(true); return; }
        var parts = footprint.LibId.Split(':');
        if (parts.Length != 2 || parts.Any(part => part.Length == 0 || part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0))
        {
            OpenLibraryEditor(true);
            return;
        }
        string? project = _activeBoard.Path == null ? null : Path.GetDirectoryName(_activeBoard.Path);
        var path = new[] { project, PcbFootprintPickerPanel.InstalledFootprintDirectory() }
            .Where(folder => !string.IsNullOrEmpty(folder))
            .Select(folder => Path.Combine(folder!, parts[0] + ".pretty", parts[1] + ".kicad_mod")).FirstOrDefault(File.Exists);
        if (path != null) OpenLibraryEditor(true, path);
        else { OpenLibraryEditor(true); UpdateStatus($"라이브러리 파일을 찾을 수 없습니다. · {footprint.LibId}"); }
    }

    private void EditPlacedSymbol(SchComponent symbol, bool library)
    {
        if (library)
        {
            var location = FindSymbolSource(symbol.LibId);
            if (location != null) OpenLibraryEditor(false, location, symbol.LibId.Split(':').Last());
            else UpdateStatus($"라이브러리 파일을 찾을 수 없습니다. · {symbol.LibId}");
            return;
        }

        if (symbol.Def == null) return;
        var sheet = _schCanvas.Sheet;
        var items = sheet.Components.Where(item => ReferenceEquals(item, symbol) ||
            symbol.Def.UnitCount > 1 && !symbol.Reference.EndsWith('?') &&
            item.LibId == symbol.LibId && item.Reference == symbol.Reference).ToArray();
        string alias = symbol.LibId + "__" + symbol.Uuid.Replace("-", "");
        using var window = CreatePartEditor(false, $"회로도 심볼 편집 · {symbol.Reference}", out var editor);
        editor.OpenPlacedItem(SchFileIo.EditorDefinition(symbol.Def), data =>
        {
            var edits = items.Select(item => SchFileIo.ReadEditedDefinition(data, alias, item.Unit, item.BodyStyle)).ToArray();
            for (int i = 0; i < items.Length; i++) items[i].Def = edits[i];
            _schCanvas.NotifySymbolsChanged();
        });
        window.ShowDialog(this);
    }

    private void EditPlacedFootprint()
    {
        var selected = _pcbCanvas.ToolbarFootprint;
        if (selected == null)
        {
            if (PickBoardFootprint() is not { } picked) return;
            selected = picked;
        }

        var target = selected;
        using var window = CreatePartEditor(true, $"기판 풋프린트 편집 · {target.Reference}", out var editor);
        editor.OpenPlacedItem(PcbFileIo.EditorDefinition(target), data =>
        {
            var edited = PcbFileIo.ReadEditedFootprint(data);
            edited.LibId = target.LibId;
            _pcbCanvas.ReplaceBomFootprints([target], edited);
            target = _pcbCanvas.Board.Footprints.Single(fp => fp.Uuid == target.Uuid);
            _pcbCanvas.FocusFootprint(target);
        });
        window.ShowDialog(this);
    }

    private PcbFootprint? PickBoardFootprint()
    {
        var parts = _pcbCanvas.Board.Footprints.OrderBy(part => part.Reference, StringComparer.OrdinalIgnoreCase).ToArray();
        if (parts.Length == 0)
        {
            UpdateStatus("현재 기판에 풋프린트가 없습니다.");
            return null;
        }

        using var window = new ThemedDialog { Text = "기판 풋프린트 선택", ClientSize = new(505, 360),
            StartPosition = FormStartPosition.CenterParent };
        var list = new ListBox { Dock = DockStyle.Fill };
        list.Items.AddRange(parts.Select(part => $"{part.Reference} · {part.Value} · {part.LibId}").ToArray());
        list.SelectedIndex = 0;
        var choose = new Button { Text = "선택", Dock = DockStyle.Bottom, Height = 34, DialogResult = DialogResult.OK };
        list.DoubleClick += (_, _) => window.DialogResult = DialogResult.OK;
        window.Controls.Add(list);
        window.Controls.Add(choose);
        window.AcceptButton = choose;
        return window.ShowDialog(this) == DialogResult.OK && list.SelectedIndex >= 0 ? parts[list.SelectedIndex] : null;
    }

    private static Form CreatePartEditor(bool footprint, string title, out LibraryEditor editor)
    {
        var window = new ThemedDialog { Text = title, ClientSize = new(1060, 680), MinimumSize = new(750, 470),
            StartPosition = FormStartPosition.CenterParent, ShowInTaskbar = false };
        var control = editor = new LibraryEditor(footprint) { Dock = DockStyle.Fill };
        window.Controls.Add(editor);
        window.FormClosing += (_, e) => e.Cancel = !control.ConfirmLeave();
        return window;
    }

    private string? FindSymbolSource(string id)
    {
        string library = id.Split(':')[0];
        if (library.Length == 0 || library.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return null;
        string? folder = _activeSheet.Path == null ? null : Path.GetDirectoryName(_activeSheet.Path);
        return new[] { folder, SchSymbolPickerPanel.InstalledSymbolDirectory() }
            .Where(path => !string.IsNullOrWhiteSpace(path))
            .Select(path => Path.Combine(path!, library + ".kicad_sym"))
            .FirstOrDefault(File.Exists);
    }

    private static SchSymbolDef? LoadLibrarySymbol(string? path, SchComponent component)
    {
        var definition = path == null ? SchSymbolLibrary.Get(component.LibId, component.Unit) :
            SchFileIo.LoadSymLib(path).FirstOrDefault(item => item.LibId == component.LibId && item.Unit == component.Unit);
        return SchFileIo.ResolveSymbolVariant(definition, component.Unit, component.BodyStyle) ?? definition;
    }

    private void UpdateSchematicSymbols()
    {
        SettingsAction(() =>
        {
            var items = _schCanvas.SelectedSymbols.Count > 0 ? _schCanvas.SelectedSymbols : _schCanvas.Sheet.Components;
            var replacements = items.Select(item => (Item: item, Definition: LoadLibrarySymbol(FindSymbolSource(item.LibId), item)))
                .Where(entry => entry.Definition != null).ToArray();
            if (replacements.Length > 0 && MessageBox.Show(this, $"라이브러리에서 심볼 {replacements.Length}개를 업데이트할까요?",
                "심볼 업데이트", MessageBoxButtons.OKCancel) == DialogResult.OK)
            {
                foreach (var (item, definition) in replacements) item.Def = definition;
                _schCanvas.NotifySymbolsChanged();
            }
            UpdateStatus($"라이브러리에서 찾은 심볼 {replacements.Length}개");
        });
    }

    private void CompareSchematicSymbol()
    {
        if (_schCanvas.SelectedSymbol is not { Def: { } placed } symbol)
        {
            UpdateStatus("비교할 심볼을 하나 선택하세요.");
            return;
        }
        SettingsAction(() =>
        {
            if (LoadLibrarySymbol(FindSymbolSource(symbol.LibId), symbol) is not { } library)
            {
                UpdateStatus($"라이브러리에서 심볼을 찾을 수 없습니다. · {symbol.LibId}");
                return;
            }
            using var dialog = new ThemedDialog { Text = $"심볼 비교 · {symbol.Reference}", ClientSize = new(970, 565),
                StartPosition = FormStartPosition.CenterParent };
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 2, Padding = new Padding(8) };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            foreach (var (definition, caption, column) in new[] { (placed, "회로도 심볼", 0), (library, "라이브러리 심볼", 1) })
            {
                layout.Controls.Add(new Label { Text = caption, AutoSize = true }, column, 0);
                var preview = new MeasuredLibraryPreview(CanvasColors.Paper);
                preview.SetContent("", definition.GetDrawingBounds, (graphics, view) =>
                {
                    graphics.TranslateTransform(view.OffsetX, view.OffsetY);
                    graphics.ScaleTransform(view.Scale, view.Scale);
                    SchComponent.DrawSymbolDef(graphics, definition);
                });
                layout.Controls.Add(preview, column, 1);
            }
            dialog.Controls.Add(layout);
            dialog.ShowDialog(this);
        });
    }

    private void IncrementSchematicReferences()
    {
        var selected = _schCanvas.SelectedSymbols.Where(symbol => !symbol.Reference.StartsWith('#')).ToArray();
        using var dialog = new InputDialog("참조 번호 증분", "1");
        if (selected.Length == 0) { UpdateStatus("참조 번호를 바꿀 심볼을 선택하세요."); return; }
        if (dialog.ShowDialog(this) != DialogResult.OK || !int.TryParse(dialog.InputText, out int offset) || offset == 0) return;
        var existing = _schCanvas.Sheet.Components;
        var groups = selected.GroupBy(symbol => symbol.Reference, StringComparer.OrdinalIgnoreCase).ToArray();
        var mapping = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var group in groups)
        {
            var match = System.Text.RegularExpressions.Regex.Match(group.Key, @"^(.+?)(\d+)$");
            if (!match.Success || !int.TryParse(match.Groups[2].Value, out int number) || (long)number + offset is < 1 or > int.MaxValue)
            {
                MessageBox.Show(this, $"증분을 적용할 수 없는 참조 번호입니다. · {group.Key}", "참조 번호 증분");
                return;
            }
            mapping[group.Key] = match.Groups[1].Value + (number + offset);
        }
        if (mapping.Values.Distinct(StringComparer.OrdinalIgnoreCase).Count() != mapping.Count ||
            existing.Any(symbol => !mapping.ContainsKey(symbol.Reference) && mapping.ContainsValue(symbol.Reference)))
        {
            MessageBox.Show(this, "기존 참조 번호와 충돌합니다.", "참조 번호 증분");
            return;
        }
        foreach (var symbol in existing)
            if (mapping.TryGetValue(symbol.Reference, out string? replacement))
            {
                symbol.Reference = replacement;
                symbol.Instances = null;
            }
        _schCanvas.NotifySymbolsChanged();
    }

    private void ChangeSchematicSymbols()
    {
        var selection = _schCanvas.SelectedSymbols;
        if (selection.Count == 0) { UpdateStatus("변경할 심볼을 선택하세요."); return; }
        if (SchematicSymbolChooser.Choose(this, false, _schCanvas.Sheet) is not { } choice) return;
        foreach (var item in selection)
        {
            var variant = choice.Units.FirstOrDefault(unit => unit.Unit == item.Unit);
            if (variant == null && selection.Count > 1)
            {
                MessageBox.Show(this, "대체 심볼에 필요한 유닛이 없습니다.", "심볼 변경");
                return;
            }
        }
        foreach (var item in selection)
        {
            item.Def = choice.Units.FirstOrDefault(unit => unit.Unit == item.Unit) ?? choice.Symbol;
            item.LibId = choice.Symbol.LibId;
            item.Unit = item.Def.Unit;
            item.BodyStyle = 1;
            item.Footprint = choice.Footprint;
            item.PinFunctions.Clear();
        }
        _schCanvas.NotifySymbolsChanged();
    }

    private void ChangePcbFootprint()
    {
        var target = _pcbCanvas.ToolbarFootprint ?? PickBoardFootprint();
        if (target != null) ReplaceBomFootprints([target]);
    }

    private void UpdatePcbFootprints()
    {
        SettingsAction(() =>
        {
            IEnumerable<PcbFootprint> items = _pcbCanvas.ToolbarFootprint is { } picked ? [picked] : _pcbCanvas.Board.Footprints;
            var replacements = items.Select(item => (Item: item, Template: PcbFootprintLibrary.FindForSchematic(item.LibId)))
                .Where(entry => entry.Template != null).Select(entry => (entry.Item, entry.Template!)).ToArray();
            if (replacements.Length > 0 && MessageBox.Show(this, $"라이브러리에서 풋프린트 {replacements.Length}개를 업데이트할까요?",
                "풋프린트 업데이트", MessageBoxButtons.OKCancel) == DialogResult.OK)
                _pcbCanvas.ReplaceFootprints(replacements);
            UpdateStatus($"라이브러리에서 찾은 풋프린트 {replacements.Length}개");
        });
    }
}
