using KiCadDesigner.Controls;
using KiCadDesigner.PCB;
using KiCadDesigner.Schematic;

namespace KiCadDesigner;

public partial class MainForm
{
    private readonly List<(ToolStripMenuItem Item, string Name, string Fallback)> _schematicMenuIcons = new();

    private void RefreshSchematicMenuIcons()
    {
        _refreshPcbToolbarIcons?.Invoke();
        _refreshSchematicToolbarIcons?.Invoke();
        _refreshSchematicCommandIcons?.Invoke();
        foreach (var (item, name, fallback) in _schematicMenuIcons)
        {
            var previous = item.Image;
            item.Image = SchematicMenuIcons.Create(name, fallback);
            previous?.Dispose();
        }
    }

    private void BuildSchematicDocumentMenus()
    {
        foreach (var menu in new[] { tsmiFile, tsmiEdit, tsmiPlace, tsmiTools })
            Clear(menu.DropDownItems, menu.DropDownItems.Count);
        Clear(tsmiView.DropDownItems, 7);
        var appViewItems = tsmiView.DropDownItems.Cast<ToolStripItem>().ToArray();
        tsmiView.DropDownItems.Clear();
        var inspect = new ToolStripMenuItem("검사(&I)");
        menuStrip.Items.Insert(menuStrip.Items.IndexOf(tsmiTools), inspect);

        ToolStripMenuItem Add(ToolStripMenuItem parent, string label, string icon, string fallback,
            Action? run = null, Keys keys = Keys.None, string? keyLabel = null)
        {
            var item = new ToolStripMenuItem(label, SchematicMenuIcons.Create(icon, fallback)) { ImageScaling = ToolStripItemImageScaling.None };
            _schematicMenuIcons.Add((item, icon, fallback));
            item.Disposed += (_, _) => item.Image?.Dispose();
            if (run != null)
                item.Click += (_, _) => { if (_editorTabs.SelectedIndex == 0) run(); };
            if (ToolStripManager.IsValidShortcut(keys)) item.ShortcutKeys = keys;
            if (keyLabel != null) item.ShortcutKeyDisplayString = keyLabel;
            parent.DropDownItems.Add(item);
            return item;
        }
        void Separator(ToolStripMenuItem menu) => menu.DropDownItems.Add(new ToolStripSeparator());
        void Unavailable(ToolStripMenuItem menu, string label, string icon, string fallback) =>
            Add(menu, label, icon, fallback).ToolTipText = "내장 편집기에서 아직 지원하지 않는 명령입니다.";
        void Place(string label, string icon, string fallback, SchTool tool, string? keyLabel = null, Keys keys = Keys.None) =>
            Add(tsmiPlace, label, icon, fallback, () => { _schCanvas.SetTool(tool); _schCanvas.Focus(); }, keys, keyLabel);

        Add(tsmiFile, "새 회로도", "new_generic", "file", () => ActivateDocument(AddDocument(new(false, new SchSheet()))), Keys.Control | Keys.N);
        Add(tsmiFile, "열기…", "directory_open", "file", () => OpenDocuments(false), Keys.Control | Keys.O);
        AddRecentDocuments(tsmiFile, pcb: false);
        Separator(tsmiFile);
        Add(tsmiFile, "저장", "save", "save", () => SaveDocument(_activeSheet, false), Keys.Control | Keys.S);
        Add(tsmiFile, "다른 이름으로 저장…", "save_as", "save", () => SaveDocument(_activeSheet, true), Keys.Control | Keys.Shift | Keys.S);
        Add(tsmiFile, "현재 시트 사본 저장…", "copy", "copy", SaveSchematicCopy);
        var revert = Add(tsmiFile, "되돌리기", "undo", "undo", ReopenSavedSchematic);
        tsmiFile.DropDownOpening += (_, _) => revert.Enabled = _activeSheet.Path is { } path && File.Exists(path);
        Separator(tsmiFile);
        var import = Add(tsmiFile, "가져오기", "import", "file");
        Add(import, "KiCad 회로도 추가…", "import_document", "file", () => OpenDocuments(false));
        Unavailable(import, "다른 형식 회로도", "import_document", "file");
        Add(import, "선택 심볼 풋프린트 할당…", "import_footprint_names", "footprint", AssignSchematicFootprint);
        Unavailable(import, "그래픽", "import_vector", "image");
        var export = Add(tsmiFile, "내보내기", "export_file", "file");
        Add(export, "도면을 클립보드에 복사", "copy", "copy", CopySchematicDrawing);
        Add(export, "넷리스트…", "netlist", "file",
            () => ExportSchematic("netlist", "net", "KiCad 넷리스트 (*.net)|*.net", "--format", "kicadsexpr"));
        Add(export, "심볼 라이브러리…", "library_archive", "file", ExportPlacedSymbolLibrary);
        Add(tsmiFile, "회로도 설정…", "config", "settings", EditSchematicSettings);
        Separator(tsmiFile);
        Add(tsmiFile, "페이지 설정…", "sheetset", "file", SetSchematicPage);
        Add(tsmiFile, "인쇄…", "print_button", "print", PrintSchematicSheet, Keys.Control | Keys.P);
        Add(tsmiFile, "플롯 (PDF)…", "file_pdf", "print", () => ExportSchematic("pdf", "pdf", "PDF (*.pdf)|*.pdf"));
        Separator(tsmiFile);
        Add(tsmiFile, "닫기", "exit", "cancel", CloseSchematicDocument, Keys.Control | Keys.W);

        var undo = Add(tsmiEdit, "실행 취소", "undo", "undo", _schCanvas.Undo, Keys.Control | Keys.Z);
        var redo = Add(tsmiEdit, "재실행", "redo", "redo", _schCanvas.Redo, Keys.Control | Keys.Y);
        Separator(tsmiEdit);
        var cut = Add(tsmiEdit, "자르기", "cut", "cut", () => _schCanvas.CopySelectionFromMenu(true), Keys.Control | Keys.X);
        var copy = Add(tsmiEdit, "복사", "copy", "copy", () => _schCanvas.CopySelectionFromMenu(false), Keys.Control | Keys.C);
        var asText = Add(tsmiEdit, "텍스트로 복사", "copy", "copy", () => _schCanvas.CopySelectionFromMenu(false, true));
        Add(tsmiEdit, "붙여넣기", "paste", "paste", () => _schCanvas.PasteSelectionFromMenu(false), Keys.Control | Keys.V);
        Add(tsmiEdit, "원래 위치에 붙여넣기", "paste_special", "paste", () => _schCanvas.PasteSelectionFromMenu(true), Keys.Control | Keys.Shift | Keys.V);
        Add(tsmiEdit, "삭제", "delete_cursor", "delete", _schCanvas.DeleteFromMenu, Keys.Delete, "Delete");
        Separator(tsmiEdit);
        Add(tsmiEdit, "전체 선택", "select_all", "cursor", _schCanvas.SelectAllItems, Keys.Control | Keys.A);
        Add(tsmiEdit, "선택 해제", "cursor", "cancel", _schCanvas.ClearMenuSelection);
        Add(tsmiEdit, "찾기…", "find", "zoom", () => FindSchematicText(false), Keys.Control | Keys.F);
        Add(tsmiEdit, "찾기 및 바꾸기…", "find_replace", "zoom", () => FindSchematicText(true), Keys.Control | Keys.Alt | Keys.F);
        Separator(tsmiEdit);
        Add(tsmiEdit, "대화형 삭제 도구", "delete_cursor", "delete", () =>
        {
            _schCanvas.SetTool(SchTool.Delete);
            _schCanvas.Focus();
        });
        Unavailable(tsmiEdit, "텍스트와 그래픽 속성 일괄 편집", "edit_text", "text");
        Add(tsmiEdit, "심볼 일괄 변경…", "new_component", "schematic", ChangeSchematicSymbols);
        Unavailable(tsmiEdit, "시트 페이지 번호 편집", "sheetset", "file");
        var attributes = Add(tsmiEdit, "심볼 속성", "config", "settings");
        Attribute("시뮬레이션에서 제외", symbol => symbol.ExcludeSimulation, (symbol, value) => symbol.ExcludeSimulation = value);
        Attribute("BOM에서 제외", symbol => !symbol.InBom, (symbol, value) => symbol.InBom = !value);
        Attribute("기판에서 제외", symbol => !symbol.OnBoard, (symbol, value) => symbol.OnBoard = !value);
        Attribute("배치 파일에서 제외", symbol => symbol.ExcludePositionFiles, (symbol, value) => symbol.ExcludePositionFiles = value);
        Attribute("부착하지 않음 (DNP)", symbol => symbol.DoNotPopulate, (symbol, value) => symbol.DoNotPopulate = value);
        tsmiEdit.DropDownOpening += (_, _) =>
        {
            undo.Enabled = _schCanvas.CanUndoEdit;
            redo.Enabled = _schCanvas.CanRedoEdit;
            cut.Enabled = copy.Enabled = asText.Enabled = _schCanvas.HasSelection;
            attributes.Enabled = _schCanvas.SelectedSymbols.Count != 0;
        };

        var panels = Add(tsmiView, "패널", "hierarchy_nav", "layer");
        Add(panels, "속성 및 선택 필터", "config", "layer", () => _schematicTool.SetPosition(
            _schematicTool.Position == ToolPosition.Hidden ? ToolPosition.Right : ToolPosition.Hidden));
        Add(panels, "검색", "find", "zoom", () => FindSchematicText(false));
        Add(panels, "프로젝트 계층", "hierarchy_nav", "project", () => { ShowProjectTree(); AppTreeView.Focus(); });
        Unavailable(panels, "넷 탐색기", "netlist", "layer");
        Unavailable(panels, "디자인 블록", "library", "file");
        Add(tsmiView, "심볼 라이브러리 브라우저", "library_browser", "schematic", ShowSchematicLibrary);
        Separator(tsmiView);
        Add(tsmiView, "확대", "zoom_in", "zoomIn", () => _schCanvas.ZoomFromMenu(true));
        Add(tsmiView, "축소", "zoom_out", "zoomOut", () => _schCanvas.ZoomFromMenu(false));
        Add(tsmiView, "화면 맞춤 확대", "zoom_fit_in_page", "zoom", () => _schCanvas.FitFromMenu(true, false), Keys.Home, "Home");
        Add(tsmiView, "모든 객체로 확대", "zoom_fit_to_objects", "zoom", () => _schCanvas.FitFromMenu(false, false), Keys.Control | Keys.Home);
        Add(tsmiView, "선택한 객체 확대", "zoom_selection", "zoom", () => _schCanvas.FitFromMenu(false, true));
        Add(tsmiView, "선택 영역으로 확대", "zoom_area", "zoom", _schCanvas.StartZoomArea, Keys.Control | Keys.F5);
        Add(tsmiView, "새로고침", "refresh", "redo", () => _schCanvas.Invalidate(), Keys.F5);
        Separator(tsmiView);
        Add(tsmiView, "이전 시트", "leave_sheet", "schematic", () => SelectNeighborSchematic(-1), Keys.Alt | Keys.Left);
        Add(tsmiView, "다음 시트", "enter_sheet", "schematic", () => SelectNeighborSchematic(1), Keys.Alt | Keys.Right);
        Toggle("핀 표시", SchFilter.Pins);
        Toggle("심볼 필드 표시", SchFilter.Fields);
        var grid = Add(tsmiView, "그리드 표시", "grid", "grid", () => _schCanvas.ApplyGrid(
            _schCanvas.GridSettings with { Visible = !_schCanvas.ShowGrid }), Keys.Control | Keys.G);
        tsmiView.DropDownOpening += (_, _) => grid.Checked = _schCanvas.ShowGrid;
        Separator(tsmiView);
        tsmiView.DropDownItems.AddRange(appViewItems);

        Add(tsmiPlace, "심볼 배치…", "add_component", "schematic", () => ChooseSchematicSymbol(false), keyLabel: "A");
        Add(tsmiPlace, "전원 심볼 배치…", "add_power", "schematic", () => ChooseSchematicSymbol(true), keyLabel: "P");
        Place("배선 그리기", "add_line", "line", SchTool.Wire, "W");
        Place("버스 그리기", "add_bus", "line", SchTool.Bus, "B");
        Place("버스 접속점 배치", "add_line2bus", "line", SchTool.BusEntry, "Z");
        Place("미연결 표시 배치", "noconn", "cancel", SchTool.NoConnect, "Q");
        Place("접합점 배치", "junction", "circle", SchTool.Junction, "J");
        Place("라벨 배치", "add_label", "text", SchTool.Label, "L");
        Place("전역 라벨 배치", "add_glabel", "polygon", SchTool.GlobalLabel, keys: Keys.Control | Keys.L);
        Unavailable(tsmiPlace, "넷 클래스 지시 라벨 배치", "add_label", "text");
        Unavailable(tsmiPlace, "규칙 영역 그리기", "add_rule_area", "rule");
        Separator(tsmiPlace);
        Place("계층 라벨 배치", "add_hierarchical_label", "polygon", SchTool.HierarchicalLabel, "H");
        Unavailable(tsmiPlace, "계층 시트 그리기", "add_hierarchical_subsheet", "rect");
        Unavailable(tsmiPlace, "계층 시트 핀 배치", "import_hierarchical_label", "text");
        Unavailable(tsmiPlace, "모든 시트 핀 동기화", "hierarchy_nav", "sync");
        Unavailable(tsmiPlace, "시트 가져오기", "import_document", "file");
        Separator(tsmiPlace);
        Place("텍스트 배치", "add_text", "text", SchTool.Text, "T");
        Unavailable(tsmiPlace, "텍스트 상자 그리기", "add_textbox", "textBox");
        Unavailable(tsmiPlace, "표 그리기", "add_table", "table");
        Place("사각형 그리기", "add_rectangle", "rect", SchTool.GraphicRectangle);
        Place("원 그리기", "add_circle", "circle", SchTool.GraphicCircle);
        Place("원호 그리기", "add_arc", "arc", SchTool.GraphicArc);
        Place("베지어 곡선 그리기", "add_bezier", "curve", SchTool.GraphicBezier);
        Place("선 그리기", "add_graphical_segments", "line", SchTool.GraphicLine);
        Unavailable(tsmiPlace, "이미지 배치", "image", "image");

        Add(inspect, "버스 구문 도움말", "info", "file", () => MessageBox.Show(this,
            "벡터 버스 예: DATA[0..7]\n그룹 버스 예: USB{DP DM VBUS}\n버스에 연결할 개별 네트에는 해당 멤버 이름의 라벨을 붙이세요.",
            "버스 구문 도움말"));
        Separator(inspect);
        Add(inspect, "전기 규칙 검사 (ERC)…", "erc", "rule", RunSchematicErc);
        Unavailable(inspect, "ERC 마커 탐색·제외", "ercerr", "rule");
        Add(inspect, "심볼과 라이브러리 비교…", "library", "schematic", CompareSchematicSymbol);
        Unavailable(inspect, "시뮬레이터", "simulator", "curve");

        Add(tsmiTools, "회로도에서 PCB 업데이트…", "export_to_pcbnew", "sync",
            () => UpdatePcbFromSchematic(this, EventArgs.Empty), Keys.F8);
        Add(tsmiTools, "PCB 편집기로 전환", "icon_pcbnew_24", "project", () => ActivateDocument(_activeBoard), Keys.Control | Keys.D2);
        Add(tsmiTools, "프로젝트 관리자로 전환", "open_project", "project", ShowProjectTree);
        Add(tsmiTools, "계산기 도구", "pcbcalculator", "calculator", () => LaunchKiCad("pcb_calculator.exe"));
        Separator(tsmiTools);
        Add(tsmiTools, "심볼 편집기", "new_component", "schematic", () => OpenLibraryEditor(false));
        Add(tsmiTools, "선택한 회로도 심볼 편집…", "new_component", "schematic", () => EditSelectedSchematicGraphics(false), Keys.Control | Keys.E);
        Add(tsmiTools, "선택한 라이브러리 심볼 편집…", "library", "file", () => EditSelectedSchematicGraphics(true));
        Add(tsmiTools, "라이브러리에서 심볼 업데이트…", "refresh", "redo", UpdateSchematicSymbols);
        Unavailable(tsmiTools, "심볼 복구 및 재연결", "library_table", "file");
        Add(tsmiTools, "심볼 필드 일괄 편집…", "spreadsheet", "table", EditSchematicSymbolFields);
        Add(tsmiTools, "선택 심볼 라이브러리 링크 편집…", "library_table", "file", ChangeSchematicSymbols);
        Add(tsmiTools, "회로도 주석 달기…", "annotate", "annotate", AnnotateSchematic);
        Add(tsmiTools, "참조 번호 증분…", "annotate_increment", "annotate", IncrementSchematicReferences);
        Separator(tsmiTools);
        Add(tsmiTools, "선택 심볼 풋프린트 할당…", "edit_comp_footprint", "footprint", AssignSchematicFootprint);
        Add(tsmiTools, "BOM 생성 (CSV)…", "file_bom", "table", () => ExportSchematic("bom", "csv", "CSV (*.csv)|*.csv"));
        Add(tsmiTools, "BOM 생성 (레거시 XML)…", "post_bom", "file", () => ExportSchematic("python-bom", "xml", "XML (*.xml)|*.xml"));
        Add(tsmiTools, "PCB에서 회로도 업데이트…", "export_to_pcbnew", "sync", BackAnnotateActiveSheet, Keys.Control | Keys.F8);
        Unavailable(tsmiTools, "변형 및 외부 플러그인", "config", "plugin");

        var help = Add(tsmiHelp, "KiCad 회로도 편집기 도움말", "info", "file", () =>
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
                $"https://docs.kicad.org/10.0/{DesignerSettings.HelpLocale}/eeschema/eeschema.html") { UseShellExecute = true })?.Dispose());

        void Refresh()
        {
            bool visible = _editorTabs.SelectedIndex == 0;
            foreach (var menu in new[] { tsmiPlace, tsmiTools, inspect })
                menu.Visible = menu.Enabled = visible;
            help.Visible = help.Enabled = visible;
        }
        _editorTabs.SelectedIndexChanged += (_, _) => Refresh();
        Refresh();

        void Attribute(string label, Func<SchComponent, bool> read, Action<SchComponent, bool> write)
        {
            var item = Add(attributes, label, "config", "settings", () =>
            {
                var symbols = _schCanvas.SelectedSymbols;
                if (symbols.Count == 0) return;
                bool value = !symbols.All(read);
                foreach (var symbol in symbols) write(symbol, value);
                _schCanvas.NotifySymbolsChanged();
            });
            attributes.DropDownOpening += (_, _) => item.Checked = _schCanvas.SelectedSymbols.Count > 0 &&
                _schCanvas.SelectedSymbols.All(read);
        }

        void Toggle(string label, SchFilter filter)
        {
            var item = Add(tsmiView, label, "visibility", "layer",
                () => _schCanvas.SetFilter(filter, true, _schCanvas.IsHidden(filter)));
            tsmiView.DropDownOpening += (_, _) => item.Checked = !_schCanvas.IsHidden(filter);
        }

        static void Clear(ToolStripItemCollection items, int count)
        {
            for (int i = 0; i < count && items.Count != 0; i++)
            {
                var item = items[0];
                items.RemoveAt(0);
                item.Dispose();
            }
        }
    }
}
