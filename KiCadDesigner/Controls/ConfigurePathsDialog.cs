using System.Diagnostics;
using System.Text.RegularExpressions;

namespace KiCadDesigner.Controls;

internal sealed class ConfigurePathsDialog : ThemedDialog
{
    private static readonly Regex ValidName = new(@"^[A-Za-z_][A-Za-z0-9_]*$");
    private readonly DataGridView _paths = new()
    {
        Dock = DockStyle.Fill, AllowUserToAddRows = false, AllowUserToDeleteRows = false,
        SelectionMode = DataGridViewSelectionMode.FullRowSelect, MultiSelect = false, RowHeadersVisible = false,
        AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.AllCells
    };
    private readonly string? _project;
    internal Dictionary<string, string>? Result { get; private set; }

    internal ConfigurePathsDialog(string? project)
    {
        _project = project;
        Text = "경로 구성";
        Font = Theme.FontNormal;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(800, 390);
        MinimumSize = new Size(585, 310);
        MinimizeBox = MaximizeBox = false;
        ShowInTaskbar = false;
        _paths.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "이름", FillWeight = 34 });
        _paths.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "경로", FillWeight = 66 });
        _paths.DataError += (_, e) => e.ThrowException = false;
        var keys = DesignerSettings.BuiltInPaths.Concat(DesignerSettings.Paths.Keys)
            .Concat(Environment.GetEnvironmentVariables().Keys.Cast<string>().Where(name =>
                name.StartsWith("KICAD", StringComparison.OrdinalIgnoreCase) || name.Equals("KISYS3DMOD", StringComparison.OrdinalIgnoreCase)))
            .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase);
        foreach (string name in keys)
        {
            string? external = Environment.GetEnvironmentVariable(name);
            string? fallback = DesignerSettings.BuiltInPath(name);
            var row = _paths.Rows[_paths.Rows.Add(name, external ?? DesignerSettings.Paths.GetValueOrDefault(name) ?? fallback ?? "")];
            row.Cells[0].ReadOnly = fallback != null || external != null;
            row.Cells[1].ReadOnly = external != null;
            row.Tag = fallback;
            if (external != null) row.Cells[1].ToolTipText = "Windows 환경 변수에서 설정된 경로";
        }
        if (!string.IsNullOrWhiteSpace(project))
        {
            var row = _paths.Rows[_paths.Rows.Add("KIPRJMOD", project)];
            row.ReadOnly = true;
            row.Cells[1].ToolTipText = "현재 프로젝트 폴더";
        }

        var root = new GroupBox { Text = "환경 변수", Dock = DockStyle.Fill, Padding = new Padding(10) };
        var edit = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 40, Padding = new Padding(0, 4, 0, 0) };
        edit.Controls.AddRange([Button("+", AddRow), Button("삭제", RemoveRow), Button("폴더 찾아보기…", Browse)]);
        root.Controls.Add(_paths);
        root.Controls.Add(edit);

        var actions = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft,
            Height = 43, Padding = new Padding(8, 4, 8, 0) };
        var ok = Button("확인", AcceptPaths);
        var cancel = Button("취소", Close);
        cancel.DialogResult = DialogResult.Cancel;
        actions.Controls.AddRange([Button("도움말", () => Process.Start(new ProcessStartInfo(DesignerSettings.HelpUrl + "#paths-and-libraries-configuration")
            { UseShellExecute = true })?.Dispose()), cancel, ok]);
        Controls.Add(root);
        Controls.Add(actions);
        AcceptButton = ok;
        CancelButton = cancel;
    }

    private static Button Button(string title, Action action)
    {
        var button = new Button { Text = title, AutoSize = true, MinimumSize = new Size(54, 27) };
        button.Click += (_, _) => action();
        return button;
    }

    private void AddRow()
    {
        _paths.EndEdit();
        int index = _paths.Rows.Add("", "");
        _paths.CurrentCell = _paths.Rows[index].Cells[0];
        _paths.BeginEdit(true);
    }

    private void RemoveRow()
    {
        if (_paths.CurrentRow is not { } row || row.ReadOnly || row.Cells[1].ReadOnly) return;
        _paths.EndEdit();
        if (row.Tag is string fallback) row.Cells[1].Value = fallback;
        else _paths.Rows.Remove(row);
    }

    private void Browse()
    {
        if (_paths.CurrentRow?.Cells[1] is not { ReadOnly: false } path) return;
        _paths.EndEdit();
        using var choice = new FolderBrowserDialog { Description = "변수에 연결할 폴더 선택" };
        if (DesignerSettings.ExpandPath(Convert.ToString(path.Value) ?? "", _project) is { } start && Directory.Exists(start))
            choice.SelectedPath = start;
        if (choice.ShowDialog(this) == DialogResult.OK) path.Value = choice.SelectedPath;
    }

    private void AcceptPaths()
    {
        if (!_paths.EndEdit()) return;
        var output = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (DataGridViewRow row in _paths.Rows)
        {
            string name = (Convert.ToString(row.Cells[0].Value) ?? "").Trim().ToUpperInvariant();
            string value = (Convert.ToString(row.Cells[1].Value) ?? "").Trim();
            if (name.Length == 0 && value.Length == 0) continue;
            if (!ValidName.IsMatch(name) || name == "KIPRJMOD" && !row.ReadOnly || !names.Add(name) ||
                !row.Cells[1].ReadOnly && Environment.GetEnvironmentVariable(name) != null)
            {
                MessageBox.Show(this, $"변수 이름을 확인하세요. 중복된 이름과 예약된 이름은 사용할 수 없습니다.\n{name}", Text);
                return;
            }
            if (row.Cells[1].ReadOnly && DesignerSettings.Paths.TryGetValue(name, out string? saved))
                output.Add(name, saved);
            else if (!row.Cells[1].ReadOnly && value.Length > 0 && !string.Equals(value, row.Tag as string, StringComparison.OrdinalIgnoreCase))
                output.Add(name, value);
        }
        Result = output;
        DialogResult = DialogResult.OK;
    }
}
