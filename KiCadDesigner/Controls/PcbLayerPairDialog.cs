using KiCadDesigner.PCB;

namespace KiCadDesigner.Controls;

internal sealed class PcbLayerPairDialog : ThemedDialog
{
    private readonly PcbBoard _board;
    private readonly PcbLayer[] _stack;
    private readonly Func<PcbLayer, Color> _color;
    private readonly DataGridView _front;
    private readonly DataGridView _back;
    private readonly DataGridView _presets = Grid();
    private readonly Button _add;
    private readonly Button _remove;
    private readonly Button _ok = new() { Text = "확인", AutoSize = true };
    private readonly Label _status = new() { AutoSize = true, Anchor = AnchorStyles.Left, AutoEllipsis = true };
    private bool _updating;
    internal (PcbLayer First, PcbLayer Second) ActivePair { get; private set; }
    internal PcbLayerPairPreset[] Presets { get; private set; } = [];

    internal PcbLayerPairDialog(PcbBoard board, (PcbLayer First, PcbLayer Second) active, Func<PcbLayer, Color> color)
    {
        _board = board;
        _stack = board.CopperStack().ToArray();
        _color = color;
        Text = "구리 레이어 쌍 선택";
        ClientSize = new(1070, 378);
        MinimumSize = new(850, 330);
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        MinimizeBox = false;
        BackColor = Theme.BgSecondary;
        ForeColor = Theme.TextPrimary;

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(12),
            ColumnCount = 4, RowCount = 2 };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 24));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 24));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 48));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 52));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));

        _front = LayerList("상단 / 전면 레이어");
        _back = LayerList("하단 / 후면 레이어");
        layout.Controls.Add(Group("상단 / 전면 레이어", _front), 0, 0);
        layout.Controls.Add(Group("하단 / 후면 레이어", _back), 1, 0);
        _add = new Button { Width = 34, Height = 30, Anchor = AnchorStyles.None, AccessibleName = "현재 쌍을 프리셋에 추가" };
        var arrow = new Bitmap(20, 20);
        using (var g = Graphics.FromImage(arrow))
        using (var brush = new SolidBrush(Color.FromArgb(33, 128, 185)))
            g.FillPolygon(brush, [new(1, 7), new(11, 7), new(11, 2), new(19, 10), new(11, 18), new(11, 13), new(1, 13)]);
        _add.Image = arrow;
        _add.Disposed += (_, _) => arrow.Dispose();
        _add.Click += (_, _) => AddPreset();
        layout.Controls.Add(_add, 2, 0);

        _presets.AccessibleName = "구리 레이어 쌍 프리셋";
        _presets.Columns.Add(new DataGridViewCheckBoxColumn { Name = "enabled", HeaderText = "사용", Width = 54 });
        _presets.Columns.Add(new DataGridViewTextBoxColumn { Name = "swatch", HeaderText = "", Width = 51, ReadOnly = true });
        _presets.Columns.Add(new DataGridViewTextBoxColumn { Name = "layers", HeaderText = "레이어", ReadOnly = true,
            AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill, FillWeight = 108 });
        _presets.Columns.Add(new DataGridViewTextBoxColumn { Name = "label", HeaderText = "라벨",
            AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill, FillWeight = 92 });
        _presets.CellPainting += (_, e) =>
        {
            if (e.RowIndex < 0 || e.ColumnIndex != 1 || _presets.Rows[e.RowIndex].Tag is not ValueTuple<PcbLayer, PcbLayer> pair) return;
            e.Paint(e.ClipBounds, e.PaintParts);
            DrawSwatch(e.Graphics, e.CellBounds, _color(pair.Item1), _color(pair.Item2));
            e.Handled = true;
        };
        _presets.CurrentCellDirtyStateChanged += (_, _) =>
        {
            if (_presets.IsCurrentCellDirty && _presets.CurrentCell?.ColumnIndex == 0)
                _presets.CommitEdit(DataGridViewDataErrorContexts.Commit);
        };
        _presets.CellClick += (_, e) =>
        {
            if (e.RowIndex >= 0 && e.ColumnIndex is 1 or 2) SelectPreset(e.RowIndex);
        };
        _presets.CellDoubleClick += (_, e) =>
        {
            if (e.RowIndex >= 0 && e.ColumnIndex is >= 0 and < 3) SelectPreset(e.RowIndex);
        };

        _remove = new Button { Width = 34, Height = 29, AccessibleName = "선택한 프리셋 삭제" };
        var trash = PcbCanvas.PlacementIcon("delete");
        _remove.Image = trash;
        _remove.Disposed += (_, _) => trash.Dispose();
        _remove.Click += (_, _) =>
        {
            if (_presets.CurrentRow is { } row && _presets.EndEdit()) _presets.Rows.Remove(row);
            UpdateStatus();
        };
        _presets.SelectionChanged += (_, _) => _remove.Enabled = _presets.CurrentRow != null;
        var listWithActions = new Panel { Dock = DockStyle.Fill };
        var presetActions = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 39, WrapContents = false };
        var use = new Button { Text = "선택 쌍 불러오기", AutoSize = true, Height = 29 };
        use.Click += (_, _) => { if (_presets.CurrentRow is { } row) SelectPreset(row.Index); };
        presetActions.Controls.AddRange([_remove, use]);
        listWithActions.Controls.Add(_presets);
        listWithActions.Controls.Add(presetActions);
        layout.Controls.Add(Group("구리층 쌍 사전 설정", listWithActions), 3, 0);
        foreach (var preset in PcbBoardSettings.LayerPairPresets(board)) AddRow(preset);

        layout.Controls.Add(_status, 0, 1);
        layout.SetColumnSpan(_status, 3);
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, WrapContents = false };
        var cancel = new Button { Text = "취소", AutoSize = true, DialogResult = DialogResult.Cancel };
        buttons.Controls.AddRange([cancel, _ok]);
        layout.Controls.Add(buttons, 3, 1);
        Controls.Add(layout);
        AcceptButton = _ok;
        CancelButton = cancel;
        _ok.Click += (_, _) =>
        {
            if (ActivePair.First == ActivePair.Second || !_presets.EndEdit()) return;
            Presets = _presets.Rows.Cast<DataGridViewRow>().Select(row =>
            {
                var pair = ((PcbLayer First, PcbLayer Second))row.Tag!;
                return new PcbLayerPairPreset(pair.First, pair.Second, row.Cells[0].Value is true,
                    Convert.ToString(row.Cells[3].Value)?.Trim() ?? "");
            }).ToArray();
            DialogResult = DialogResult.OK;
        };
        SetPair(_stack.Contains(active.First) ? active.First : _stack[0],
            _stack.Contains(active.Second) ? active.Second : _stack[^1]);
        _remove.Enabled = _presets.CurrentRow != null;
    }

    private static DataGridView Grid() => new()
    {
        Dock = DockStyle.Fill, AllowUserToAddRows = false, AllowUserToDeleteRows = false, RowHeadersVisible = false,
        AllowUserToResizeRows = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect, MultiSelect = false,
        BackgroundColor = Theme.BgPrimary, BorderStyle = BorderStyle.FixedSingle, RowTemplate = { Height = 27 }
    };

    private static GroupBox Group(string title, Control content)
    {
        var box = new GroupBox { Text = title, Dock = DockStyle.Fill, Padding = new Padding(8) };
        box.Controls.Add(content);
        return box;
    }

    private DataGridView LayerList(string name)
    {
        var list = Grid();
        list.AccessibleName = name;
        list.ColumnHeadersVisible = false;
        list.ReadOnly = true;
        list.Columns.Add(new DataGridViewCheckBoxColumn { Name = "checked", Width = 26 });
        list.Columns.Add(new DataGridViewTextBoxColumn { Name = "color", Width = 65 });
        list.Columns.Add(new DataGridViewTextBoxColumn { Name = "name", AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
        foreach (var layer in _stack) list.Rows.Add(false, "", DisplayName(layer));
        list.CellPainting += (_, e) =>
        {
            if (e.RowIndex < 0 || e.ColumnIndex != 1) return;
            e.Paint(e.ClipBounds, e.PaintParts);
            DrawSwatch(e.Graphics, e.CellBounds, _color(_stack[e.RowIndex]));
            e.Handled = true;
        };
        list.CellClick += (_, e) => SelectLayer(e.RowIndex);
        list.KeyDown += (_, e) =>
        {
            if (e.KeyCode != Keys.Space || list.CurrentRow == null) return;
            e.SuppressKeyPress = true;
            SelectLayer(list.CurrentRow.Index);
        };
        return list;

        void SelectLayer(int index)
        {
            if (_updating || index < 0 || index >= _stack.Length) return;
            if (ReferenceEquals(list, _front)) SetPair(_stack[index], ActivePair.Second);
            else SetPair(ActivePair.First, _stack[index]);
        }
    }

    private string DisplayName(PcbLayer layer) =>
        _board.UserLayerNames.GetValueOrDefault(layer) is { Length: > 0 } name ? name :
            layer == PcbLayer.FCu ? "F.Cu · 전면" :
            layer == PcbLayer.BCu ? "B.Cu · 후면" : PcbLayerInfo.Name(layer);

    private static void DrawSwatch(Graphics? graphics, Rectangle bounds, Color first, Color? second = null)
    {
        if (graphics == null) return;
        var rect = Rectangle.Inflate(bounds, -4, -4);
        if (rect.Width <= 0 || rect.Height <= 0) return;
        using var left = new SolidBrush(first);
        graphics.FillRectangle(left, rect);
        if (second is { } color)
        {
            using var right = new SolidBrush(color);
            int half = rect.Width / 2;
            graphics.FillRectangle(right, rect.X + half, rect.Y, rect.Width - half, rect.Height);
        }
    }

    private void SetPair(PcbLayer first, PcbLayer second)
    {
        ActivePair = (first, second);
        _updating = true;
        try
        {
            for (int i = 0; i < _stack.Length; i++)
            {
                _front.Rows[i].Cells[0].Value = _stack[i] == first;
                _back.Rows[i].Cells[0].Value = _stack[i] == second;
            }
        }
        finally { _updating = false; }
        UpdateStatus();
    }

    private void UpdateStatus()
    {
        _ok.Enabled = _add.Enabled = ActivePair.First != ActivePair.Second && _stack.Contains(ActivePair.First) &&
            _stack.Contains(ActivePair.Second);
        _status.Text = _ok.Enabled ? $"{DisplayName(ActivePair.First)} ↔ {DisplayName(ActivePair.Second)}" :
            "서로 다른 구리 레이어를 선택하세요.";
    }

    private void AddPreset()
    {
        if (!_presets.EndEdit()) return;
        var existing = _presets.Rows.Cast<DataGridViewRow>().FirstOrDefault(row =>
            row.Tag is ValueTuple<PcbLayer, PcbLayer> pair && pair == ActivePair);
        int index = existing?.Index ?? AddRow(new(ActivePair.First, ActivePair.Second, true, ""));
        _presets.CurrentCell = _presets.Rows[index].Cells[3];
        _presets.BeginEdit(true);
    }

    private int AddRow(PcbLayerPairPreset pair)
    {
        int index = _presets.Rows.Add(pair.Enabled, "", $"{DisplayName(pair.First)} ↔ {DisplayName(pair.Second)}", pair.Label);
        _presets.Rows[index].Tag = (pair.First, pair.Second);
        return index;
    }

    private void SelectPreset(int index)
    {
        if (_presets.Rows[index].Tag is not ValueTuple<PcbLayer, PcbLayer> pair) return;
        if (!_stack.Contains(pair.Item1) || !_stack.Contains(pair.Item2))
        {
            _status.Text = "이 프리셋의 레이어가 현재 기판 스택업에 없습니다.";
            return;
        }
        SetPair(pair.Item1, pair.Item2);
    }
}
