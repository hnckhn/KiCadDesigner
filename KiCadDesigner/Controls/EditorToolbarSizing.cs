namespace KiCadDesigner;

public partial class MainForm
{
    private Action? _refreshPcbToolbarIcons;
    private Action? _refreshSchematicToolbarIcons;
    private Action? _refreshSchematicCommandIcons;

    private (string Name, string Fallback)[] AddFileToolbarCommands(FlowLayoutPanel toolbar, bool pcb) =>
        InsertCommands(toolbar, 0,
        [
            ("저장 (Ctrl+S)", "save", "save", () => SaveDocument(pcb ? _activeBoard : _activeSheet, false)),
            ("사본 저장…", "save_as", "copy", () => { if (pcb) SavePcbCopy(); else SaveSchematicCopy(); }),
            (pcb ? "기판 설정…" : "회로도 설정… · KiCad에서 열기", pcb ? "config" : "options_schematic", "settings",
                () => { if (pcb) EditPcbBoardSetup(); else OpenSchematicCopyInKiCad("회로도 설정"); }),
            ("페이지 설정…", "sheetset", "file", () => { if (pcb) SetPcbPaper(); else SetSchematicPage(); }),
            ("인쇄 (Ctrl+P)", "print_button", "print", () => { if (pcb) PrintPcbView(); else PrintSchematicSheet(); }),
            (pcb ? "플롯 · Gerber 출력…" : "플롯 · PDF 출력…", "plot", "print",
                () => { if (pcb) tsmiGerber_Click(this, EventArgs.Empty); else ExportSchematic("pdf", "pdf", "PDF (*.pdf)|*.pdf"); }),
            ("실행 취소 (Ctrl+Z)", "undo", "undo", () => { if (pcb) _pcbCanvas.Undo(); else _schCanvas.Undo(); }),
            ("다시 실행 (Ctrl+Y)", "redo", "redo", () => { if (pcb) _pcbCanvas.Redo(); else _schCanvas.Redo(); })
        ]);

    private static (string Name, string Fallback)[] InsertCommands(FlowLayoutPanel toolbar, int offset,
        (string Caption, string Icon, string Fallback, Action Run)[] commands)
    {
        foreach (var (caption, icon, fallback, action) in commands)
        {
            var button = new Button { Text = caption, FlatStyle = FlatStyle.Flat,
                BackColor = Theme.BgSecondary, ForeColor = Theme.TextPrimary };
            button.FlatAppearance.BorderColor = Theme.BorderSubtle;
            button.Click += (_, _) => action();
            toolbar.Controls.Add(button);
            toolbar.Controls.SetChildIndex(button, offset++);
        }
        return commands.Select(command => (command.Icon, command.Fallback)).ToArray();
    }

    private void UseSchematicCommandIcons(FlowLayoutPanel toolbar)
    {
        var files = AddFileToolbarCommands(toolbar, pcb: false);
        var commands = InsertCommands(toolbar, files.Length,
        [
            ("붙여넣기 (Ctrl+V)", "paste", "paste", () => _schCanvas.PasteSelectionFromMenu(false)),
            ("찾기", "find", "zoom", () => FindSchematicText(false)),
            ("찾아 바꾸기", "find_replace", "zoom", () => FindSchematicText(true)),
            ("새로고침 (F5)", "refresh", "redo", () => _schCanvas.Invalidate()),
            ("확대", "zoom_in", "zoomIn", () => _schCanvas.ZoomFromMenu(true)),
            ("축소", "zoom_out", "zoomOut", () => _schCanvas.ZoomFromMenu(false)),
            ("용지 맞춤 (Home)", "zoom_fit_in_page", "zoom", () => _schCanvas.FitFromMenu(true, false)),
            ("모든 객체 맞춤 (Ctrl+Home)", "zoom_fit_to_objects", "zoom", () => _schCanvas.FitFromMenu(false, false)),
            ("선택 객체 맞춤", "zoom_selection", "zoom", () => _schCanvas.FitFromMenu(false, true)),
            ("영역 확대 (Ctrl+F5)", "zoom_area", "zoom", _schCanvas.StartZoomArea),
            ("이전 시트", "leave_sheet", "schematic", () => SelectNeighborSchematic(-1)),
            ("프로젝트 계층", "hierarchy_nav", "project", ShowProjectTree),
            ("다음 시트", "enter_sheet", "schematic", () => SelectNeighborSchematic(1)),
            ("선택 객체 회전 (Space)", "rotate_ccw", "arc", _schCanvas.RotateSelectionOrRoute),
            ("선택 객체 시계 방향 회전", "rotate_cw", "arc", () => _schCanvas.RotateSelectionOrRoute(clockwise: true)),
            ("선택 심볼 좌우 반전", "mirror_h", "rectangle", () => _schCanvas.MirrorSelectedSymbols(horizontal: true)),
            ("선택 심볼 상하 반전", "mirror_v", "rectangle", () => _schCanvas.MirrorSelectedSymbols(horizontal: false)),
            ("심볼 편집기 · KiCad에서 열기", "new_component", "schematic", () => OpenSchematicCopyInKiCad("심볼 편집기")),
            ("심볼 라이브러리", "library_browser", "schematic", ShowSchematicLibrary),
            ("풋프린트 편집기", "module_editor", "footprint", () => _pcbCanvas.EditFootprintFromTools()),
            ("참조번호 주석", "annotate", "annotate", AnnotateSchematic),
            ("전기 규칙 검사", "erc", "rule", RunSchematicErc),
            ("시뮬레이터 · KiCad에서 열기", "simulator", "curve", () => OpenSchematicCopyInKiCad("시뮬레이터")),
            ("풋프린트 할당", "edit_comp_footprint", "footprint", AssignSchematicFootprint),
            ("심볼 필드 일괄 편집", "spreadsheet", "table", EditSchematicSymbolFields),
            ("BOM CSV 출력", "file_bom", "table", () => ExportSchematic("bom", "csv", "CSV (*.csv)|*.csv")),
            ("회로도에서 PCB 업데이트 (F8)", "export_to_pcbnew", "sync", () => UpdatePcbFromSchematic(this, EventArgs.Empty))
        ]);
        _refreshSchematicCommandIcons = UseToolbarIcons(toolbar,
            [.. files, .. commands, ("icon_eeschema_24", "schematic"), ("grid", "grid")], large: true);
    }

    private void UsePcbToolbarIcons(FlowLayoutPanel toolbar) => _refreshPcbToolbarIcons = UseToolbarIcons(toolbar,
        [
            .. AddFileToolbarCommands(toolbar, pcb: true),
            ("cursor", "cursor"), ("add_tracks", "line"), ("add_via", "via"), ("add_graphical_segments", "line"),
            ("edge_to_copper_clearance", "rectangle"), ("add_zone", "zone"), ("text", "text"),
            ("zoom_fit_in_page", "zoom"), ("drc", "settings"), ("icon_pcbnew_24", "footprint"),
            ("grid", "grid"), ("config", "settings"), ("list_nets", "text"),
            ("showtrack", "line"), ("show_zone_outline_only", "zone"), ("flip_board", "layer"),
            ("mirror_h", "rectangle"), ("mirror_v", "rectangle"), ("rotate_ccw", "arc")
        ]);

    private void UseSchematicToolbarIcons(FlowLayoutPanel toolbar) => _refreshSchematicToolbarIcons = UseToolbarIcons(toolbar,
        [
            ("cursor", "cursor"), ("add_line_label", "text"), ("add_component", "schematic"), ("add_power", "schematic"),
            ("add_line", "line"), ("add_bus", "line"), ("add_line2bus", "line"),
            ("noconn", "cancel"), ("add_junction", "via"), ("add_line_label", "text"),
            ("add_glabel", "text"), ("add_hierarchical_label", "text"), ("add_rule_area", "rule"),
            ("add_hierarchical_subsheet", "rectangle"), ("import_hierarchical_label", "text"), ("hierarchy_nav", "sync"),
            ("text", "text"), ("add_textbox", "textBox"), ("add_table", "table"), ("add_rectangle", "rectangle"),
            ("add_circle", "circle"), ("add_arc", "arc"), ("add_bezier", "curve"),
            ("add_graphical_segments", "line"), ("image", "image"), ("delete_cursor", "delete")
        ], vertical: true);

    internal static Action UseToolbarIcons(FlowLayoutPanel toolbar, (string Name, string Fallback)[] icons,
        bool vertical = false, bool large = false)
    {
        var buttons = toolbar.Controls.OfType<ButtonBase>().ToArray();
        var hints = new ToolTip();
        for (int i = 0; i < buttons.Length; i++)
        {
            var button = buttons[i];
            string caption = button.AccessibleName ?? button.Text;
            button.AccessibleName = caption;
            hints.SetToolTip(button, caption);
            button.Text = "";
            button.AutoSize = false;
            button.ImageAlign = ContentAlignment.MiddleCenter;
        }

        void Refresh()
        {
            int Scale(int pixels) => (int)Math.Round(pixels * toolbar.DeviceDpi / 96f);
            if (toolbar.IsDisposed) return;
            toolbar.SuspendLayout();
            try
            {
                for (int i = 0; i < buttons.Length; i++)
                {
                    var button = buttons[i];
                    var (name, fallback) = icons[i];
                    int iconSize = vertical || large || i < 8 ? 24 : 18;
                    using var glyph = KiCadDesigner.Controls.SchematicMenuIcons.Create(name, fallback, iconSize == 24 ? 24 : 16);
                    var previous = button.Image;
                    button.Image = new Bitmap(glyph, new Size(Scale(iconSize), Scale(iconSize)));
                    previous?.Dispose();
                    int before = !vertical && (i == 3 || i == 6 || i == 8 || large && i is 11 or 18 or 21 or 25) ? 6 : 2;
                    int above = vertical && i is 2 or 9 or 12 or 16 or 19 or 25 ? 4 : 1;
                    button.Margin = new Padding(Scale(before), Scale(above), Scale(2), Scale(1));
                    button.Size = vertical || large ? new Size(Scale(34), Scale(34)) : new Size(Scale(34), 29 * toolbar.DeviceDpi / 96);
                }
                if (vertical)
                {
                    toolbar.Padding = new Padding(Scale(2));
                    toolbar.Width = Scale(38) + toolbar.Padding.Horizontal + SystemInformation.VerticalScrollBarWidth;
                }
            }
            finally { toolbar.ResumeLayout(true); }
        }
        toolbar.DpiChangedAfterParent += (_, _) => Refresh();
        toolbar.Disposed += (_, _) =>
        {
            hints.Dispose();
            foreach (var button in buttons) button.Image?.Dispose();
        };
        Refresh();
        return Refresh;
    }

}


