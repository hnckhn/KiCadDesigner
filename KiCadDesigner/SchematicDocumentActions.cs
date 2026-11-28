using System.Drawing.Printing;
using System.Text.Json;
using KiCadDesigner.Controls;
using KiCadDesigner.PCB;
using KiCadDesigner.Schematic;

namespace KiCadDesigner;

public partial class MainForm
{
    private void ChooseSchematicSymbol(bool power)
    {
        if (SchematicSymbolChooser.Choose(this, power, _schCanvas.Sheet,
            id => _pcbCanvas.Board.Footprints.FirstOrDefault(fp => fp.LibId.Equals(id, StringComparison.OrdinalIgnoreCase)),
            _activeBoard.Path) is not { } choice) return;
        _schCanvas.StartPlaceSymbol(choice.Symbol, power, choice.Footprint, choice.AllUnits ? choice.Units : null, choice.Repeat);
        _schCanvas.Focus();
    }

    private void ShowSchematicLibrary()
    {
        ShowProjectTree();
        if (_schPicker.Parent is TabPage page && page.Parent is TabControl tabs) tabs.SelectedTab = page;
        _schPicker.Focus();
    }

    private async void SaveSchematicCopy()
    {
        using var dialog = new SaveFileDialog { Title = "회로도 사본 저장", Filter = "KiCad 회로도 (*.kicad_sch)|*.kicad_sch",
            FileName = Path.GetFileNameWithoutExtension(_activeSheet.Path ?? "Schematic") + "-copy.kicad_sch" };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        await DocumentFileAction("회로도 사본 저장", () =>
        {
            if (Documents.Any(item => string.Equals(item.Path, dialog.FileName, StringComparison.OrdinalIgnoreCase)))
                throw new IOException("프로젝트에 열린 파일과 다른 경로를 선택하세요.");
            return WriteDocumentFile(dialog.FileName, _schCanvas.Sheet, "회로도 사본 저장", backup: false);
        });
    }

    private async void ReopenSavedSchematic()
    {
        if (_activeSheet.Path is not { } path || !File.Exists(path)) return;
        if (_activeSheet.Dirty && MessageBox.Show(this, "저장한 회로도를 다시 열고 현재 변경을 버릴까요?",
            "회로도 되돌리기", MessageBoxButtons.YesNo) != DialogResult.Yes) return;
        await DocumentFileAction("회로도 되돌리기", () => ReadDocumentFile(path, false, "다시 읽기", model =>
        {
            _activeSheet.Model = model;
            _activeSheet.Dirty = false;
            ActivateDocument(_activeSheet);
            UpdateNode(_activeSheet);
            UpdateTitle();
        }));
    }

    private async void CloseSchematicDocument()
    {
        var document = _activeSheet;
        if (document.Dirty)
        {
            var result = MessageBox.Show(this, "회로도 변경 내용을 저장할까요?", "회로도 닫기", MessageBoxButtons.YesNoCancel);
            if (result == DialogResult.Cancel) return;
            if (result == DialogResult.Yes)
            {
                if (!await SaveDocumentAsync(document, false)) return;
            }
        }
        DetachProjectDocument(document);
    }

    private void SetSchematicPage()
    {
        var sheet = _schCanvas.Sheet;
        using var dialog = new ThemedDialog { Text = "페이지 설정", StartPosition = FormStartPosition.CenterParent,
            ClientSize = new Size(485, 290), ShowInTaskbar = false };
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(12), ColumnCount = 2 };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 100));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        var paper = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        paper.Items.AddRange(new object[] { "A0", "A1", "A2", "A3", "A4", "A5", "USLetter", "USLegal", "USLedger" });
        if (!paper.Items.Contains(sheet.Paper)) paper.Items.Add(sheet.Paper);
        paper.SelectedItem = sheet.Paper;
        var portrait = new CheckBox { Text = "세로 방향", Checked = sheet.Portrait };
        var title = new TextBox { Text = sheet.Title };
        var date = new TextBox { Text = sheet.Date };
        var revision = new TextBox { Text = sheet.Revision };
        var company = new TextBox { Text = sheet.Company };
        Add("용지", paper);
        Add("방향", portrait);
        Add("제목", title);
        Add("날짜", date);
        Add("리비전", revision);
        Add("회사", company);
        var ok = new Button { Text = "확인", DialogResult = DialogResult.OK };
        var cancel = new Button { Text = "취소", DialogResult = DialogResult.Cancel };
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 39, FlowDirection = FlowDirection.RightToLeft };
        buttons.Controls.AddRange([cancel, ok]);
        dialog.Controls.Add(layout);
        dialog.Controls.Add(buttons);
        dialog.AcceptButton = ok;
        dialog.CancelButton = cancel;
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        sheet.Paper = (string)paper.SelectedItem!;
        sheet.Portrait = portrait.Checked;
        (sheet.Title, sheet.Date, sheet.Revision, sheet.Company) = (title.Text, date.Text, revision.Text, company.Text);
        _schCanvas.NotifySymbolsChanged();
        _schCanvas.FitFromMenu(true, false);

        void Add(string caption, Control control)
        {
            int row = layout.RowCount++;
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 35));
            layout.Controls.Add(new Label { Text = caption, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft }, 0, row);
            control.Dock = DockStyle.Fill;
            layout.Controls.Add(control, 1, row);
        }
    }

    private void PrintSchematicSheet()
    {
        var sheet = _schCanvas.Sheet;
        using var document = new PrintDocument { DocumentName = DocumentName(_activeSheet) };
        document.DefaultPageSettings.Landscape = !sheet.Portrait;
        document.PrintPage += (_, page) =>
        {
            if (page.Graphics is not { } graphics) return;
            var size = sheet.PageSize;
            var bounds = page.MarginBounds;
            float scale = Math.Min(bounds.Width / size.Width, bounds.Height / size.Height);
            var view = new SchViewTransform { Scale = scale,
                OffsetX = bounds.Left + (bounds.Width - size.Width * scale) / 2,
                OffsetY = bounds.Top + (bounds.Height - size.Height * scale) / 2 };
            using var border = new Pen(Color.Black);
            graphics.DrawRectangle(border, view.OffsetX, view.OffsetY, size.Width * scale, size.Height * scale);
            foreach (var item in sheet.AllItems()) item.Draw(graphics, view);
            using var font = new Font("Segoe UI", 8);
            using var format = new StringFormat { Alignment = StringAlignment.Far };
            graphics.DrawString($"{sheet.Title}   {sheet.Company}   {sheet.Date}   {sheet.Revision}", font, Brushes.Black,
                new PointF(view.OffsetX + size.Width * scale - 5, view.OffsetY + size.Height * scale - 20), format);
        };
        using var dialog = new PrintDialog { Document = document, UseEXDialog = true };
        if (dialog.ShowDialog(this) == DialogResult.OK) ProjectFileAction("회로도 인쇄", document.Print);
    }

    private async void ExportSchematic(string kind, string extension, string filter, params string[] options)
    {
        using var dialog = new SaveFileDialog { Title = "회로도 내보내기", Filter = filter, DefaultExt = extension,
            FileName = Path.GetFileNameWithoutExtension(_activeSheet.Path ?? "Schematic") + "." + extension };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        var destination = dialog.FileName;
        await RunSchematicJob("회로도 내보내기", async input =>
        {
            var result = Path.Combine(Path.GetDirectoryName(input)!, "export." + extension);
            await PcbManufacturing.RunAsync(["sch", "export", kind, .. options, "--output", result, input]);
            File.Copy(result, destination, overwrite: true);
            return destination;
        }, output => UpdateStatus($"저장됨 · {output}"));
    }

    private async void RunSchematicErc()
    {
        await RunSchematicJob("전기 규칙 검사", async input =>
        {
            var report = Path.Combine(Path.GetDirectoryName(input)!, "erc.json");
            await PcbManufacturing.RunAsync(["sch", "erc", "--format", "json", "--output", report, input]);
            return await File.ReadAllTextAsync(report);
        }, json =>
        {
            using var document = JsonDocument.Parse(json);
            using var dialog = new ThemedDialog { Text = "전기 규칙 검사 (ERC)", StartPosition = FormStartPosition.CenterParent,
                ClientSize = new Size(760, 405), ShowInTaskbar = false };
            var list = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true };
            list.Columns.Add("심각도", 95);
            list.Columns.Add("시트", 120);
            list.Columns.Add("내용", 520);
            if (document.RootElement.TryGetProperty("sheets", out var sheets))
                foreach (var sheet in sheets.EnumerateArray())
                {
                    string name = sheet.TryGetProperty("path", out var path) ? path.GetString() ?? "" : "";
                    if (!sheet.TryGetProperty("violations", out var violations)) continue;
                    foreach (var entry in violations.EnumerateArray())
                    {
                        var item = new ListViewItem(entry.GetProperty("severity").GetString());
                        item.SubItems.Add(name);
                        item.SubItems.Add(entry.GetProperty("description").GetString());
                        list.Items.Add(item);
                    }
                }
            var summary = new Label { Text = $"ERC 검사 항목 {list.Items.Count}개", Dock = DockStyle.Top, Height = 32 };
            dialog.Controls.Add(list);
            dialog.Controls.Add(summary);
            dialog.ShowDialog(this);
        });
    }

    private async Task RunSchematicJob(string title, Func<string, Task<string>> execute, Action<string> completed)
    {
        var sheet = _schCanvas.Sheet;
        var path = _activeSheet.Path;
        var open = OpenSchematicModels();
        Enabled = false;
        UseWaitCursor = true;
        UpdateStatus($"{title} 실행 중…");
        try
        {
            string output = await Task.Run(async () =>
            {
                var workspace = Directory.CreateTempSubdirectory("GreenEncoSchematic-");
                try
                {
                    string input = SchematicBoardSync.PrepareWorkspace(sheet, path, key => open.GetValueOrDefault(key), workspace.FullName);
                    return await execute(input);
                }
                finally
                {
                    try { workspace.Delete(recursive: true); }
                    catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
                }
            });
            Enabled = true;
            UseWaitCursor = false;
            completed(output);
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException
            or System.ComponentModel.Win32Exception or JsonException or ArgumentException)
        {
            Enabled = true;
            UpdateStatus($"{title} 실패");
            MessageBox.Show(this, error.Message, title, MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally { Enabled = true; UseWaitCursor = false; }
    }

    private Dictionary<string, SchSheet> OpenSchematicModels() =>
        Documents.Where(doc => !doc.IsPcb && doc.Dirty && doc.Path != null)
            .ToDictionary(doc => Path.GetFullPath(doc.Path!), doc => (SchSheet)doc.Model, StringComparer.OrdinalIgnoreCase);

    private void OpenSchematicCopyInKiCad(string command)
    {
        using var dialog = new FolderBrowserDialog { Description = $"KiCad에서 {command} 작업에 사용할 회로도 복사본 위치" };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        ProjectFileAction(command, () =>
        {
            _ = PcbManufacturing.FindCli();
            string path = Path.Combine(dialog.SelectedPath, "Schematic-KiCad-" + Guid.NewGuid().ToString("N")[..8]);
            Directory.CreateDirectory(path);
            var open = OpenSchematicModels();
            var input = SchematicBoardSync.PrepareWorkspace(_schCanvas.Sheet, _activeSheet.Path, key => open.GetValueOrDefault(key), path);
            LaunchKiCad("eeschema.exe", input);
            UpdateStatus("KiCad에서 회로도 복사본을 열었습니다. 작업 후 저장한 복사본을 다시 열 수 있습니다.");
        });
    }

    private void FindSchematicText(bool replace)
    {
        using var find = new InputDialog(replace ? "바꿀 심볼 값 또는 일반 텍스트" : "참조, 심볼 값, 라벨 또는 텍스트 찾기");
        if (find.ShowDialog(this) != DialogResult.OK || string.IsNullOrWhiteSpace(find.InputText)) return;
        if (replace)
        {
            using var replacement = new InputDialog("새 텍스트");
            if (replacement.ShowDialog(this) != DialogResult.OK) return;
            int changed = _schCanvas.ReplaceSchematicText(find.InputText, replacement.InputText);
            UpdateStatus($"현재 시트의 심볼 값 및 텍스트 {changed}개 변경됨");
        }
        else _schCanvas.FindFromMenu(find.InputText.Trim());
        _schCanvas.Focus();
    }

    private void SelectNeighborSchematic(int offset)
    {
        var sheets = Documents.Where(doc => !doc.IsPcb).ToArray();
        int index = Array.IndexOf(sheets, _activeSheet) + offset;
        if (index >= 0 && index < sheets.Length) ActivateDocument(sheets[index]);
    }

    private void AssignSchematicFootprint()
    {
        var symbols = _schCanvas.SelectedSymbols.Where(symbol => symbol.OnBoard && !symbol.Reference.StartsWith('#')).ToArray();
        if (symbols.Length == 0)
        {
            ShowSchematicLibrary();
            UpdateStatus("풋프린트를 할당할 심볼을 회로도에서 선택하세요.");
            return;
        }
        using var dialog = new PcbFootprintChooser(_pcbCanvas.Board, _activeBoard.Path);
        if (dialog.ShowDialog(this) != DialogResult.OK || dialog.SelectedFootprint is not { } footprint) return;
        foreach (var group in symbols.Select(symbol => (symbol.Reference, symbol.LibId, Item: symbol)))
            foreach (var symbol in _schCanvas.Sheet.Components.Where(symbol => symbol == group.Item ||
                !group.Reference.EndsWith('?') && symbol.Reference == group.Reference && symbol.LibId == group.LibId))
                symbol.Footprint = footprint.LibId;
        _schCanvas.NotifySymbolsChanged();
    }

    private void EditSchematicSymbolFields()
    {
        var symbols = _schCanvas.Sheet.Components.OrderBy(symbol => symbol.Reference, StringComparer.OrdinalIgnoreCase).ToArray();
        using var dialog = new ThemedDialog { Text = "심볼 필드 편집", StartPosition = FormStartPosition.CenterParent,
            ClientSize = new Size(830, 475), ShowInTaskbar = false };
        var grid = new DataGridView
        {
            Dock = DockStyle.Fill, RowHeadersVisible = false, AllowUserToAddRows = false, AllowUserToDeleteRows = false,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, EditMode = DataGridViewEditMode.EditOnEnter
        };
        grid.Columns.Add("reference", "참조");
        grid.Columns[0].ReadOnly = true;
        grid.Columns[0].FillWeight = 46;
        grid.Columns.Add("value", "값");
        grid.Columns.Add("footprint", "풋프린트");
        grid.Columns.Add("datasheet", "데이터시트");
        grid.Columns.Add("description", "설명");
        foreach (var symbol in symbols)
        {
            var row = grid.Rows[grid.Rows.Add(symbol.Reference, symbol.Value, symbol.Footprint,
                symbol.Datasheet, symbol.Fields["Description"].Value)];
            row.Tag = symbol;
        }
        var ok = new Button { Text = "확인", DialogResult = DialogResult.OK, Enabled = symbols.Length != 0 };
        var cancel = new Button { Text = "취소", DialogResult = DialogResult.Cancel };
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 39, FlowDirection = FlowDirection.RightToLeft };
        buttons.Controls.AddRange([cancel, ok]);
        dialog.Controls.Add(grid);
        dialog.Controls.Add(buttons);
        dialog.CancelButton = cancel;
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        grid.EndEdit();
        foreach (DataGridViewRow row in grid.Rows)
        {
            var symbol = (SchComponent)row.Tag!;
            symbol.Value = row.Cells[1].Value?.ToString() ?? "";
            symbol.Footprint = row.Cells[2].Value?.ToString() ?? "";
            symbol.Datasheet = row.Cells[3].Value?.ToString() ?? "";
            symbol.Fields["Description"].Value = row.Cells[4].Value?.ToString() ?? "";
        }
        _schCanvas.NotifySymbolsChanged();
    }

    private void AnnotateSchematic()
    {
        var sheet = _schCanvas.Sheet;
        var missing = sheet.Components.Where(symbol => symbol.Reference.EndsWith('?') || string.IsNullOrEmpty(symbol.Reference))
            .OrderBy(symbol => symbol.At.Y).ThenBy(symbol => symbol.At.X).ToArray();
        if (missing.Length == 0)
        {
            MessageBox.Show(this, "현재 시트에 참조 번호가 비어 있는 심볼이 없습니다.", "회로도 주석 달기");
            return;
        }
        if (MessageBox.Show(this, $"현재 시트에서 참조가 미지정된 심볼 {missing.Length}개에 번호를 붙일까요?",
            "회로도 주석 달기", MessageBoxButtons.OKCancel) != DialogResult.OK) return;
        var reserved = Documents.Where(doc => !doc.IsPcb).SelectMany(doc => ((SchSheet)doc.Model).Components)
            .Select(symbol => symbol.Reference).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var counters = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var symbol in missing)
        {
            string prefix = symbol.Reference.TrimEnd('?');
            if (prefix.Length == 0) prefix = symbol.Def?.ReferencePrefix ?? "U";
            if (prefix.Length == 0) prefix = "U";
            int number = counters.GetValueOrDefault(prefix, 1);
            string reference;
            do { reference = prefix + number++; } while (!reserved.Add(reference));
            counters[prefix] = number;
            symbol.Instances = SchFileIo.UpdateInstanceReference(symbol.Instances, symbol.Reference, reference);
            symbol.Reference = reference;
        }
        _schCanvas.NotifySymbolsChanged();
        UpdateStatus($"심볼 {missing.Length}개 주석 완료");
    }
}
