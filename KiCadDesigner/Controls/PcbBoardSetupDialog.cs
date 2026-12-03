using System.Drawing.Drawing2D;
using System.Text.Json;
using System.Text.Json.Nodes;
using KiCadDesigner.PCB;

namespace KiCadDesigner.Controls;

internal sealed class PcbBoardSetupDialog : ThemedDialog
{
    private readonly PcbBoard _board;
    private readonly TreeView _tree = new() { Dock = DockStyle.Fill, HideSelection = false, ShowLines = false };
    private readonly Panel _body = new() { Dock = DockStyle.Fill };
    private readonly ImageList _icons = new() { ImageSize = new Size(22, 22), ColorDepth = ColorDepth.Depth32Bit };
    private readonly List<Action> _commit = [];
    private JsonObject _project = new();
    private string? _nativeSetup, _embedded, _customRules;
    private float _thickness, _mask, _paste, _pasteRatio;
    private int _copperCount;
    private bool _frontTent, _backTent;
    private readonly Dictionary<PcbLayer, string> _aliases = [];
    private readonly Dictionary<PcbLayer, string> _types = [];
    private string? _activePage;

    internal PcbBoardSetupDialog(PcbBoard board, string? initialPage = null)
    {
        _board = board;
        _activePage = initialPage;
        Text = "기판 설정";
        ClientSize = new(1060, 690);
        MinimumSize = new(790, 510);
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        BackColor = Theme.BgSecondary;
        ForeColor = Theme.TextPrimary;
        AutoScaleMode = AutoScaleMode.Font;
        foreach (var icon in new[] { "stack", "line", "rule", "via", "text", "file" })
            _icons.Images.Add(icon, MakeIcon(icon));
        _tree.ImageList = _icons;
        _tree.BackColor = Theme.BgPrimary;
        _tree.ForeColor = Theme.TextPrimary;
        _tree.ItemHeight = 27;

        var layout = new TableLayoutPanel { ColumnCount = 2, RowCount = 1, Dock = DockStyle.Fill };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 230));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.Controls.Add(_tree, 0, 0);
        layout.Controls.Add(_body, 1, 0);
        var buttons = new Panel { Dock = DockStyle.Bottom, Height = 49, Padding = new Padding(10), BackColor = Theme.BgTertiary };
        var import = new Button { Text = "다른 기판에서 설정 가져오기…", Dock = DockStyle.Left, AutoSize = true };
        var actions = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true, FlowDirection = FlowDirection.RightToLeft };
        var ok = new Button { Text = "확인", AutoSize = true };
        var cancel = new Button { Text = "취소", AutoSize = true, DialogResult = DialogResult.Cancel };
        actions.Controls.AddRange([cancel, ok]);
        buttons.Controls.Add(actions);
        buttons.Controls.Add(import);
        Controls.Add(layout);
        Controls.Add(buttons);
        AcceptButton = ok;
        CancelButton = cancel;

        _tree.AfterSelect += (_, e) =>
        {
            if (e.Node?.Tag is not Control page) return;
            if (_body.Controls.Count > 0) _body.Controls[0].Visible = false;
            _body.Controls.Clear();
            _body.Controls.Add(page);
            page.Visible = true;
            _activePage = e.Node.Text;
        };
        import.Click += (_, _) => Import();
        ok.Click += (_, _) => Apply();
        LoadDraft(board);
        BuildPages();
    }

    private void LoadDraft(PcbBoard source)
    {
        _project = PcbBoardSettings.Parse(source.ProjectSettings);
        _nativeSetup = source.NativeSetup;
        _embedded = source.EmbeddedFiles;
        _customRules = source.CustomDesignRules;
        _thickness = source.Thickness;
        _mask = source.MaskMargin;
        _paste = source.PasteMargin;
        _pasteRatio = source.PasteRatio;
        _frontTent = source.FrontViasTented;
        _backTent = source.BackViasTented;
        _copperCount = source.CopperStack().Count;
        _aliases.Clear();
        foreach (var (layer, alias) in source.UserLayerNames) _aliases.Add(layer, alias);
        _types.Clear();
        foreach (var (layer, type) in source.CopperLayerTypes) _types.Add(layer, type);
    }

    private void BuildPages()
    {
        foreach (TreeNode root in _tree.Nodes)
            foreach (TreeNode child in root.Nodes)
                if (child.Tag is Control control) control.Dispose();
        _tree.Nodes.Clear();
        _commit.Clear();
        var board = Group("보드 스택업", "stack");
        var text = Group("텍스트와 그래픽", "text");
        var rules = Group("디자인 규칙", "rule");
        var data = Group("보드 데이터", "file");
        Add(board, "기판 편집기 레이어", "stack", Layers);
        Add(board, "물리적 스택업", "stack", Stackup);
        Add(board, "보드 마감", "stack", Finish);
        Add(board, "솔더 마스크/페이스트", "via", Mask);
        Add(board, "영역 해칭 오프셋", "line", Hatch);
        Add(text, "기본값", "text", TextDefaults);
        Add(text, "서식", "line", Formatting);
        Add(text, "텍스트 변수", "text", Variables);
        Add(rules, "제약", "rule", Constraints);
        Add(rules, "사전 정의된 크기", "via", Sizes);
        Add(rules, "물방울모양", "via", panel =>
        {
            JsonEditor(panel, "물방울 옵션", PcbBoardSettings.Design(_project), "teardrop_options", new JsonArray());
            JsonEditor(panel, "물방울 매개변수", PcbBoardSettings.Design(_project), "teardrop_parameters", new JsonArray());
        });
        Add(rules, "길이 조정 패턴", "line", panel =>
            JsonEditor(panel, "길이 조정 패턴 매개변수", PcbBoardSettings.Design(_project), "tuning_pattern_settings", new JsonObject()));
        Add(rules, "튜닝 프로파일", "line", panel =>
            JsonEditor(panel, "시간 영역/튜닝 설정", _project, "time_domain_parameters", new JsonObject()));
        Add(rules, "넷 클래스", "rule", NetClasses);
        Add(rules, "컴포넌트 분류", "rule", panel =>
            JsonEditor(panel, "컴포넌트 분류 규칙", _project, "component_class_settings", new JsonObject()));
        Add(rules, "사용자 정의 규칙", "file", panel =>
        {
            var input = Editor(panel, "KiCad DRC 규칙 (.kicad_dru)", _customRules ?? "", 360);
            _commit.Add(() => { if (input.Modified) _customRules = PcbBoardSettings.ReadRules(input.Text); });
        });
        Add(rules, "위반 심각도", "rule", Severities);
        Add(data, "내장 파일", "file", panel =>
        {
            var editor = Editor(panel, "KiCad 내장 파일 블록", _embedded ?? "", 350);
            _commit.Add(() => { if (editor.Modified) _embedded = PcbFileIo.ValidateEmbedded(editor.Text); });
        });
        _tree.ExpandAll();
        _tree.SelectedNode = _tree.Nodes.Cast<TreeNode>().SelectMany(root => root.Nodes.Cast<TreeNode>())
            .First(node => node.Text == (_activePage ?? "제약"));
    }

    private TreeNode Group(string title, string icon)
    {
        var group = new TreeNode(title) { ImageKey = icon, SelectedImageKey = icon };
        _tree.Nodes.Add(group);
        return group;
    }

    private void Add(TreeNode group, string title, string icon, Action<FlowLayoutPanel> build)
    {
        var panel = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown,
            WrapContents = false, AutoScroll = true, Padding = new Padding(18, 12, 12, 12), BackColor = Theme.BgSecondary };
        Heading(panel, title, icon);
        build(panel);
        group.Nodes.Add(new TreeNode(title) { Tag = panel, ImageKey = icon, SelectedImageKey = icon });
    }

    private void Heading(FlowLayoutPanel panel, string title, string icon = "rule")
    {
        var row = new FlowLayoutPanel { Width = 650, Height = 35, Margin = new Padding(0, 4, 0, 6), WrapContents = false };
        row.Controls.Add(new PictureBox { Image = _icons.Images[icon], Size = new Size(24, 24) });
        row.Controls.Add(new Label { Text = title, AutoSize = true, Padding = new Padding(5, 3, 0, 0) });
        panel.Controls.Add(row);
    }

    private FlowLayoutPanel Row(FlowLayoutPanel panel, string label, string? icon = null)
    {
        var row = new FlowLayoutPanel { Width = 645, Height = 32, WrapContents = false, Margin = Padding.Empty };
        if (icon != null) row.Controls.Add(new PictureBox { Image = _icons.Images[icon], Size = new Size(25, 24) });
        row.Controls.Add(new Label { Text = label, Width = icon == null ? 237 : 206, Height = 27, TextAlign = ContentAlignment.MiddleLeft });
        panel.Controls.Add(row);
        return row;
    }

    private NumericUpDown Number(FlowLayoutPanel panel, string label, float value, decimal lower = 0,
        decimal upper = 10000, int digits = 4, string unit = "mm", string? icon = null)
    {
        var row = Row(panel, label, icon);
        var input = new NumericUpDown { Width = 143, DecimalPlaces = digits, Minimum = lower, Maximum = upper,
            Increment = digits == 0 ? 1 : 0.05m, Value = (decimal)Math.Clamp(value, (float)lower, (float)upper),
            AccessibleName = label };
        row.Controls.Add(input);
        row.Controls.Add(new Label { Text = unit, Width = 61, Height = 27, TextAlign = ContentAlignment.MiddleLeft });
        return input;
    }

    private CheckBox Toggle(FlowLayoutPanel panel, string label, bool value, string? icon = null)
    {
        var input = new CheckBox { Checked = value, AccessibleName = label };
        Row(panel, label, icon).Controls.Add(input);
        return input;
    }

    private void NumericSetting(FlowLayoutPanel panel, JsonObject section, string key, string label, float fallback,
        string icon = "line", bool integer = false)
    {
        var input = Number(panel, label, PcbBoardSettings.Number(section[key], fallback),
            digits: integer ? 0 : 4, unit: integer ? "" : "mm", icon: icon);
        _commit.Add(() => { if (integer) section[key] = (int)input.Value; else section[key] = input.Value; });
    }

    private void BoolSetting(FlowLayoutPanel panel, JsonObject section, string key, string label, bool fallback)
    {
        var input = Toggle(panel, label, PcbBoardSettings.Bool(section[key], fallback), "rule");
        _commit.Add(() => section[key] = input.Checked);
    }

    private void Constraints(FlowLayoutPanel panel)
    {
        var design = PcbBoardSettings.Design(_project);
        var rules = PcbBoardSettings.Rules(_project);
        Heading(panel, "구리");
        NumericSetting(panel, rules, "min_clearance", "최소 공간거리", _board.DesignRuleMinClearance);
        NumericSetting(panel, rules, "min_track_width", "최소 배선폭", .1f);
        NumericSetting(panel, rules, "min_connection", "최소 연결 너비", 0);
        NumericSetting(panel, rules, "min_via_annular_width", "최소 환형 폭", .1f, "via");
        NumericSetting(panel, rules, "min_via_diameter", "최소 비아 직경", .4f, "via");
        NumericSetting(panel, rules, "min_hole_clearance", "동박과 홀 사이 공간거리", .25f, "via");
        NumericSetting(panel, rules, "min_copper_edge_clearance", "동박과 모서리 사이 공간거리", .025f);
        Heading(panel, "홀", "via");
        NumericSetting(panel, rules, "min_through_hole_diameter", "최소 드릴 크기", .2f, "via");
        NumericSetting(panel, rules, "min_hole_to_hole", "홀 사이 공간거리", .254f, "via");
        Heading(panel, "마이크로 비아", "via");
        NumericSetting(panel, rules, "min_microvia_diameter", "최소 마이크로 비아 직경", .2f, "via");
        NumericSetting(panel, rules, "min_microvia_drill", "최소 마이크로 비아홀", .1f, "via");
        Heading(panel, "실크", "text");
        NumericSetting(panel, rules, "min_silk_clearance", "최소 객체 공간거리", 0);
        NumericSetting(panel, rules, "min_text_height", "최소 텍스트 높이", .8f, "text");
        NumericSetting(panel, rules, "min_text_thickness", "최소 텍스트 두께", .08f, "text");
        Heading(panel, "근사 및 영역 채움");
        NumericSetting(panel, rules, "max_error", "호/원 최대 허용 편차", .005f);
        BoolSetting(panel, design, "zones_allow_external_fillets", "영역 외곽 모따기 허용", false);
        NumericSetting(panel, rules, "min_resolved_spokes", "최소 열 분산 스포크 수", 2, "via", true);
        BoolSetting(panel, rules, "use_height_for_length_calcs", "스택업 높이를 배선 길이에 포함", true);
    }

    private void Layers(FlowLayoutPanel panel)
    {
        var count = Number(panel, "구리 레이어 수", _copperCount, 2, 32, 0, "", "stack");
        count.Increment = 2;
        var grid = Grid(panel, ["레이어", "이름", "유형"], 410);
        grid.AllowUserToAddRows = false;
        grid.AllowUserToDeleteRows = false;
        grid.Columns[0].ReadOnly = true;
        foreach (var layer in PcbLayerInfo.CopperLayers)
        {
            int row = grid.Rows.Add(PcbLayerInfo.Name(layer), _aliases.GetValueOrDefault(layer, ""), _types.GetValueOrDefault(layer, "signal"));
            grid.Rows[row].Tag = layer;
        }
        _commit.Add(() =>
        {
            grid.EndEdit();
            int value = (int)count.Value;
            if (value % 2 != 0 || value < _board.CopperStack(includeConfigured: false).Count)
                throw new InvalidDataException("구리 레이어 수는 짝수여야 하며 사용 중인 내부 레이어를 포함해야 합니다.");
            _copperCount = value;
            foreach (DataGridViewRow row in grid.Rows)
            {
                var layer = (PcbLayer)row.Tag!;
                string name = Convert.ToString(row.Cells[1].Value)?.Trim() ?? "";
                string type = Convert.ToString(row.Cells[2].Value)?.Trim() ?? "signal";
                if (type is not ("signal" or "power" or "mixed" or "jumper"))
                    throw new InvalidDataException("레이어 유형은 signal, power, mixed 또는 jumper입니다.");
                if (name.Length == 0) _aliases.Remove(layer); else _aliases[layer] = name;
                _types[layer] = type;
            }
        });
    }

    private void Stackup(FlowLayoutPanel panel)
    {
        var thickness = Number(panel, "기판 총 두께", _thickness, .01m, 100, icon: "stack");
        var stack = Editor(panel, "물리적 스택업 (KiCad 형식)", PcbFileIo.SetupSection(_nativeSetup, "stackup"), 330);
        _commit.Add(() =>
        {
            _thickness = (float)thickness.Value;
            if (stack.Modified) _nativeSetup = PcbFileIo.ReplaceSetupSection(_nativeSetup, "stackup", stack.Text);
        });
    }

    private void Finish(FlowLayoutPanel panel)
    {
        var options = PcbFileIo.ReadBoardFinish(_nativeSetup);
        var row = Row(panel, "구리 표면 마감", "stack");
        var material = new ComboBox { Width = 221, Text = options.Finish };
        material.Items.AddRange(["", "ENIG", "ENEPIG", "HASL", "Lead Free HASL", "OSP", "Immersion Silver", "Immersion Tin"]);
        row.Controls.Add(material);
        var castellated = Toggle(panel, "캐스텔레이션 패드", options.Castellated);
        var plating = Toggle(panel, "가장자리 도금", options.EdgePlating);
        var controlled = Toggle(panel, "유전체 제약", options.Dielectric);
        _commit.Add(() =>
        {
            if ((material.Text.Trim(), castellated.Checked, plating.Checked, controlled.Checked) != options)
                _nativeSetup = PcbFileIo.WriteBoardFinish(_nativeSetup, material.Text.Trim(),
                    castellated.Checked, plating.Checked, controlled.Checked);
        });
    }

    private void Mask(FlowLayoutPanel panel)
    {
        var mask = Number(panel, "마스크 확장", _mask, -100, 100, icon: "via");
        var paste = Number(panel, "페이스트 확장", _paste, -100, 100, icon: "via");
        var ratio = Number(panel, "페이스트 비율", _pasteRatio * 100, -100, 100, unit: "%");
        var front = Toggle(panel, "전면 비아 텐팅", _frontTent, "via");
        var back = Toggle(panel, "후면 비아 텐팅", _backTent, "via");
        var design = PcbBoardSettings.Rules(_project);
        NumericSetting(panel, design, "solder_mask_to_copper_clearance", "마스크와 동박 사이 공간거리", 0);
        _commit.Add(() =>
        {
            _mask = (float)mask.Value; _paste = (float)paste.Value; _pasteRatio = (float)ratio.Value / 100;
            _frontTent = front.Checked; _backTent = back.Checked;
        });
    }

    private void Hatch(FlowLayoutPanel panel)
    {
        var section = Editor(panel, "KiCad setup 블록 · 레이어별 해칭 설정",
            _nativeSetup ?? PcbFileIo.DefaultBoardSetup, 320);
        _commit.Insert(0, () =>
        {
            if (section.Modified) _nativeSetup = PcbFileIo.ValidateNativeSetup(section.Text);
        });
    }

    private void TextDefaults(FlowLayoutPanel panel)
    {
        var defaults = PcbBoardSettings.Object(PcbBoardSettings.Design(_project), "defaults");
        foreach (var (key, title) in new[] { ("silk", "실크"), ("copper", "구리"), ("fab", "제작"), ("other", "기타") })
        {
            Heading(panel, title, "text");
            NumericSetting(panel, defaults, key + "_line_width", "선 두께", .15f);
            NumericSetting(panel, defaults, key + "_text_size_h", "텍스트 너비", 1, "text");
            NumericSetting(panel, defaults, key + "_text_size_v", "텍스트 높이", 1, "text");
            NumericSetting(panel, defaults, key + "_text_thickness", "텍스트 선 두께", .15f, "text");
            BoolSetting(panel, defaults, key + "_text_italic", "기울임", false);
        }
        NumericSetting(panel, defaults, "board_outline_line_width", "기판 외곽선 두께", .05f);
        NumericSetting(panel, defaults, "courtyard_line_width", "코트야드 선 두께", .05f);
    }

    private void Formatting(FlowLayoutPanel panel)
    {
        var defaults = PcbBoardSettings.Object(PcbBoardSettings.Design(_project), "defaults");
        JsonEditor(panel, "치수 서식", defaults, "dimensions", new JsonObject());
        var (dash, gap) = PcbFileIo.DashRatios(_nativeSetup);
        var dashInput = Number(panel, "대시 길이", dash, .01m, 200, unit: "×");
        var gapInput = Number(panel, "대시 간격", gap, .01m, 200, unit: "×");
        _commit.Add(() => _nativeSetup = PcbFileIo.WriteDashRatios(_nativeSetup, (float)dashInput.Value, (float)gapInput.Value));
    }

    private void Variables(FlowLayoutPanel panel)
    {
        var grid = Grid(panel, ["이름", "값"], 410);
        if (_project["text_variables"] is JsonObject variables)
            foreach (var (key, value) in variables) grid.Rows.Add(key, value?.ToString() ?? "");
        _commit.Add(() =>
        {
            grid.EndEdit();
            var result = new JsonObject();
            foreach (DataGridViewRow row in grid.Rows)
            {
                if (row.IsNewRow) continue;
                string name = Convert.ToString(row.Cells[0].Value)?.Trim() ?? "";
                if (name.Length == 0 || name.Contains('$') || name.Contains('{') || name.Contains('}') || result.ContainsKey(name))
                    throw new InvalidDataException("텍스트 변수 이름이 비어 있거나 중복되었거나 잘못된 문자를 포함합니다.");
                result[name] = Convert.ToString(row.Cells[1].Value) ?? "";
            }
            _project["text_variables"] = result;
        });
    }

    private void Sizes(FlowLayoutPanel panel)
    {
        var design = PcbBoardSettings.Design(_project);
        JsonEditor(panel, "배선 폭 목록 (mm)", design, "track_widths", new JsonArray(0, .2, .25, .5), 85);
        JsonEditor(panel, "비아 치수 목록 (diameter, drill)", design, "via_dimensions",
            new JsonArray(new JsonObject { ["diameter"] = 0, ["drill"] = 0 }), 105);
        JsonEditor(panel, "차동 배선 치수 (width, gap, via_gap)", design, "diff_pair_dimensions", new JsonArray(), 105);
    }

    private void NetClasses(FlowLayoutPanel panel)
    {
        var nets = PcbBoardSettings.Object(_project, "net_settings");
        JsonEditor(panel, "넷 클래스 (name, clearance, track_width, via_diameter 등)", nets, "classes",
            new JsonArray(new JsonObject { ["name"] = "Default", ["clearance"] = .2, ["track_width"] = .25 }), 125);
        JsonEditor(panel, "넷 클래스 패턴 (pattern, netclass)", nets, "netclass_patterns", new JsonArray(), 100);
        JsonEditor(panel, "넷별 지정", nets, "netclass_assignments", new JsonObject(), 100);
    }

    private void Severities(FlowLayoutPanel panel)
    {
        var design = PcbBoardSettings.Design(_project);
        var grid = Grid(panel, ["검사 ID", "심각도"], 390);
        var severities = PcbBoardSettings.Object(design, "rule_severities");
        foreach (var id in new[] { "clearance", "track_width", "hole_clearance", "unconnected_items", "shorting_items",
            "copper_edge_clearance", "holes_co_located", "via_diameter", "annular_width", "silk_over_copper", "text_height", "text_thickness" })
            if (!severities.ContainsKey(id)) grid.Rows.Add(id, "error");
        foreach (var (id, value) in severities) grid.Rows.Add(id, value?.ToString() ?? "error");
        _commit.Add(() =>
        {
            grid.EndEdit();
            var result = new JsonObject();
            foreach (DataGridViewRow row in grid.Rows)
            {
                if (row.IsNewRow) continue;
                string id = Convert.ToString(row.Cells[0].Value)?.Trim() ?? "";
                string value = Convert.ToString(row.Cells[1].Value)?.Trim() ?? "";
                if (id.Length == 0 || result.ContainsKey(id) || value is not ("error" or "warning" or "ignore"))
                    throw new InvalidDataException("검사 ID는 중복될 수 없고 심각도는 error, warning, ignore 중 하나여야 합니다.");
                result[id] = value;
            }
            design["rule_severities"] = result;
        });
    }

    private static DataGridView Grid(FlowLayoutPanel panel, string[] headers, int height)
    {
        var grid = new DataGridView { Width = 640, Height = height, RowHeadersVisible = false,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, BackgroundColor = Theme.BgPrimary };
        foreach (var title in headers) grid.Columns.Add(title, title);
        panel.Controls.Add(grid);
        return grid;
    }

    private static TextBox Editor(FlowLayoutPanel panel, string label, string value, int height)
    {
        panel.Controls.Add(new Label { Text = label, AutoSize = true });
        var editor = new TextBox { Text = value.ReplaceLineEndings(Environment.NewLine), Multiline = true,
            Width = 640, Height = height, ScrollBars = ScrollBars.Both, AcceptsReturn = true,
            WordWrap = false, Font = new Font("Consolas", 10), AccessibleName = label };
        editor.Modified = false;
        panel.Controls.Add(editor);
        return editor;
    }

    private void JsonEditor(FlowLayoutPanel panel, string title, JsonObject parent, string key, JsonNode fallback, int height = 310)
    {
        var input = Editor(panel, title + " · KiCad JSON", PcbBoardSettings.Serialize(parent[key] ?? fallback), height);
        _commit.Add(() =>
        {
            if (!input.Modified) return;
            var node = JsonNode.Parse(input.Text);
            if (node != null && node.GetValueKind() != fallback.GetValueKind())
                throw new InvalidDataException($"{title}의 JSON 데이터 형식을 확인하세요.");
            parent[key] = node;
        });
    }

    private void Import()
    {
        using var dialog = new OpenFileDialog { Title = "다른 기판에서 설정 가져오기",
            Filter = "KiCad 기판 (*.kicad_pcb)|*.kicad_pcb" };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            LoadDraft(PcbFileIo.Load(dialog.FileName));
            BuildPages();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        { MessageBox.Show(this, error.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
    }

    private void Apply()
    {
        try
        {
            foreach (var apply in _commit) apply();
            string project = PcbBoardSettings.Serialize(_project);
            _board.ProjectSettings = project;
            _board.CustomDesignRules = _customRules;
            _board.InnerLayerCount = _copperCount - 2;
            _board.Thickness = _thickness;
            _board.NativeSetup = _nativeSetup;
            _board.EmbeddedFiles = _embedded;
            _board.MaskMargin = _mask;
            _board.PasteMargin = _paste;
            _board.PasteRatio = _pasteRatio;
            _board.FrontViasTented = _frontTent;
            _board.BackViasTented = _backTent;
            _board.CopperLayerTypes.Clear();
            foreach (var (layer, type) in _types) _board.CopperLayerTypes[layer] = type;
            _board.UserLayerNames.Clear();
            foreach (var (layer, alias) in _aliases) _board.UserLayerNames[layer] = alias;
            _board.TrackRules.ApplyProject(_board);
            DialogResult = DialogResult.OK;
        }
        catch (Exception error) when (error is JsonException or InvalidDataException or ArgumentException)
        { MessageBox.Show(this, error.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
    }

    private static Bitmap MakeIcon(string icon)
    {
        var picture = new Bitmap(22, 22);
        using var graphics = Graphics.FromImage(picture);
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var blue = new Pen(Color.FromArgb(40, 133, 184), 2.2f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        using var dark = new Pen(Color.DimGray, 1.3f);
        using var copper = new Pen(Color.DarkOrange, 2.3f);
        switch (icon)
        {
            case "stack":
                for (int y = 4; y < 17; y += 5)
                    graphics.DrawLines(blue, [new(2, y), new(10, y + 4), new(20, y)]);
                break;
            case "via":
                graphics.DrawLine(blue, 3, 19, 19, 3);
                graphics.DrawEllipse(copper, 6, 6, 10, 10);
                graphics.DrawEllipse(dark, 9, 9, 4, 4);
                break;
            case "file":
                graphics.DrawRectangle(blue, 5, 2, 12, 18);
                for (int y = 7; y < 18; y += 4) graphics.DrawLine(dark, 8, y, 14, y);
                break;
            case "text":
                graphics.DrawLine(blue, 4, 4, 18, 4);
                graphics.DrawLine(blue, 11, 4, 11, 18);
                graphics.DrawLine(dark, 7, 18, 15, 18);
                break;
            default:
                graphics.DrawLines(blue, [new(3, 16), new(8, 16), new(14, 6), new(20, 6)]);
                graphics.DrawLine(dark, 3, 7, 8, 7);
                graphics.DrawLine(dark, 5, 4, 5, 12);
                graphics.DrawLines(dark, [new(3, 10), new(5, 12), new(7, 10)]);
                break;
        }
        return picture;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            foreach (TreeNode root in _tree.Nodes)
                foreach (TreeNode child in root.Nodes)
                    if (child.Tag is Control panel) panel.Dispose();
            _icons.Dispose();
        }
        base.Dispose(disposing);
    }
}
