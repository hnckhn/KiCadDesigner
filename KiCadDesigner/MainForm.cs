using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using KiCadDesigner.Controls;
using KiCadDesigner.PCB;
using KiCadDesigner.Schematic;

namespace KiCadDesigner
{
    public partial class MainForm : Form
    {
        // ── 에디터 컨트롤
        private TabControl _editorTabs = null!;
        private SchematicSidePanel _schematicPanel = null!;
        private DockableTool _schematicTool = null!;
        private DockableTool _schematicFilterTool = null!;
        private DockableTool _projectTool = null!;
        private GerberViewer _gerberView = null!;
        private PcbBomView _bomView = null!;
        private PcbThreeDimensionalView _pcb3D = null!;
        private DockableTool _pcb3DAppearanceTool = null!;
        private TabPage _pcb3DTab = null!;
        private const int BomTabIndex = 4, SymbolTabIndex = 5, FootprintTabIndex = 6;

        private DockableTool _pcbTool = null!;
        private DockableTool _pcbPropertiesTool = null!;
        private DockableTool _pcbFilterTool = null!;
        private DockableTool _symbolFilterTool = null!;
        private DockableTool _footprintFilterTool = null!;
        private DockableTool _footprintLayerTool = null!;
        private SchematicCanvas _schCanvas = null!;
        private PcbCanvas       _pcbCanvas = null!;
        private CheckBox _netNamesToggle = null!;

        // ── 사이드 패널
        private SchSymbolPickerPanel    _schPicker  = null!;
        private PcbFootprintPickerPanel _pcbPicker  = null!;
        private PcbLayerPanel           _pcbLayerPanel = null!;

        private sealed class DesignDocument(bool isPcb, object model, string? path = null)
        {
            public bool IsPcb { get; } = isPcb;
            public object Model { get; set; } = model;
            public string? Path { get; set; } = path;
            public string? DraftName { get; set; }
            public bool Dirty { get; set; }
            public TreeNode? Node { get; set; }
        }

        private TreeNode _schematicBranch = null!;
        private TreeNode _pcbBranch = null!;
        private DesignDocument _activeSheet = null!;
        private DesignDocument _activeBoard = null!;
        private IEnumerable<DesignDocument> Documents =>
            _schematicBranch.Nodes.Cast<TreeNode>().Concat(_pcbBranch.Nodes.Cast<TreeNode>())
                .Select(node => node.Tag).OfType<DesignDocument>();

        public MainForm()
        {
            Theme.LoadPreference();
            CanvasColors.Load();
            InitializeComponent();
            AppStatusStrip.Items.AddRange([_fileStatus, _fileProgress]);
            BuildUI();
            AddRoutingMenu();
            AddPcbPlacementMenu();
            BuildPcbDocumentMenus();
            ApplyTheme();
            if (!Theme.IsLight && !SystemInformation.HighContrast) ThemedDialog.ApplyDarkSurface(this);
            ThemedDialog.AttachChrome(this);
            InitializeDrafts();
            FormClosing += (_, e) =>
            {
                if (e.Cancel || _fileIoBusy || !ConfirmDiscard()) { e.Cancel = true; return; }
                if (_editorTabs.TabPages.Cast<TabPage>().SelectMany(tab => tab.Controls.OfType<LibraryEditor>())
                    .Any(editor => !editor.ConfirmLeave())) { e.Cancel = true; return; }
                if (DesignerSettings.Current.RememberSession)
                    SettingsAction(() => DesignerSettings.SaveSession(Documents.Select(document => document.Path).OfType<string>()));
            };
            Shown += async (_, _) => await RestoreDesignerSession();
            var backgrounds = new ToolStripMenuItem("캔버스 배경색");
            void SetBackground(string key, Control canvas)
            {
                using var dialog = new ColorDialog { FullOpen = true, Color = CanvasColors.Get(key, CanvasColors.Paper) };
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                CanvasColors.Set(key, dialog.Color);
                canvas.Invalidate();
            }
            backgrounds.DropDownItems.Add("회로도 배경색…", null, (_, _) => SetBackground("Schematic", _schCanvas));
            backgrounds.DropDownItems.Add("PCB 배경색…", null, (_, _) => SetBackground("PCB", _pcbCanvas));
            backgrounds.DropDownItems.Add("기본 배경색 복원", null, (_, _) =>
            {
                CanvasColors.Set("Schematic", null);
                CanvasColors.Set("PCB", null);
                _schCanvas.Invalidate();
                _pcbCanvas.Invalidate();
            });
            tsmiView.DropDownItems.Add(backgrounds);
            tsmiView.DropDownItems.Add("PCB 용지 설정…", null, (_, _) => SetPcbPaper());

            var toolsMenu = new ToolStripMenuItem("도구 창");
            foreach (var (position, label) in new[]
            {
                (ToolPosition.Left, "왼쪽 도킹"), (ToolPosition.Right, "오른쪽 도킹"),
                (ToolPosition.Top, "위쪽 도킹"), (ToolPosition.Bottom, "아래쪽 도킹"),
                (ToolPosition.Floating, "별도 창"), (ToolPosition.Hidden, "숨기기")
            })
                toolsMenu.DropDownItems.Add(label, null, (_, _) =>
                    (_editorTabs.SelectedIndex == 1 ? _pcbTool : _schematicTool).SetPosition(position));
            tsmiView.DropDownItems.Add(toolsMenu);
            tsmiView.DropDownItems.Add("프로젝트 패널 표시 / 숨기기", null, (_, _) => ToggleProjectPane());
            tsmiView.DropDownItems.Add("3D 모양 패널 표시", null, (_, _) =>
            {
                ShowPcbThreeDimensionalView();
                _pcb3DAppearanceTool.RestoreHidden();
            });
            tsmiView.DropDownItems.Add("PCB 속성 창 표시", null, (_, _) =>
            {
                _editorTabs.SelectedIndex = 1;
                if (_pcbPropertiesTool.Position == ToolPosition.Hidden) _pcbPropertiesTool.SetPosition(ToolPosition.Left);
                else _pcbPropertiesTool.SetActive(true);
            });
            tsmiView.DropDownItems.Add("PCB 선택 필터 표시", null, (_, _) =>
            {
                _editorTabs.SelectedIndex = 1;
                if (_pcbFilterTool.Position == ToolPosition.Hidden) _pcbFilterTool.SetPosition(ToolPosition.Bottom);
                else _pcbFilterTool.SetActive(true);
            });
            tsmiView.DropDownItems.Add("라이브러리 편집기 선택 필터 표시", null, (_, _) =>
            {
                if (_editorTabs.SelectedIndex is not (SymbolTabIndex or FootprintTabIndex)) _editorTabs.SelectedIndex = SymbolTabIndex;
                var filter = _editorTabs.SelectedIndex == SymbolTabIndex ? _symbolFilterTool : _footprintFilterTool;
                filter.SetPosition(ToolPosition.Bottom);
            });
            tsmiView.DropDownItems.Add("풋프린트 레이어 도구 표시", null, (_, _) =>
            {
                _editorTabs.SelectedIndex = FootprintTabIndex;
                _footprintLayerTool.SetPosition(ToolPosition.Right);
            });

            tsmiView.DropDownItems.Add("그리드 · 스냅 설정…", null, (_, _) => EditCanvasGrid(_editorTabs.SelectedIndex == 1));
            var light = new ToolStripMenuItem("밝은 테마") { Checked = Theme.IsLight };
            var dark = new ToolStripMenuItem("어두운 테마") { Checked = !Theme.IsLight };
            void SwitchTheme(bool useLight)
            {
                Theme.Apply(this, useLight);
                _pcbLayerPanel.RefreshLayerAppearance();
                RefreshSchematicMenuIcons();
                light.Checked = useLight;
                dark.Checked = !useLight;
            }
            light.Click += (_, _) => SwitchTheme(true);
            dark.Click += (_, _) => SwitchTheme(false);
            tsmiView.DropDownItems.Add(new ToolStripSeparator());
            tsmiView.DropDownItems.AddRange([light, dark]);
            BuildSchematicDocumentMenus();
            BuildPreferencesMenu();
            ApplyDesignerPreferences(rendererChanged: false);
        }

        // ════════════════════════════════════════════════
        // UI 구성
        // ════════════════════════════════════════════════
        private void BuildUI()
        {
            Text            = "KiCad Designer — GREEN-ENCO";
            Size            = new Size(1440, 900);
            MinimumSize = new Size(1230, 640);
            StartPosition   = FormStartPosition.CenterScreen;
            Icon            = null;

            // ── 왼쪽 사이드바 (파일 트리 + 심볼/풋프린트 피커)
            var leftSide = new Panel { BackColor = Theme.BgSecondary, Dock = DockStyle.Fill };
            var sideTab = new ThemedTabControl
            {
                Dock        = DockStyle.Fill,
                Appearance  = TabAppearance.FlatButtons,
                SizeMode = TabSizeMode.Fixed,
                ItemSize    = new Size(84, 29),
                BackColor   = Theme.BgSecondary
            };

            var tabTree  = new TabPage { Text = "탐색기",  BackColor = Theme.BgSecondary };
            var tabSch   = new TabPage { Text = "심볼",   BackColor = Theme.BgSecondary };
            var tabFp    = new TabPage { Text = "풋프린트", BackColor = Theme.BgSecondary };

            // ── 파일 탐색기 트리
            AppTreeView.Dock   = DockStyle.Fill;
            AppTreeView.BackColor = Theme.BgTertiary;
            AppTreeView.ForeColor = Theme.TextPrimary;
            AppTreeView.Font   = Theme.FontSmall;
            ThemedTree.Style(AppTreeView);
            tabTree.Padding = new Padding(1);
            tabTree.BackColor = Theme.BorderSubtle;
            BuildProjectTree();
            tabTree.Controls.Add(AppTreeView);

            // ── Schematic 심볼 피커
            _schPicker = new SchSymbolPickerPanel { Dock = DockStyle.Fill };
            _schPicker.SymbolSelected += OnSymbolSelected;
            tabSch.Controls.Add(_schPicker);

            // ── PCB 풋프린트 피커
            _pcbPicker = new PcbFootprintPickerPanel { Dock = DockStyle.Fill };
            _pcbPicker.FootprintSelected += OnFootprintSelected;
            tabFp.Controls.Add(_pcbPicker);

            sideTab.TabPages.AddRange(new[] { tabTree, tabSch, tabFp });
            leftSide.Controls.Add(sideTab);

            // ── 중앙 에디터 탭
            var centerPanel = new Panel { Dock = DockStyle.Fill };
            var editorTab = _editorTabs = new ThemedTabControl
            {
                Dock        = DockStyle.Fill,
                Appearance  = TabAppearance.FlatButtons,
                SizeMode = TabSizeMode.Fixed,
                ItemSize    = new Size(124, 33),
                BackColor   = Theme.BgPrimary
            };

            var tabSchEditor = new TabPage { Text = "회로도", BackColor = Theme.BgPrimary };
            var tabPcbEditor = new TabPage { Text = "PCB 편집", BackColor = Theme.BgPrimary };

            BuildSchematicEditor(tabSchEditor);
            BuildPcbEditor(tabPcbEditor);  // ← 여기서 _pcbCanvas 생성됨
            _pcb3D = new PcbThreeDimensionalView(() => (_pcbCanvas.Board, _activeBoard?.Path), _pcbCanvas.IsLayerChecked);
            _pcb3DTab = new TabPage("PCB-3D 보기") { Controls = { _pcb3D } };
            _pcbCanvas.BoardChanged += (_, _) => _pcb3D.InvalidateBoard();
            _pcbCanvas.BoardOpened += (_, _) => _pcb3D.InvalidateBoard();

            var tabGerber = new TabPage("Gerber") { BackColor = Theme.BgPrimary };
            var tabBom = new TabPage("BOM") { BackColor = Theme.BgPrimary };
            _gerberView = new GerberViewer();
            _bomView = new PcbBomView();
            _bomView.FootprintsActivated += ShowBomFootprintsOnPcb;
            _bomView.FootprintsReplaceRequested += ReplaceBomFootprints;
            tabGerber.Controls.Add(_gerberView);
            tabBom.Controls.Add(_bomView);
            var symbolEditor = new LibraryEditor(false);
            var footprintEditor = new LibraryEditor(true);
            var tabSymbol = new TabPage("심볼 편집기") { Controls = { symbolEditor } };
            var tabFootprint = new TabPage("풋프린트 편집기") { Controls = { footprintEditor } };
            editorTab.TabPages.AddRange([tabSchEditor, tabPcbEditor, _pcb3DTab, tabGerber, tabBom, tabSymbol, tabFootprint]);
            centerPanel.Controls.Add(editorTab);

            // ── 오른쪽 레이어 패널 (_pcbCanvas 생성 후에 Attach)
            _pcbLayerPanel = new PcbLayerPanel { Dock = DockStyle.Fill };
            _pcbLayerPanel.Attach(_pcbCanvas);
            _pcbLayerPanel.AttachComponents(_pcbCanvas, BuildComponentLocations, OpenPcbComponent);
            _pcbCanvas.RouteLayerChanged += (_, layer) => _pcbLayerPanel.SetRoutingActive(layer);
            _pcbLayerPanel.LayerSelected += (_, l) =>
            {
                _pcbCanvas.ActiveLayer = l;
                UpdateStatus($"레이어: {PcbLayerInfo.Name(l)}");
            };

            var workspace = new Panel { Dock = DockStyle.Fill, BackColor = Theme.BgSecondary };
            workspace.Controls.Add(centerPanel);
            _schematicPanel = new SchematicSidePanel(_schCanvas);
            _schematicTool = new DockableTool(this, workspace, "회로도 도구", _schematicPanel);
            _schematicFilterTool = new DockableTool(this, workspace, "회로도 선택 필터", new SchematicFilterPanel(_schCanvas),
                ToolPosition.Bottom, rowSize: 84);
            _pcbTool = new DockableTool(this, workspace, "PCB 레이어 도구", _pcbLayerPanel);
            _pcb3DAppearanceTool = new DockableTool(this, workspace, "3D 모양", _pcb3D.AppearancePanel,
                ToolPosition.Right, sideSize: 285);
            _pcb3D.AppearanceToggleRequested += () =>
            {
                if (_pcb3DAppearanceTool.Position == ToolPosition.Hidden) _pcb3DAppearanceTool.RestoreHidden();
                else _pcb3DAppearanceTool.SetPosition(ToolPosition.Hidden);
            };
            _footprintLayerTool = new DockableTool(this, workspace, "풋프린트 레이어 도구", footprintEditor.LayerPanel!);
            _pcbPropertiesTool = new DockableTool(this, workspace, "PCB 속성", new PcbInspector(_pcbCanvas),
                ToolPosition.Left, sideSize: 235);
            _pcbFilterTool = new DockableTool(this, workspace, "PCB 선택 필터", new PcbFilterPanel(_pcbCanvas),
                ToolPosition.Bottom, rowSize: 112);
            _symbolFilterTool = new DockableTool(this, workspace, "심볼 선택 필터", symbolEditor.SelectionFilterPanel,
                ToolPosition.Bottom, rowSize: 144);
            _footprintFilterTool = new DockableTool(this, workspace, "풋프린트 선택 필터", footprintEditor.SelectionFilterPanel,
                ToolPosition.Bottom, rowSize: 112);

            _projectTool = new DockableTool(this, workspace, "프로젝트", leftSide,
                ToolPosition.Left, sideSize: 350, rowSize: 300);
            _projectTool.SetActive(true);
            Controls.Add(workspace);
            Controls.Add(AppStatusStrip);
            Controls.Add(menuStrip);

            // 초기 상태
            editorTab.SelectedIndexChanged += OnEditorTabChanged;
            editorTab.SelectedIndex = 0;
            OnEditorTabChanged(editorTab, EventArgs.Empty);
            AppStatusBar.Text = "준비";
        }

        private void BuildSchematicEditor(TabPage page)
        {
            var toolStrip = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(2), BackColor = Theme.BgTertiary };
            var tools = new FlowLayoutPanel
            {
                Dock = DockStyle.Right, Width = 96, FlowDirection = FlowDirection.TopDown,
                WrapContents = false, AutoScroll = true, Padding = new Padding(3), BackColor = Theme.BgSecondary
            };
            var captions = new ToolTip();
            tools.Disposed += (_, _) => captions.Dispose();
            var toolButtons = new List<(Button Button, SchTool Tool)>();

            var btnSample = new Button
            {
                Text = "샘플", Left = 630, Top = 4, Width = 55, Height = 26,
                FlatStyle = FlatStyle.Flat, Font = Theme.FontSmall,
                ForeColor = Theme.AccentPrimary, BackColor = Theme.BgTertiary
            };
            btnSample.FlatAppearance.BorderColor = Theme.BorderDefault;
            btnSample.Click += (_, _) =>
            {
                var sample = AddDocument(new DesignDocument(false, new SchSheet()));
                ActivateDocument(sample);
                _schCanvas.LoadSample();
                MarkChanged(sample, _schCanvas.Sheet);
                _schCanvas.ZoomFit();
            };
            toolStrip.Controls.Add(btnSample);
            var gridSettings = new Button { Text = "그리드 · 스냅", Width = 103, Height = 26,
                FlatStyle = FlatStyle.Flat, ForeColor = Theme.TextPrimary, BackColor = Theme.BgTertiary };
            gridSettings.Click += (_, _) => EditCanvasGrid(false);
            toolStrip.Controls.Add(gridSettings);


            // 캔버스
            _schCanvas = new SchematicCanvas { Dock = DockStyle.Fill };
            _schCanvas.EditSymbolGraphics = (symbol, library) => SettingsAction(() => EditPlacedSymbol(symbol, library));
            _schCanvas.LookupSymbolFootprint = (symbol, id) => _pcbCanvas?.Board.Footprints.FirstOrDefault(fp =>
                fp.Reference == symbol.Reference && fp.LibId[(fp.LibId.LastIndexOf(':') + 1)..] == id[(id.LastIndexOf(':') + 1)..]) ??
                _pcbCanvas?.Board.Footprints.FirstOrDefault(fp => fp.LibId == id);
            _schCanvas.ApplyGrid(CanvasGrid.Get("Schematic", 1.27f));
            _schCanvas.CursorMoved    += (_, pt) => AppStatusBar.Text = $"X={pt.X:F2}mm  Y={pt.Y:F2}mm";
            _schCanvas.StatusChanged  += (_, msg) => AppStatusBar.Text = msg;
            _schCanvas.SchematicChanged += (_, _) => MarkChanged(_activeSheet, _schCanvas.Sheet);

            void Tool(string icon, string title, SchTool? mode, Action? action = null)
            {
                var button = new Button
                {
                    Text = $"{icon}  {title}", Width = 86, Height = 33, TextAlign = ContentAlignment.MiddleLeft,
                    FlatStyle = FlatStyle.Flat, ForeColor = Theme.TextPrimary, BackColor = Theme.BgSecondary,
                    Font = Theme.FontSmall, Margin = new Padding(0, 0, 0, 2), AccessibleName = title
                };
                button.FlatAppearance.BorderColor = Theme.BorderSubtle;
                captions.SetToolTip(button, title);
                if (mode == SchTool.Select) button.BackColor = Theme.BgSelected;
                if (mode.HasValue) toolButtons.Add((button, mode.Value));
                button.Click += (_, _) =>
                {
                    _schCanvas.Focus();
                    if (action != null) action();
                    else if (mode.HasValue) _schCanvas.SetTool(mode.Value);
                    UpdateStatus($"도구 · {title}");
                };
                tools.Controls.Add(button);
            }


            _schCanvas.KeyDown += (_, e) =>
            {
                if (e.Modifiers != Keys.None || e.KeyCode is not (Keys.A or Keys.P)) return;
                e.SuppressKeyPress = true;
                ChooseSchematicSymbol(e.KeyCode == Keys.P);
            };
            Tool("↖", "선택", SchTool.Select);
            Tool("◇", "심볼", SchTool.Component, () => ChooseSchematicSymbol(false));
            Tool("⏚", "전원 심볼", SchTool.PowerSymbol, () => ChooseSchematicSymbol(true));
            Tool("╱", "배선 (W)", SchTool.Wire);
            Tool("━", "버스 (B)", SchTool.Bus);
            Tool("↘", "버스 접속", SchTool.BusEntry);
            Tool("×", "미연결", SchTool.NoConnect);
            Tool("●", "접합점", SchTool.Junction);
            Tool("A", "라벨", SchTool.Label);
            Tool("▷", "전역 라벨", SchTool.GlobalLabel);
            Tool("⬡", "계층 라벨", SchTool.HierarchicalLabel);
            Tool("T", "텍스트", SchTool.Text);
            Tool("□", "사각형", SchTool.GraphicRectangle);
            Tool("○", "원", SchTool.GraphicCircle);
            Tool("⌒", "원호", SchTool.GraphicArc);
            Tool("∿", "베지어", SchTool.GraphicBezier);
            Tool("╲", "그래픽 선", SchTool.GraphicLine);
            Tool("×", "삭제", SchTool.Delete);
            _schCanvas.ToolChanged += (_, _) =>
            {
                foreach (var (button, tool) in toolButtons)
                    button.BackColor = _schCanvas.CurrentTool == tool ? Theme.BgSelected : Theme.BgSecondary;
            };

            UseSchematicCommandIcons(toolStrip);
            UseSchematicToolbarIcons(tools);
            page.Controls.Add(_schCanvas);
            page.Controls.Add(tools);
            page.Controls.Add(toolStrip);
        }

        private void BuildPcbEditor(TabPage page)
        {
            // 도구 패널
            var toolStrip = new FlowLayoutPanel
            {
                Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Padding = new Padding(2), BackColor = Theme.BgTertiary
            };
            AddPcbTool(toolStrip, "선택",   PcbTool.Select,       0);
            AddPcbTool(toolStrip, "트랙",   PcbTool.Track,        70);
            AddPcbTool(toolStrip, "비아",   PcbTool.Via,         140);
            AddPcbTool(toolStrip, "그래픽",  PcbTool.GraphicLine, 210);
            AddPcbTool(toolStrip, "외곽선", PcbTool.Outline,      280);
            AddPcbTool(toolStrip, "존",     PcbTool.Zone,        350);
            AddPcbTool(toolStrip, "텍스트", PcbTool.Text,        420);

            var btnFit = new Button { Text = "맞춤", Left = 500, Top = 4, Width = 44, Height = 26,
                FlatStyle = FlatStyle.Flat, Font = Theme.FontSmall, ForeColor = Theme.TextPrimary, BackColor = Theme.BgTertiary };
            btnFit.FlatAppearance.BorderColor = Theme.BorderDefault;
            btnFit.Click += (_, _) => _pcbCanvas.ZoomFit();
            toolStrip.Controls.Add(btnFit);

            var btnFill = new Button { Text = "DRC", Left = 550, Top = 4, Width = 70, Height = 26,
                FlatStyle = FlatStyle.Flat, Font = Theme.FontSmall, ForeColor = Theme.AccentPrimary, BackColor = Theme.BgTertiary };
            btnFill.FlatAppearance.BorderColor = Theme.BorderDefault;
            btnFill.Click += tsmiRunDrc_Click;
            toolStrip.Controls.Add(btnFill);

            var btnSample = new Button { Text = "샘플", Left = 626, Top = 4, Width = 55, Height = 26,
                FlatStyle = FlatStyle.Flat, Font = Theme.FontSmall, ForeColor = Theme.AccentPrimary, BackColor = Theme.BgTertiary };
            btnSample.FlatAppearance.BorderColor = Theme.BorderDefault;
            btnSample.Click += (_, _) =>
            {
                var sample = AddDocument(new DesignDocument(true, new PcbBoard()));
                ActivateDocument(sample);
                _pcbCanvas.LoadSample();
                MarkChanged(sample, _pcbCanvas.Board);
                _pcbCanvas.ZoomFit();
            };
            toolStrip.Controls.Add(btnSample);
            var gridSettings = new Button { Text = "그리드 · 스냅", Width = 103, Height = 26,
                FlatStyle = FlatStyle.Flat, ForeColor = Theme.TextPrimary, BackColor = Theme.BgTertiary };
            gridSettings.Click += (_, _) => EditCanvasGrid(true);
            toolStrip.Controls.Add(gridSettings);


            // 캔버스
            _pcbCanvas = new PcbCanvas { Dock = DockStyle.Fill };
            var setup = new Button { Text = "⚙ 기판 설정", AutoSize = true, Height = 26,
                FlatStyle = FlatStyle.Flat, ForeColor = Theme.TextPrimary, BackColor = Theme.BgTertiary };
            setup.Click += (_, _) => EditPcbBoardSetup();
            toolStrip.Controls.Add(setup);
            AddPcbViewButtons(toolStrip);
            _pcbCanvas.ApplyGrid(CanvasGrid.Get("PCB", .25f));
            _pcbCanvas.CursorMoved   += (_, pt) => AppStatusBar.Text = $"X={pt.X:F2}mm  Y={pt.Y:F2}mm";
            _pcbCanvas.StatusChanged += (_, msg) => AppStatusBar.Text = msg;
            _pcbCanvas.ZoneRefillRequested += RefillPcbZones;
            _pcbCanvas.BoardChanged  += (_, _)   => MarkChanged(_activeBoard, _pcbCanvas.Board);
            _pcbCanvas.RoutingSizeSettingsChanged += (_, _) =>
            {
                try { PcbBoardSettings.PersistRoutingSizes(_pcbCanvas.Board, _activeBoard?.Path); }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException or
                    InvalidDataException or System.Text.Json.JsonException)
                {
                    MessageBox.Show(this, $"배선·비아 설정을 파일에 저장하지 못했습니다.\n{error.Message}",
                        "라우팅 프리셋 저장", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            };

            var routingToolbar = new PcbRoutingToolbar(_pcbCanvas, ShowFootprintChooser, () =>
            {
                if (_pcbPicker.Parent is TabPage libraryPage && libraryPage.Parent is TabControl libraryTabs)
                    libraryTabs.SelectedTab = libraryPage;
                _pcbPicker.SelectNextControl(null, true, true, true, true);
            });
            UsePcbToolbarIcons(toolStrip);
            page.Controls.Add(_pcbCanvas);
            page.Controls.Add(routingToolbar);
            page.Controls.Add(toolStrip);


        }

        private void AddPcbPlacementMenu()
        {
            var placement = new ToolStripMenuItem("배치(&P)");
            var ctrlShift = Keys.Control | Keys.Shift;
            ToolStripMenuItem Entry(ToolStripItemCollection parent, string name, string icon, Keys keys, Action? action)
            {
                var picture = PcbCanvas.PlacementIcon(icon);
                var item = new ToolStripMenuItem(name, picture) { Enabled = action != null };
                item.Disposed += (_, _) => picture.Dispose();
                if (action != null)
                {
                    item.ShortcutKeys = keys;
                    item.Click += (_, _) => { if (_editorTabs.SelectedIndex == 1) action(); };
                }
                parent.Add(item);
                return item;
            }
            void Tool(string name, string icon, PcbTool tool, Keys keys = Keys.None) =>
                Entry(placement.DropDownItems, name, icon, keys, () => _pcbCanvas.BeginPlacement(tool));
            void Unavailable(string name, string icon, params string[] children)
            {
                var parent = Entry(placement.DropDownItems, name, icon, Keys.None, null);
                foreach (var child in children) Entry(parent.DropDownItems, child, icon, Keys.None, null);
                if (children.Length > 0) parent.Enabled = true;
            }
            Entry(placement.DropDownItems, "풋프린트 배치", "footprint", Keys.Control | Keys.F2, () =>
            {
                ShowFootprintChooser();
            });
            Tool("비아 배치", "via", PcbTool.Via, ctrlShift | Keys.X);
            Tool("채움 영역 그리기", "zone", PcbTool.Zone, ctrlShift | Keys.Z);
            Tool("규칙 영역 그리기", "rule", PcbTool.RuleArea, ctrlShift | Keys.K);
            Unavailable("마이크로파 도형 그리기", "curve", "갭", "스텁", "아크 스텁", "사용자 도형");
            placement.DropDownItems.Add(new ToolStripSeparator());
            Tool("선 그리기", "line", PcbTool.GraphicLine, ctrlShift | Keys.L);
            Tool("원호 그리기", "arc", PcbTool.GraphicArc, ctrlShift | Keys.A);
            Tool("사각형 그리기", "rect", PcbTool.GraphicRectangle);
            Tool("원 그리기", "circle", PcbTool.GraphicCircle, ctrlShift | Keys.C);
            Tool("다각형 그리기", "polygon", PcbTool.GraphicPolygon, ctrlShift | Keys.P);
            Tool("베지어 곡선 그리기", "curve", PcbTool.GraphicBezier, ctrlShift | Keys.B);
            Unavailable("참조 이미지 배치", "image");
            Tool("텍스트 그리기", "text", PcbTool.Text, ctrlShift | Keys.T);
            Unavailable("텍스트 상자 그리기", "textBox");
            Unavailable("표 그리기", "table");
            Unavailable("점 배치", "origin");
            Unavailable("바코드 추가", "barcode");
            placement.DropDownItems.Add(new ToolStripSeparator());
            Unavailable("치수 그리기", "dimension", "정렬 치수", "직교 치수", "반지름 치수", "리더", "중심 마크");
            placement.DropDownItems.Add(new ToolStripSeparator());
            Unavailable("보드 특성 추가", "textBox");
            Unavailable("스택업 테이블 추가", "table");
            placement.DropDownItems.Add(new ToolStripSeparator());
            Tool("드릴/배치 파일 원점", "origin", PcbTool.DrillOrigin);
            Entry(placement.DropDownItems, "드릴 원점 재설정", "origin", Keys.None, () => _pcbCanvas.ChangePlacementOrigin(false, default));
            Tool("그리드 원점", "grid", PcbTool.GridOrigin);
            Entry(placement.DropDownItems, "그리드 원점 재설정", "grid", Keys.None, () => _pcbCanvas.ChangePlacementOrigin(true, default));
            placement.DropDownItems.Add(new ToolStripSeparator());
            Unavailable("풋프린트 자동 배치", "footprint", "선택한 풋프린트 자동 배치", "보드 밖 풋프린트 자동 배치");

            menuStrip.Items.Insert(menuStrip.Items.IndexOf(tsmiPlace), placement);
            void UpdateVisibility()
            {
                bool pcb = _editorTabs.SelectedIndex == 1;
                tsmiPlace.Visible = !pcb;
                placement.Visible = pcb;
                placement.Enabled = pcb;
            }
            _editorTabs.SelectedIndexChanged += (_, _) => UpdateVisibility();
            UpdateVisibility();
        }

        private void AddRoutingMenu()
        {
            var routing = new ToolStripMenuItem("배선하기(&U)");
            void Command(string title, string icon, string shortcut, Action? action)
            {
                var image = PcbCanvas.RouteIcon(icon);
                var item = new ToolStripMenuItem(title, image) { ShortcutKeyDisplayString = shortcut,
                    Enabled = action != null };
                item.Disposed += (_, _) => image.Dispose();
                if (action != null) item.Click += (_, _) => action();
                routing.DropDownItems.Add(item);
            }
            Command("레이어 쌍 설정…", "layer", "", _pcbCanvas.EditRouteLayerPair);
            Command("레이어 쌍 프리셋 순환", "layer", "Ctrl+Shift+V", _pcbCanvas.CycleRouteLayerPairPreset);
            routing.DropDownItems.Add(new ToolStripSeparator());
            Command("단선 배선", "corner", "Shift+W", _pcbCanvas.BeginTrackTool);
            Command("차동 쌍 라우트", "pair", "6", null);
            routing.DropDownItems.Add(new ToolStripSeparator());
            Command("단선 배선의 길이 조정", "tune", "7", null);
            Command("차동 쌍의 길이 조정", "tune", "8", null);
            Command("차동 쌍의 왜곡 조정", "tune", "9", null);
            routing.DropDownItems.Add(new ToolStripSeparator());
            Command("비아 크기 선택…", "via", "Shift+V", _pcbCanvas.ChooseViaSizes);
            Command("대화형 라우터 설정…", "settings", "Ctrl+<", _pcbCanvas.RouteSettings);
            menuStrip.Items.Insert(menuStrip.Items.IndexOf(tsmiTools), routing);
            void UpdateVisibility() => routing.Visible = _editorTabs.SelectedIndex == 1;
            _editorTabs.SelectedIndexChanged += (_, _) => UpdateVisibility();
            UpdateVisibility();
        }


        private void AddPcbViewButtons(FlowLayoutPanel toolbar)
        {
            CheckBox Toggle(string label, bool initial, Action<bool> set)
            {
                var button = new CheckBox { Text = label, Checked = initial, AutoSize = true,
                    Height = 26, Appearance = Appearance.Button, FlatStyle = FlatStyle.Flat,
                    BackColor = initial ? Theme.BgSelected : Theme.BgTertiary, ForeColor = Theme.TextPrimary };
                button.CheckedChanged += (_, _) =>
                {
                    set(button.Checked);
                    button.BackColor = button.Checked ? Theme.BgSelected : Theme.BgTertiary;
                    _pcbCanvas.Invalidate();
                };
                toolbar.Controls.Add(button);
                return button;
            }
            _netNamesToggle = Toggle("넷 이름", _pcbCanvas.ShowNetNames, value => _pcbCanvas.ShowNetNames = value);
            Toggle("배선 윤곽", _pcbCanvas.TrackOutline, value => _pcbCanvas.TrackOutline = value);
            Toggle("동판 존 윤곽", _pcbCanvas.ZoneOutline, value => _pcbCanvas.ZoneOutline = value);
            var flip = Toggle("Bottom (Ctrl+F)", _pcbCanvas.BottomView, value =>
            {
                if (_pcbCanvas.BottomView != value) _pcbCanvas.FlipBoardView();
            });
            _pcbCanvas.ViewChanged += (_, _) => flip.Checked = _pcbCanvas.BottomView;
            Toggle("좌우 반전", false, _ => _pcbCanvas.MirrorView(horizontal: true));
            Toggle("상하 반전", false, _ => _pcbCanvas.MirrorView(horizontal: false));
            var rotate = new Button { Text = "보기 90° 회전", AutoSize = true, Height = 26,
                FlatStyle = FlatStyle.Flat, BackColor = Theme.BgTertiary, ForeColor = Theme.TextPrimary };
            rotate.Click += (_, _) => _pcbCanvas.RotateView();
            toolbar.Controls.Add(rotate);
        }

        private void AddPcbTool(Panel p, string label, PcbTool tool, int x)
        {
            var btn = new Button
            {
                Text = label, Left = x + 4, Top = 4, Width = 62, Height = 26,
                FlatStyle = FlatStyle.Flat, Font = Theme.FontSmall,
                ForeColor = Theme.TextPrimary, BackColor = Theme.BgSecondary, Tag = tool
            };
            btn.FlatAppearance.BorderColor = Theme.BorderDefault;
            btn.Click += (_, _) =>
            {
                _pcbCanvas.SetTool(tool);
                _pcbCanvas.Focus();
                foreach (Control c in p.Controls)
                    if (c is Button b) b.BackColor = (b.Tag is PcbTool t && t == tool)
                        ? Theme.BgSelected : Theme.BgSecondary;
                AppStatusBar.Text = $"도구: {label}";
            };
            p.Controls.Add(btn);
        }

        // ════════════════════════════════════════════════
        // 이벤트
        // ════════════════════════════════════════════════
        private void OnSymbolSelected(object? s, SchSymbolDef def)
        {
            _editorTabs.SelectedIndex = 0;
            _schCanvas.StartPlaceSymbol(def);
            AppStatusBar.Text = $"배치: {def.Name} — 캔버스 클릭으로 배치";
        }

        private void OnFootprintSelected(object? s, PcbFootprint fp)
        {
            _editorTabs.SelectedIndex = 1;
            _pcbCanvas.StartPlaceFootprint(fp);
            AppStatusBar.Text = $"배치: {fp.LibId} — 클릭으로 배치, Esc 취소";
        }

        private void OnEditorTabChanged(object? s, EventArgs e)
        {
            bool pcbActive = _editorTabs.SelectedIndex == 1;
            _schematicTool.SetActive(_editorTabs.SelectedIndex == 0);
            _schematicFilterTool.SetActive(_editorTabs.SelectedIndex == 0);
            _pcbTool.SetActive(pcbActive);
            _pcbPropertiesTool.SetActive(pcbActive);
            _pcbFilterTool.SetActive(pcbActive);
            _symbolFilterTool.SetActive(_editorTabs.SelectedIndex == SymbolTabIndex);
            _footprintFilterTool.SetActive(_editorTabs.SelectedIndex == FootprintTabIndex);
            _footprintLayerTool.SetActive(_editorTabs.SelectedIndex == FootprintTabIndex);
            bool threeDimensional = _editorTabs.SelectedTab == _pcb3DTab;
            _pcb3DAppearanceTool.SetActive(threeDimensional);
            _pcb3D.SetActive(threeDimensional);
            bool libraryActive = _editorTabs.SelectedTab?.Controls.OfType<LibraryEditor>().FirstOrDefault() is { };
            _projectTool.SetActive(!libraryActive && !threeDimensional);
            if (_editorTabs.SelectedTab?.Controls.OfType<LibraryEditor>().FirstOrDefault() is { } library)
            {
                string? projectFile = _activeBoard?.Path ?? _activeSheet?.Path;
                library.InitializeLibrary(Path.GetDirectoryName(projectFile));
            }
            if (_editorTabs.SelectedIndex == BomTabIndex && _activeBoard != null)
                _bomView.SetBoard((PcbBoard)_activeBoard.Model, DocumentName(_activeBoard));
            CrossProbeAfterTabChange(_editorTabs.SelectedIndex);

        }

        // ════════════════════════════════════════════════
        // 메뉴 핸들러
        // ════════════════════════════════════════════════
        private void InitializeDrafts()
        {
            _schematicBranch.Nodes.Clear();
            _pcbBranch.Nodes.Clear();
            _activeSheet = AddDocument(new DesignDocument(false, new SchSheet()));
            _activeBoard = AddDocument(new DesignDocument(true, new PcbBoard()));
            _schCanvas.SetSheet((SchSheet)_activeSheet.Model);
            _pcbCanvas.SetBoard((PcbBoard)_activeBoard.Model);
            AppTreeView.SelectedNode = _activeSheet.Node;
            UpdateTitle();
        }

        private bool ConfirmDiscard()
        {
            if (!Documents.Any(document => document.Dirty)) return true;
            return MessageBox.Show(this, "저장하지 않은 프로젝트 문서가 있습니다. 변경사항을 버릴까요?",
                "프로젝트 문서", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes;
        }

        private void tsmiNew_Click(object? s, EventArgs e)
        {
            if (!ConfirmDiscard()) return;
            InitializeDrafts();
            _editorTabs.SelectedIndex = 0;
        }

        private void tsmiOpen_Click(object? s, EventArgs e) => OpenDocuments();

        private async void OpenDocuments(bool? pcb = null)
        {
            using var dialog = new OpenFileDialog
            {
                Title = "프로젝트에 KiCad 파일 추가",
                Multiselect = true,
                Filter = pcb switch
                {
                    true => "KiCad PCB (*.kicad_pcb)|*.kicad_pcb",
                    false => "KiCad 회로도 (*.kicad_sch)|*.kicad_sch",
                    null => "KiCad 회로도 및 PCB (*.kicad_sch;*.kicad_pcb)|*.kicad_sch;*.kicad_pcb"
                }
            };
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            var failures = new List<string>();
            var files = dialog.FileNames;
            for (int i = 0; i < files.Length; i++)
            {
                var path = files[i];
                try { await OpenDocument(path, batch: files.Length > 1 ? $" ({i + 1}/{files.Length})" : ""); }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
                { failures.Add($"{Path.GetFileName(path)} · {error.Message}"); }
            }
            if (failures.Count > 0)
                MessageBox.Show(this, string.Join(Environment.NewLine, failures), "파일 열기", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }

        private async Task OpenDocument(string path, bool remember = true, string batch = "")
        {
            var document = Documents.FirstOrDefault(item =>
                string.Equals(item.Path, path, StringComparison.OrdinalIgnoreCase));
            if (document == null)
            {
                bool pcb = path.EndsWith(".kicad_pcb", StringComparison.OrdinalIgnoreCase);
                if (!pcb && !path.EndsWith(".kicad_sch", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("지원하는 파일은 .kicad_sch와 .kicad_pcb입니다.");
                await ReadDocumentFile(path, pcb, "열기" + batch, model =>
                    ActivateDocument(AddDocument(new DesignDocument(pcb, model, path))));
            }
            else ActivateDocument(document);
            if (remember) RememberDesignerFile(path);
        }

        private DesignDocument AddDocument(DesignDocument document)
        {
            if (document.Path == null && document.Model is PcbBoard board)
                PcbBoardSettings.LoadDraftRoutingSizes(board);
            var branch = document.IsPcb ? _pcbBranch : _schematicBranch;
            var node = new TreeNode { Tag = document };
            document.Node = node;
            branch.Nodes.Add(node);
            UpdateNode(document);
            branch.Expand();
            return document;
        }

        private void ActivateDocument(DesignDocument document)
        {
            if (document.IsPcb)
            {
                _activeBoard = document;
                if (!ReferenceEquals(_pcbCanvas.Board, document.Model)) _pcbCanvas.SetBoard((PcbBoard)document.Model);
                _editorTabs.SelectedIndex = 1;
            }
            else
            {
                _activeSheet = document;
                if (!ReferenceEquals(_schCanvas.Sheet, document.Model)) _schCanvas.SetSheet((SchSheet)document.Model);
                _editorTabs.SelectedIndex = 0;
            }
            AppTreeView.SelectedNode = document.Node;
            UpdateTitle();
        }

        private void MarkChanged(DesignDocument document, object model)
        {
            document.Model = model;
            document.Dirty = true;
            UpdateNode(document);
            UpdateTitle();
        }

        private static void UpdateNode(DesignDocument document)
        {
            if (document.Node == null) return;
            document.Node.Text = DocumentName(document) + (document.Dirty ? " *" : "");
            document.Node.ToolTipText = document.Path ?? "저장되지 않은 문서";
            document.Node.ImageKey = document.Node.SelectedImageKey =
                (document.IsPcb ? "pcb" : "schematic") + (document.Dirty ? "-dirty" : "");
        }

        private DesignDocument ActiveDocument => _editorTabs.SelectedIndex is 1 or BomTabIndex ||
            _editorTabs.SelectedTab == _pcb3DTab ? _activeBoard : _activeSheet;
        private void tsmiSave_Click(object? s, EventArgs e) => SaveDocument(ActiveDocument, saveAs: false);
        private void tsmiSaveAs_Click(object? s, EventArgs e) => SaveDocument(ActiveDocument, saveAs: true);

        private async void SaveDocument(DesignDocument document, bool saveAs) => await SaveDocumentAsync(document, saveAs);

        private async Task<bool> SaveDocumentAsync(DesignDocument document, bool saveAs)
        {
            var path = document.Path;
            if (saveAs || path == null)
            {
                using var dialog = new SaveFileDialog
                {
                    Title = "프로젝트 문서 저장",
                    Filter = document.IsPcb ? "KiCad PCB (*.kicad_pcb)|*.kicad_pcb" : "KiCad 회로도 (*.kicad_sch)|*.kicad_sch",
                    FileName = path == null ? document.DraftName ?? (document.IsPcb ? "board.kicad_pcb" : "schematic.kicad_sch") : Path.GetFileName(path)
                };
                if (dialog.ShowDialog(this) != DialogResult.OK) return false;
                path = dialog.FileName;
            }
            if (Documents.Any(item => item != document && string.Equals(item.Path, path, StringComparison.OrdinalIgnoreCase)))
            {
                MessageBox.Show(this, "같은 경로의 문서가 이미 프로젝트에 열려 있습니다.", "문서 저장");
                return false;
            }
            try
            {
                await WriteDocumentFile(path, document.Model, "저장", backup: true, () =>
                {
                    document.Path = path;
                    document.Dirty = false;
                    UpdateNode(document);
                    UpdateTitle();
                    RememberDesignerFile(path);
                });
                return true;
            }
            catch (Exception error) when (IsDocumentFileError(error))
            { MessageBox.Show(this, error.Message, "문서 저장"); return false; }
        }

        private void EditCanvasGrid(bool pcb)
        {
            var current = pcb ? _pcbCanvas.GridSettings : _schCanvas.GridSettings;
            if (CanvasGrid.Edit(this, pcb ? "PCB" : "Schematic", current) is not { } grid) return;
            if (pcb) _pcbCanvas.ApplyGrid(grid); else _schCanvas.ApplyGrid(grid);
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == (Keys.Alt | Keys.D3) && (_editorTabs.SelectedIndex == 1 || _editorTabs.SelectedTab == _pcb3DTab))
            {
                ShowPcbThreeDimensionalView();
                return true;
            }
            if (_editorTabs.SelectedTab == _pcb3DTab && _pcb3D.HandleShortcut(keyData)) return true;
            if (_editorTabs.SelectedTab?.Controls.OfType<LibraryEditor>().FirstOrDefault() is { } library &&
                library.HandleShortcut(keyData)) return true;
            if (keyData == (Keys.Control | Keys.Oemcomma))
            {
                SettingsAction(EditDesignerPreferences);
                return true;
            }
            if (_pcbCanvas.ContainsFocus && _pcbCanvas.ProcessRouteKey(keyData)) return true;
            if (_editorTabs.SelectedIndex == 1 && keyData == Keys.Escape && _pcbCanvas.ClearNetHighlight())
                return true;
            if (_editorTabs.SelectedIndex == 1 && keyData == (Keys.Control | Keys.Tab))
            {
                _pcbLayerPanel.CyclePreset();
                return true;
            }
            if (_pcbCanvas.ContainsFocus && keyData == Keys.Home) { _pcbCanvas.ZoomFit(); return true; }
            if (_pcbCanvas.ContainsFocus && keyData == (Keys.Control | Keys.Home)) { _pcbCanvas.FitItems(false); return true; }
            if (AppTreeView.ContainsFocus && ProcessProjectKey(keyData)) return true;
            if (_pcbCanvas.ContainsFocus)
            {
                switch (keyData)
                {
                    case Keys.Control | Keys.X: _pcbCanvas.CopyPcbSelection(true); return true;
                    case Keys.Control | Keys.C: _pcbCanvas.CopyPcbSelection(false); return true;
                    case Keys.Control | Keys.V: _pcbCanvas.PastePcbSelection(); return true;
                    case Keys.Control | Keys.Z: _pcbCanvas.Undo(); return true;
                    case Keys.Control | Keys.Y: _pcbCanvas.Redo(); return true;
                }
            }
            if (_schCanvas.ContainsFocus && keyData == (Keys.Control | Keys.C)) { _schCanvas.CopyWires(); return true; }
            if (_schCanvas.ContainsFocus && keyData == (Keys.Control | Keys.V)) { _schCanvas.BeginPasteWires(); return true; }
            if (_schCanvas.ContainsFocus || _pcbCanvas.ContainsFocus)
            {
                if (keyData == Keys.Space)
                {
                    if (_pcbCanvas.ContainsFocus) _pcbCanvas.RotateSelectionOrRoute();
                    else _schCanvas.RotateSelectionOrRoute();
                    return true;
                }
                if (keyData == Keys.Delete)
                {
                    DeleteSelection();
                    return true;
                }
                if (keyData == (Keys.Control | Keys.A))
                {
                    if (_pcbCanvas.ContainsFocus) _pcbCanvas.SelectAllItems();
                    else _schCanvas.SelectAllItems();
                    return true;
                }
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        private void ShowPcbThreeDimensionalView()
        {
            _editorTabs.SelectedTab = _pcb3DTab;
            _pcb3D.FocusCanvas();
        }

        private void DeleteSelection()
        {
            if (AppTreeView.ContainsFocus) RemoveProjectFile(recycle: false);
            else if (_editorTabs.SelectedIndex == 1) _pcbCanvas.DeleteSelected();
            else _schCanvas.DeleteSelected();
        }

        private void tsmiExit_Click(object? s, EventArgs e) => Close();

        private void SetPcbPaper()
        {
            var board = _pcbCanvas.Board;
            using var form = new ThemedDialog { Text = "PCB 용지 설정", ClientSize = new Size(330, 145),
                StartPosition = FormStartPosition.CenterParent, FormBorderStyle = FormBorderStyle.FixedDialog,
                MinimizeBox = false, MaximizeBox = false, BackColor = Theme.BgPrimary, ForeColor = Theme.TextPrimary };
            var paper = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Left = 20, Top = 18, Width = 168 };
            paper.Items.AddRange(["A0", "A1", "A2", "A3", "A4", "A5", "USLetter", "USLegal", "USLedger", "A", "B", "C", "D", "E"]);
            if (!paper.Items.Contains(board.Paper)) paper.Items.Add(board.Paper);
            paper.SelectedItem = board.Paper;
            var portrait = new CheckBox { Text = "세로 방향", Checked = board.Portrait, Left = 20, Top = 58, AutoSize = true };
            var ok = new Button { Text = "적용", DialogResult = DialogResult.OK, Left = 150, Top = 103 };
            var cancel = new Button { Text = "취소", DialogResult = DialogResult.Cancel, Left = 235, Top = 103 };
            form.Controls.AddRange([paper, portrait, ok, cancel]);
            form.AcceptButton = ok;
            form.CancelButton = cancel;
            if (form.ShowDialog(this) != DialogResult.OK || paper.SelectedItem is not string size) return;
            board.Paper = size;
            board.Portrait = portrait.Checked;
            _editorTabs.SelectedIndex = 1;
            _pcbCanvas.NotifyBoardUpdated();
        }

        private void tsmiZoomFit_Click(object? s, EventArgs e)
        {
            _schCanvas.ZoomFit();
            _pcbCanvas.ZoomFit();
        }

        private async void UpdatePcbFromSchematic(object? sender, EventArgs e)
        {
            var sheet = _activeSheet;
            var board = _activeBoard;
            var openSheets = Documents.Where(d => !d.IsPcb && d.Dirty && d.Path != null)
                .ToDictionary(d => d.Path!, d => (SchSheet)d.Model, StringComparer.OrdinalIgnoreCase);
            Enabled = false;
            UseWaitCursor = true;
            try
            {
                var result = await SchematicBoardSync.UpdateAsync((SchSheet)sheet.Model, sheet.Path,
                    (PcbBoard)board.Model, path => openSheets.GetValueOrDefault(path));
                ActivateDocument(board);
                if (result.Added + result.Updated > 0) _pcbCanvas.NotifyBoardUpdated();
                string summary = $"풋프린트 {result.Added}개 추가, {result.Updated}개 갱신";
                UpdateStatus(summary);
                if (result.Issues.Count > 0)
                    summary += Environment.NewLine + Environment.NewLine + string.Join(Environment.NewLine, result.Issues.Take(16)) +
                        (result.Issues.Count > 16 ? $"{Environment.NewLine}외 {result.Issues.Count - 16}개" : "");
                MessageBox.Show(this, summary, "회로도에서 PCB 업데이트", MessageBoxButtons.OK,
                    result.Issues.Count > 0 ? MessageBoxIcon.Warning : MessageBoxIcon.Information);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException
                or System.ComponentModel.Win32Exception or System.Xml.XmlException)
            {
                MessageBox.Show(this, error.Message, "회로도에서 PCB 업데이트", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                UseWaitCursor = false;
                Enabled = true;
            }
        }

        private void EditPcbBoardSetup(string? initialPage = null)
        {
            _editorTabs.SelectedIndex = 1;
            string? previous = _pcbCanvas.Board.ProjectSettings;
            using var dialog = new PcbBoardSetupDialog(_pcbCanvas.Board, initialPage);
            if (dialog.ShowDialog(this) == DialogResult.OK)
            {
                _pcbCanvas.NotifyBoardUpdated();
                _pcbCanvas.RefreshBoardRoutingSizes(previous);
                UpdateStatus("기판 설정 적용됨");
            }
        }

        private async void RefillPcbZones(object? sender, EventArgs e)
        {
            var document = _activeBoard;
            var board = (PcbBoard)document.Model;
            if (!board.Zones.Any(zone => zone.IsCopperZone)) return;
            _editorTabs.SelectedIndex = 1;
            Enabled = false;
            UseWaitCursor = true;
            try
            {
                var refilled = await PcbZoneRefill.RunAsync(PcbFileIo.Serialize(board), document.Path, board);
                _pcbCanvas.ApplyZoneFills(refilled);
                UpdateStatus("동판 채우기 완료");
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or
                InvalidDataException or System.ComponentModel.Win32Exception or ArgumentException)
            {
                MessageBox.Show(this, error.Message, "동판 다시 채우기", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally { Enabled = true; UseWaitCursor = false; }
        }

        private void tsmiRunDrc_Click(object? s, EventArgs e)
        {
            _editorTabs.SelectedIndex = 1;
            using var dlg = new DrcDialog(_pcbCanvas.Board);
            dlg.ShowDialog(this);
        }

        private void tsmiGerber_Click(object? s, EventArgs e)
        {
            _editorTabs.SelectedIndex = 1;
            using var dlg = new GerberDialog(_pcbCanvas.Board);
            dlg.ShowDialog(this);
        }

        private void tsmiAbout_Click(object? s, EventArgs e)
        {
            using var dialog = new StartupSplash(about: true);
            dialog.ShowDialog(this);
        }

        // ════════════════════════════════════════════════
        // 프로젝트 트리
        // ════════════════════════════════════════════════
        private void BuildProjectTree()
        {
            InstallProjectTreeIcons();
            var root = new TreeNode("KiCad 프로젝트") { ImageKey = "project", SelectedImageKey = "project" };
            _schematicBranch = new TreeNode("회로도 (Schematic)") { ImageKey = "folder", SelectedImageKey = "folder" };
            _pcbBranch = new TreeNode("PCB") { ImageKey = "folder", SelectedImageKey = "folder" };
            root.Nodes.AddRange([_schematicBranch, _pcbBranch]);
            AppTreeView.Nodes.Add(root);
            AppTreeView.ShowNodeToolTips = true;
            AppTreeView.NodeMouseDoubleClick += (_, e) =>
            {
                if (e.Node?.Tag is DesignDocument document) ActivateDocument(document);
                else if (e.Node == _schematicBranch || e.Node == _pcbBranch) OpenDocuments(e.Node == _pcbBranch);
            };
            AppTreeView.KeyDown += (_, e) =>
            {
                if (e.KeyCode == Keys.Enter && AppTreeView.SelectedNode?.Tag is DesignDocument document)
                    ActivateDocument(document);
            };
            BuildProjectFileMenu();
            root.ExpandAll();
        }

        // ════════════════════════════════════════════════
        // 테마 & 스타일
        // ════════════════════════════════════════════════
        private void ApplyTheme()
        {
            BackColor = Theme.BgPrimary;
            ForeColor = Theme.TextPrimary;
            menuStrip.BackColor = Theme.BgTertiary;
            menuStrip.ForeColor = Theme.TextPrimary;
        }

        private void UpdateTitle()
        {
            if (_activeSheet == null || _activeBoard == null) return;
            Text = $"KiCad Designer — {_activeSheet.Node?.Text} / {_activeBoard.Node?.Text}";
        }

        private void UpdateStatus(string msg) => AppStatusBar.Text = msg;
    }
}

