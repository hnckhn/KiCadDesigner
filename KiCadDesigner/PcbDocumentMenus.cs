using System.Drawing.Printing;
using KiCadDesigner.Controls;
using KiCadDesigner.PCB;

namespace KiCadDesigner;

public partial class MainForm
{
    private void ShowFootprintChooser()
    {
        using var dialog = new PcbFootprintChooser(_pcbCanvas.Board, _activeBoard.Path);
        if (dialog.ShowDialog(this) == DialogResult.OK && dialog.SelectedFootprint is { } footprint)
        {
            OnFootprintSelected(this, footprint);
            _pcbCanvas.Focus();
        }
    }

    private void BuildPcbDocumentMenus()
    {
        var file = new ToolStripMenuItem("파일(&F)");
        var edit = new ToolStripMenuItem("편집(&E)");
        var view = new ToolStripMenuItem("보기(&V)");
        var tools = new ToolStripMenuItem("도구(&T)");

        ToolStripMenuItem Item(ToolStripMenuItem parent, string label, string icon, Action? action = null, Keys keys = Keys.None)
        {
            var picture = PcbCanvas.PlacementIcon(icon);
            var item = new ToolStripMenuItem(label, picture) { Enabled = action != null };
            item.Disposed += (_, _) => picture.Dispose();
            if (action != null)
            {
                if (ToolStripManager.IsValidShortcut(keys)) item.ShortcutKeys = keys;
                else if (keys != Keys.None) item.ShortcutKeyDisplayString = keys.ToString();
                item.Click += (_, _) => { if (_editorTabs.SelectedIndex == 1) action(); };
            }
            parent.DropDownItems.Add(item);
            return item;
        }

        ToolStripMenuItem Group(ToolStripMenuItem parent, string name, string icon)
        {
            var item = Item(parent, name, icon);
            item.Enabled = true;
            return item;
        }

        void Divider(ToolStripMenuItem parent) => parent.DropDownItems.Add(new ToolStripSeparator());

        Item(file, "보드 추가…", "footprint", AppendBoardFile);
        AddRecentDocuments(file, pcb: true);
        Divider(file);
        Item(file, "저장", "save", () => SaveDocument(_activeBoard, false), Keys.Control | Keys.S);
        Item(file, "복사본 저장…", "copy", SavePcbCopy);
        var revert = Item(file, "되돌리기", "undo", ReopenSavedBoard);
        Divider(file);
        Item(file, "복구", "undo");
        Divider(file);
        var import = Group(file, "가져오기", "file");
        Item(import, "KiCad PCB 열기…", "file", () => OpenDocuments(true));
        Item(import, "KiCad PCB 내용을 현재 보드에 추가…", "footprint", AppendBoardFile);
        var export = Group(file, "내보내기", "file");
        Item(export, "KiCad PCB 복사본…", "copy", SavePcbCopy);
        var manufacturing = Group(file, "기판 제조 출력", "zone");
        Item(manufacturing, "Gerber 및 Excellon 드릴…", "zone", () => tsmiGerber_Click(this, EventArgs.Empty));
        Item(file, "기판 설정…", "settings", () => EditPcbBoardSetup());
        Divider(file);
        Item(file, "페이지 설정…", "file", SetPcbPaper);
        Item(file, "인쇄…", "print", PrintPcbView, Keys.Control | Keys.P);
        Item(file, "플롯…", "print", () => tsmiGerber_Click(this, EventArgs.Empty));
        Divider(file);
        Item(file, "닫기", "cancel", ClosePcbDocument);
        file.DropDownOpening += (_, _) => revert.Enabled = _activeBoard.Path is { } path && File.Exists(path);

        var undo = Item(edit, "실행 취소", "undo", _pcbCanvas.Undo, Keys.Control | Keys.Z);
        var redo = Item(edit, "재실행", "redo", _pcbCanvas.Redo, Keys.Control | Keys.Y);
        Divider(edit);
        var cut = Item(edit, "자르기", "cut", () => _pcbCanvas.CopyPcbSelection(true), Keys.Control | Keys.X);
        var copy = Item(edit, "복사", "copy", () => _pcbCanvas.CopyPcbSelection(false), Keys.Control | Keys.C);
        var paste = Item(edit, "붙여넣기", "paste", _pcbCanvas.PastePcbSelection, Keys.Control | Keys.V);
        Item(edit, "특수 붙여넣기…", "paste");
        var delete = Item(edit, "삭제", "delete", _pcbCanvas.DeleteSelected, Keys.Delete);
        Divider(edit);
        var select = Group(edit, "선택", "cursor");
        Item(select, "전체 선택", "cursor", _pcbCanvas.SelectAllItems, Keys.Control | Keys.A);
        Item(select, "선택 해제", "cancel", _pcbCanvas.MenuClearSelection);
        Divider(edit);
        Item(edit, "찾기…", "zoom", FindPcbItem, Keys.Control | Keys.F);
        var routing = Item(edit, "배선 & 비아 속성 편집…", "via", _pcbCanvas.EditSelectedProperties);
        var graphics = Item(edit, "텍스트와 그래픽 속성 편집…", "text", _pcbCanvas.EditSelectedProperties);
        Item(edit, "물방울모양 편집…", "via");
        Item(edit, "풋프린트 변경…", "footprint", ChangePcbFootprint);
        Item(edit, "레이어 교체…", "layer");
        Item(edit, "그리드 원점…", "grid", () => _pcbCanvas.BeginPlacement(PcbTool.GridOrigin));
        Divider(edit);
        Item(edit, "모든 영역 채우기", "zone", () => RefillPcbZones(this, EventArgs.Empty), Keys.None);
        Item(edit, "모든 영역 비우기", "rule", _pcbCanvas.ClearCopperZones, Keys.Control | Keys.None);
        Item(edit, "모든 조정 패턴 업데이트", "curve");
        Divider(edit);
        Item(edit, "대화형 삭제 도구", "delete", () => _pcbCanvas.BeginPlacement(PcbTool.Delete));
        Item(edit, "전역 삭제…", "delete");
        edit.DropDownOpening += (_, _) =>
        {
            var history = DocumentHistory.For(_pcbCanvas.Board);
            undo.Enabled = history.CanUndo;
            redo.Enabled = history.CanRedo;
            cut.Enabled = copy.Enabled = delete.Enabled = _pcbCanvas.HasRootSelection;
            paste.Enabled = _pcbCanvas.HasPcbClipboard;
            routing.Enabled = _pcbCanvas.CanEditRoutingSelection;
            graphics.Enabled = _pcbCanvas.CanEditTextSelection;
        };

        var panels = Group(view, "패널", "table");
        void Panel(string label, DockableTool tool, ToolPosition position)
        {
            var item = Item(panels, label, "table", () => tool.SetPosition(tool.Position == ToolPosition.Hidden ? position : ToolPosition.Hidden));
            panels.DropDownOpening += (_, _) => item.Checked = tool.Position != ToolPosition.Hidden;
        }
        Panel("프로젝트", _projectTool, ToolPosition.Left);
        Panel("레이어 도구", _pcbTool, ToolPosition.Right);
        Panel("PCB 속성", _pcbPropertiesTool, ToolPosition.Left);
        Panel("선택 필터", _pcbFilterTool, ToolPosition.Bottom);
        Divider(view);
        Item(view, "풋프린트 라이브러리 브라우저", "footprint", ShowFootprintChooser);
        Item(view, "3D 뷰어", "3d", ShowPcbThreeDimensionalView, Keys.Alt | Keys.D3);
        Divider(view);
        Item(view, "확대", "zoomIn", () => _pcbCanvas.MenuZoom(true));
        Item(view, "축소", "zoomOut", () => _pcbCanvas.MenuZoom(false));
        Item(view, "화면 맞춤 확대", "zoom", _pcbCanvas.ZoomFit, Keys.Home);
        Item(view, "모든 객체로 확대", "zoom", () => _pcbCanvas.FitItems(false), Keys.Control | Keys.Home);
        Item(view, "선택한 객체 줌", "zoom", () => _pcbCanvas.FitItems(true));
        Item(view, "선택 영역으로 확대", "cursor", _pcbCanvas.BeginZoomArea, Keys.Control | Keys.F5);
        Item(view, "새로고침", "redo", _pcbCanvas.Invalidate, Keys.F5);
        Divider(view);
        var drawing = Group(view, "드로잉 모드", "zone");
        var tracks = Item(drawing, "배선 윤곽", "line", () => { _pcbCanvas.TrackOutline = !_pcbCanvas.TrackOutline; _pcbCanvas.Invalidate(); });
        var zones = Item(drawing, "동박 윤곽", "zone", () => { _pcbCanvas.ZoneOutline = !_pcbCanvas.ZoneOutline; _pcbCanvas.Invalidate(); });
        drawing.DropDownOpening += (_, _) => { tracks.Checked = _pcbCanvas.TrackOutline; zones.Checked = _pcbCanvas.ZoneOutline; };
        var contrast = Group(view, "고대비 모드", "layer");
        Item(contrast, "일반", "layer", () => _pcbCanvas.SetLayerDisplay(PcbLayerDisplay.Normal));
        Item(contrast, "비활성 레이어 흐리게", "layer", () => _pcbCanvas.SetLayerDisplay(PcbLayerDisplay.DimInactive));
        Item(contrast, "활성 레이어만 표시", "layer", () => _pcbCanvas.SetLayerDisplay(PcbLayerDisplay.ActiveOnly));
        Item(view, "보드 뷰 반전", "layer", _pcbCanvas.FlipBoardView, Keys.Control | Keys.Shift | Keys.F);
        Divider(view);
        Item(view, "그리드 · 스냅 설정…", "grid", () => EditCanvasGrid(true));

        Item(tools, "회로도에서 PCB 업데이트…", "sync", () => UpdatePcbFromSchematic(this, EventArgs.Empty), Keys.F8);
        Item(tools, "회로도 편집기로 전환", "schematic", () => ActivateDocument(_activeSheet), Keys.Control | Keys.D1);
        Item(tools, "프로젝트 관리자로 전환", "project", ShowProjectTree);
        Item(tools, "계산기 도구", "calculator", () => LaunchKiCad("pcb_calculator.exe"));
        Divider(tools);
        Item(tools, "DRC 규칙 편집기", "rule", () => EditPcbBoardSetup("사용자 정의 규칙"));
        Divider(tools);
        Item(tools, "풋프린트 편집기", "footprint", () => OpenLibraryEditor(true));
        Item(tools, "기판 풋프린트 편집…", "footprint", () => SettingsAction(EditPlacedFootprint), Keys.Control | Keys.E);
        Item(tools, "라이브러리 풋프린트 편집…", "footprint", () => SettingsAction(EditLibraryFootprint));
        Item(tools, "풋프린트 라이브러리 업데이트…", "redo", UpdatePcbFootprints);
        Item(tools, "3D 모델 경로 마이그레이션…", "3d", MigrateModelPaths);
        Divider(tools);
        Item(tools, "영역 관리자…", "zone", ShowZoneManager);
        Divider(tools);
        Item(tools, "배선 및 비아 정리…", "via", () => _pcbCanvas.CleanupBoardGraphics(false));
        Unavailable(tools, "미사용 패드 제거…", "layer");
        Item(tools, "그래픽 정리…", "line", () => _pcbCanvas.CleanupBoardGraphics(true));
        Unavailable(tools, "기판 복구…", "undo");
        Divider(tools);
        Unavailable(tools, "3D 모델 수집 및 삽입…", "3d");
        Divider(tools);
        Item(tools, "지리적 재주석…", "annotate", _pcbCanvas.ReannotateFootprints);
        Item(tools, "PCB에서 회로도 업데이트…", "sync", BackAnnotateActiveSheet, Keys.Control | Keys.F8);
        Divider(tools);
        Unavailable(tools, "스크립팅 콘솔", "console");
        var channels = Group(tools, "다중 채널", "footprint");
        Unavailable(channels, "다중 채널 배치…", "footprint");
        Unavailable(channels, "다중 채널 배선 반복…", "sync");
        var plugins = Group(tools, "외부 플러그인", "plugin");
        Unavailable(plugins, "PCB 편집기 플러그인 열기…", "plugin");
        Item(plugins, "KiCad 플러그인 및 콘텐츠 관리자 열기", "project", () => LaunchKiCad("kicad.exe"));
        Divider(tools);
        Item(tools, "DRC 실행…", "rule", () => tsmiRunDrc_Click(this, EventArgs.Empty));
        Item(tools, "Gerber 및 드릴 출력…", "file", () => tsmiGerber_Click(this, EventArgs.Empty));

        void Unavailable(ToolStripMenuItem parent, string command, string icon) =>
            Item(parent, command, icon).ToolTipText = "내장 편집기에서 아직 지원하지 않는 명령입니다.";
        foreach (var (original, replacement) in new[] { (tsmiFile, file), (tsmiEdit, edit), (tsmiView, view), (tsmiTools, tools) })
            menuStrip.Items.Insert(menuStrip.Items.IndexOf(original), replacement);
        void Refresh()
        {
            bool pcb = _editorTabs.SelectedIndex == 1;
            bool schematic = _editorTabs.SelectedIndex == 0;
            tsmiFile.Visible = tsmiFile.Enabled = schematic;
            tsmiEdit.Visible = tsmiEdit.Enabled = schematic;
            tsmiView.Visible = tsmiView.Enabled = !pcb;
            tsmiTools.Visible = tsmiTools.Enabled = !pcb;
            foreach (var menu in new[] { file, edit, view, tools }) { menu.Visible = pcb; menu.Enabled = pcb; }
        }
        _editorTabs.SelectedIndexChanged += (_, _) => Refresh();
        Refresh();
    }

    private void FindPcbItem()
    {
        using var dialog = new InputDialog("참조 번호, 값, 넷 또는 텍스트 찾기");
        if (dialog.ShowDialog(this) == DialogResult.OK) _pcbCanvas.FindPcbItem(dialog.InputText.Trim());
        _pcbCanvas.Focus();
    }

    private async void AppendBoardFile()
    {
        using var dialog = new OpenFileDialog { Title = "현재 보드에 KiCad PCB 추가", Filter = "KiCad PCB (*.kicad_pcb)|*.kicad_pcb" };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        await DocumentFileAction("보드 추가", () => RunFileOperation(dialog.FileName, "보드 추가", report =>
        {
            report("기판 파일 읽는 중…");
            return PcbFileIo.ReadClipboardBoard(File.ReadAllText(dialog.FileName));
        }, board => _pcbCanvas.AppendPcbItems(board, default)));
    }

    private async void SavePcbCopy()
    {
        using var dialog = new SaveFileDialog { Title = "PCB 복사본 저장", Filter = "KiCad PCB (*.kicad_pcb)|*.kicad_pcb",
            DefaultExt = "kicad_pcb", AddExtension = true, FileName = "board-copy.kicad_pcb" };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        await DocumentFileAction("복사본 저장", () =>
        {
            if (Documents.Any(item => string.Equals(item.Path, dialog.FileName, StringComparison.OrdinalIgnoreCase)))
                throw new IOException("프로젝트에 열린 파일과 다른 경로를 선택하세요.");
            return WriteDocumentFile(dialog.FileName, _pcbCanvas.Board, "PCB 복사본 저장", backup: false);
        });
    }

    private async void ReopenSavedBoard()
    {
        if (_activeBoard.Path is not { } path || !File.Exists(path)) return;
        if (_activeBoard.Dirty && MessageBox.Show(this, "저장한 보드를 다시 읽고 현재 변경 내용을 버릴까요?",
                "PCB 되돌리기", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        await DocumentFileAction("PCB 되돌리기", () => ReadDocumentFile(path, true, "다시 읽기", model =>
        {
            _activeBoard.Model = model;
            _activeBoard.Dirty = false;
            ActivateDocument(_activeBoard);
            UpdateNode(_activeBoard);
            UpdateTitle();
        }));
    }

    private async void ClosePcbDocument()
    {
        var document = _activeBoard;
        if (document.Dirty)
        {
            var result = MessageBox.Show(this, "PCB 변경 내용을 저장할까요?", "PCB 닫기",
                MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
            if (result == DialogResult.Cancel) return;
            if (result == DialogResult.Yes)
            {
                if (!await SaveDocumentAsync(document, false)) return;
            }
        }
        DetachProjectDocument(document);
    }

    private void PrintPcbView()
    {
        if (_pcbCanvas.ClientSize.Width < 1 || _pcbCanvas.ClientSize.Height < 1) return;
        using var document = new PrintDocument { DocumentName = "PCB 화면" };
        using var dialog = new PrintDialog { Document = document, UseEXDialog = true };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        using var bitmap = new Bitmap(_pcbCanvas.ClientSize.Width, _pcbCanvas.ClientSize.Height);
        _pcbCanvas.DrawToBitmap(bitmap, new Rectangle(Point.Empty, bitmap.Size));
        document.PrintPage += (_, e) =>
        {
            float scale = Math.Min(e.MarginBounds.Width / (float)bitmap.Width, e.MarginBounds.Height / (float)bitmap.Height);
            e.Graphics?.DrawImage(bitmap, e.MarginBounds.X, e.MarginBounds.Y, bitmap.Width * scale, bitmap.Height * scale);
        };
        ProjectFileAction("PCB 인쇄", document.Print);
    }
}
