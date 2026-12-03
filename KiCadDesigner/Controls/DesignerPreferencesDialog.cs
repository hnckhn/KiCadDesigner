using System.Diagnostics;

namespace KiCadDesigner.Controls;

internal sealed class DesignerPreferencesDialog : ThemedDialog
{
    private readonly TreeView _navigation = new() { Dock = DockStyle.Fill, HideSelection = false, FullRowSelect = true };
    private readonly Panel _content = new() { Dock = DockStyle.Fill, Padding = new Padding(14), AutoScroll = true };
    private readonly RadioButton _accelerated = new() { Text = "가속 그래픽 (OpenGL)", AutoSize = true };
    private readonly RadioButton _software = new() { Text = "대체 그래픽 (소프트웨어)", AutoSize = true };
    private readonly CheckBox _antiAlias = new() { Text = "안티앨리어싱", AutoSize = true };
    private readonly CheckBox _icons = new() { Text = "메뉴에 아이콘 표시", AutoSize = true };
    private readonly CheckBox _reverseZoom = new() { Text = "마우스 휠 확대 방향 반전", AutoSize = true };
    private readonly CheckBox _netNames = new() { Text = "배선 위에 넷 이름 표시", AutoSize = true };
    private readonly CheckBox _liveDrc = new() { Text = "배선 중 실시간 DRC", AutoSize = true };
    private readonly NumericUpDown _zoomStep = new() { Minimum = 5, Maximum = 75, Width = 85 };
    private readonly NumericUpDown _ppi = new() { Minimum = 40, Maximum = 500, Width = 85 };
    private readonly ComboBox _rulerUnit = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 75 };
    private readonly ComboBox _theme = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 142 };
    private readonly TextBox _textEditor = new() { Width = 210 };
    private readonly TextBox _pdfViewer = new() { Width = 210 };
    private readonly CheckBox _rememberSession = new() { Text = "시작 시 열린 회로도와 PCB 복원", AutoSize = true };
    private readonly NumericUpDown _recent = new() { Minimum = 0, Maximum = 30, Width = 85 };
    private readonly CheckBox _backup = new() { Text = "저장 전에 기존 파일 자동 백업", AutoSize = true };
    private readonly ComboBox _backupLocation = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 210 };
    private readonly NumericUpDown _backupLimit = new() { Minimum = 1, Maximum = 2048, Width = 85 };
    private readonly Button _reset = new() { Text = "이 페이지 기본값", AutoSize = true };
    private readonly Dictionary<TreeNode, Control> _pages = [];
    private readonly DesignerSettings.Preferences _initial;
    internal DesignerSettings.Preferences Result { get; private set; }
    internal Color? SchematicBackground { get; private set; } = CanvasColors.GetOverride("Schematic");
    internal Color? PcbBackground { get; private set; } = CanvasColors.GetOverride("PCB");

    internal DesignerPreferencesDialog(Action<bool> grid, Action boardSetup)
    {
        _initial = Result = DesignerSettings.Current;
        Text = "환경설정";
        StartPosition = FormStartPosition.CenterParent;
        Font = Theme.FontNormal;
        ClientSize = new Size(1340, 650);
        MinimumSize = new Size(810, 520);
        MinimizeBox = false;
        ShowInTaskbar = false;
        _theme.Items.AddRange(["현재 테마", "밝음", "어두움", "시스템 설정"]);
        _rulerUnit.Items.AddRange(["mm", "inch"]);
        _backupLocation.Items.AddRange(["프로젝트 폴더", "환경설정 폴더"]);

        var ruler = new Panel { Width = 400, Height = 48, BackColor = SystemColors.Window };
        ruler.Paint += (_, e) =>
        {
            float pixels = (float)_ppi.Value / (_rulerUnit.SelectedIndex == 1 ? 10 : 25.4f);
            using var stroke = new Pen(SystemColors.WindowText);
            for (int i = 0; i * pixels < ruler.Width - 12; i++)
            {
                float x = 6 + i * pixels;
                e.Graphics.DrawLine(stroke, x, 37, x, i % 10 == 0 ? 19 : 30);
                if (i % 10 == 0)
                {
                    string label = (_rulerUnit.SelectedIndex == 1 ? i / 10 : i).ToString();
                    if (x + TextRenderer.MeasureText(label, Font).Width <= ruler.Width)
                        TextRenderer.DrawText(e.Graphics, label, Font, new Point((int)x, 1), SystemColors.WindowText);
                }
            }
        };
        _ppi.ValueChanged += (_, _) => ruler.Invalidate();
        _rulerUnit.SelectedIndexChanged += (_, _) => ruler.Invalidate();

        var primary = Stack();
        var secondary = Stack();
        primary.Controls.Add(Section("렌더링 엔진", _accelerated, _software, _antiAlias));
        primary.Controls.Add(Section("도우미 응용 프로그램",
            Row("텍스트 편집기", _textEditor, Button("찾아보기…", () => ChooseExecutable(_textEditor))),
            Row("PDF 뷰어", _pdfViewer, Button("찾아보기…", () => ChooseExecutable(_pdfViewer))),
            new Label { Text = "PDF 뷰어를 비워 두면 Windows 기본 앱을 사용합니다.", AutoSize = true }));
        primary.Controls.Add(Section("사용자 인터페이스", _icons, Row("앱 테마", _theme),
            CanvasBackgroundRow("회로도 배경색", () => SchematicBackground, color => SchematicBackground = color),
            CanvasBackgroundRow("PCB 배경색", () => PcbBackground, color => PcbBackground = color)));
        secondary.Controls.Add(Section("디스플레이 배율 눈금",
            Row("PPI", _ppi, Button("감지", () => _ppi.Value = Math.Clamp(DeviceDpi, 40, 500)), _rulerUnit), ruler));
        secondary.Controls.Add(Section("세션", _rememberSession, Row("파일 기록 크기", _recent)));
        secondary.Controls.Add(Section("프로젝트 백업", _backup, Row("위치", _backupLocation),
            Row("최대 백업 용량", _backupLimit, new Label { Text = "MB", AutoSize = true })));
        var common = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false };
        common.Controls.AddRange([primary, secondary]);
        var commonNode = AddPage("공통", common);

        var mouse = AddPage("마우스 및 터치패드", Section("휠 확대·축소", _reverseZoom, Row("한 단계 배율 변화", _zoomStep, new Label { Text = "%", AutoSize = true })));
        AddPage("단축키", Section("주요 단축키",
            Row("환경설정", new Label { Text = "Ctrl+,", AutoSize = true }),
            Row("PCB 배선 시작", new Label { Text = "Shift+W", AutoSize = true }),
            Row("배선 단계 되돌리기", new Label { Text = "Backspace", AutoSize = true }),
            Row("화면 맞춤", new Label { Text = "Home", AutoSize = true })));

        AddPage("회로도 편집기", Section("그리드", Button("회로도 그리드 · 스냅 설정…", () => grid(false))));
        var pcb = AddPage("PCB 편집기", Section("기판 편집", Button("기판 설정…", boardSetup)));
        AddPage("디스플레이 옵션", Section("배선 표시", _netNames), pcb);
        AddPage("그리드", Section("그리드", Button("PCB 그리드 · 스냅 설정…", () => grid(true))), pcb);
        AddPage("편집 옵션", Section("배선 검사", _liveDrc), pcb);

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Padding = new Padding(8) };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 215));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.Controls.Add(_navigation, 0, 0);
        layout.Controls.Add(_content, 1, 0);

        var footer = new Panel { Dock = DockStyle.Bottom, Height = 44, Padding = new Padding(8, 3, 8, 0) };
        var actions = new FlowLayoutPanel { Dock = DockStyle.Right, Width = 190,
            FlowDirection = FlowDirection.RightToLeft, WrapContents = false };
        var utilities = new FlowLayoutPanel { Dock = DockStyle.Fill };
        var ok = Button("확인", AcceptPreferences);
        var cancel = new Button { Text = "취소", DialogResult = DialogResult.Cancel, AutoSize = true };
        actions.Controls.AddRange([cancel, ok]);
        utilities.Controls.AddRange([_reset, Button("환경설정 폴더 열기", OpenSettingsDirectory)]);
        footer.Controls.Add(utilities);
        footer.Controls.Add(actions);
        Controls.Add(layout);
        Controls.Add(footer);
        AcceptButton = ok;
        CancelButton = cancel;

        var defaults = new DesignerSettings.Preferences();
        Populate(_initial);
        _reverseZoom.Checked = _initial.ReverseZoom;
        _zoomStep.Value = Math.Clamp(_initial.ZoomStep, 5, 75);
        _netNames.Checked = _initial.PcbNetNames;
        _liveDrc.Checked = _initial.PcbLiveDrc;
        _navigation.AfterSelect += (_, e) =>
        {
            if (e.Node == null) return;
            _content.Controls.Clear();
            _content.Controls.Add(_pages[e.Node]);
            _reset.Enabled = e.Node == commonNode || e.Node == mouse || e.Node.Text is "디스플레이 옵션" or "편집 옵션";
        };
        _reset.Click += (_, _) =>
        {
            if (_navigation.SelectedNode == commonNode)
            {
                Populate(defaults);
                SchematicBackground = null;
                PcbBackground = null;
                primary.Invalidate(invalidateChildren: true);
            }
            else if (_navigation.SelectedNode == mouse) { _reverseZoom.Checked = defaults.ReverseZoom; _zoomStep.Value = defaults.ZoomStep; }
            else if (_navigation.SelectedNode?.Text == "디스플레이 옵션") _netNames.Checked = defaults.PcbNetNames;
            else if (_navigation.SelectedNode?.Text == "편집 옵션") _liveDrc.Checked = defaults.PcbLiveDrc;
        };
        _navigation.SelectedNode = commonNode;
        pcb.Expand();
    }

    private Control CanvasBackgroundRow(string label, Func<Color?> read, Action<Color?> write)
    {
        var swatch = new Panel { Size = new Size(36, 21), Margin = new Padding(3, 5, 5, 0) };
        swatch.Paint += (_, e) =>
        {
            using var fill = new SolidBrush(read() ?? CanvasColors.Paper);
            using var border = new Pen(Theme.BorderDefault);
            e.Graphics.FillRectangle(fill, swatch.ClientRectangle);
            e.Graphics.DrawRectangle(border, 0, 0, swatch.Width - 1, swatch.Height - 1);
        };
        var choose = Button("색상 선택…", () =>
        {
            using var picker = new ColorDialog { Color = read() ?? CanvasColors.Paper, FullOpen = true };
            if (picker.ShowDialog(this) != DialogResult.OK) return;
            write(picker.Color);
            swatch.Invalidate();
        });
        choose.AccessibleName = $"{label} 선택";
        var reset = Button("기본색", () =>
        {
            write(null);
            swatch.Invalidate();
        });
        reset.AccessibleName = $"{label} 기본값 복원";
        return Row(label, swatch, choose, reset);
    }

    private void Populate(DesignerSettings.Preferences value)
    {
        _accelerated.Checked = value.Accelerated;
        _software.Checked = !value.Accelerated;
        _antiAlias.Checked = value.AntiAlias;
        _icons.Checked = value.MenuIcons;
        _ppi.Value = Math.Clamp(value.DisplayPpi, 40, 500);
        _rulerUnit.SelectedIndex = value.RulerUnit == "inch" ? 1 : 0;
        _textEditor.Text = value.TextEditor;
        _pdfViewer.Text = value.PdfViewer;
        _rememberSession.Checked = value.RememberSession;
        _recent.Value = Math.Clamp(value.RecentFiles, 0, 30);
        _backup.Checked = value.BackupOnSave;
        _backupLocation.SelectedIndex = value.BackupsInProject ? 0 : 1;
        _backupLimit.Value = Math.Clamp(value.BackupLimitMb, 1, 2048);
        _theme.SelectedIndex = value.ThemeMode switch { "light" => 1, "dark" => 2, "system" => 3, _ => 0 };
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            foreach (var page in _pages.Values) page.Dispose();
        base.Dispose(disposing);
    }

    private TreeNode AddPage(string title, Control page, TreeNode? parent = null)
    {
        var node = (parent?.Nodes ?? _navigation.Nodes).Add(title);
        page.Anchor = AnchorStyles.Top | AnchorStyles.Left;
        _pages.Add(node, page);
        return node;
    }

    private static FlowLayoutPanel Stack() => new()
    {
        AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, FlowDirection = FlowDirection.TopDown,
        WrapContents = false, Padding = new Padding(0, 0, 12, 5)
    };

    private static Control Section(string title, params Control[] entries)
    {
        var content = Stack();
        content.Dock = DockStyle.Top;
        content.Controls.AddRange(entries);
        var section = new GroupBox { Text = title, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = new Padding(10), MinimumSize = new Size(515, 0), Margin = new Padding(0, 2, 0, 8) };
        section.Controls.Add(content);
        return section;
    }

    private static Control Row(string label, params Control[] entries)
    {
        var row = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false };
        int labelWidth = Math.Max(127, TextRenderer.MeasureText(label, Theme.FontNormal).Width + 12);
        row.Controls.Add(new Label { Text = label, Width = labelWidth, Height = 25, TextAlign = ContentAlignment.MiddleLeft });
        row.Controls.AddRange(entries);
        return row;
    }

    private static Button Button(string title, Action action)
    {
        var button = new Button { Text = title, AutoSize = true };
        button.Click += (_, _) => action();
        return button;
    }

    private void ChooseExecutable(TextBox target)
    {
        using var picker = new OpenFileDialog { Filter = "Windows 프로그램 (*.exe)|*.exe", CheckFileExists = true };
        if (picker.ShowDialog(this) == DialogResult.OK) target.Text = picker.FileName;
    }

    private void OpenSettingsDirectory()
    {
        Directory.CreateDirectory(DesignerSettings.DirectoryPath);
        Process.Start(new ProcessStartInfo(DesignerSettings.DirectoryPath) { UseShellExecute = true })?.Dispose();
    }

    private void AcceptPreferences()
    {
        Result = _initial with
        {
            Accelerated = _accelerated.Checked, AntiAlias = _antiAlias.Checked, MenuIcons = _icons.Checked,
            ReverseZoom = _reverseZoom.Checked, ZoomStep = _zoomStep.Value,
            DisplayPpi = (int)_ppi.Value, RulerUnit = _rulerUnit.SelectedIndex == 1 ? "inch" : "mm",
            TextEditor = _textEditor.Text.Trim(), PdfViewer = _pdfViewer.Text.Trim(),
            ThemeMode = _theme.SelectedIndex switch { 1 => "light", 2 => "dark", 3 => "system", _ => "" },
            PcbNetNames = _netNames.Checked, PcbLiveDrc = _liveDrc.Checked,
            RememberSession = _rememberSession.Checked, RecentFiles = (int)_recent.Value,
            BackupOnSave = _backup.Checked, BackupsInProject = _backupLocation.SelectedIndex == 0,
            BackupLimitMb = (int)_backupLimit.Value
        };
        DialogResult = DialogResult.OK;
    }
}
