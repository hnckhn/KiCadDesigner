namespace KiCadDesigner.PCB;

internal sealed class PcbViaSizesDialog : ThemedDialog
{
    private readonly List<(float Size, float Drill)> _presets;
    private readonly ListBox _list = new() { Dock = DockStyle.Fill, IntegralHeight = false };
    private readonly NumericUpDown _diameter = Dimension();
    private readonly NumericUpDown _drill = Dimension();
    private readonly Panel _preview = new PcbSizePreviewPanel { Dock = DockStyle.Fill };
    private readonly Label _message = new() { Dock = DockStyle.Fill, AutoEllipsis = true };
    private readonly Button _edit = new() { Text = "편집 적용", AutoSize = true };
    private readonly Button _delete = new() { Text = "삭제", AutoSize = true };
    private readonly (float Size, float Drill) _default;
    private readonly Func<float, float, bool> _valid;
    private readonly bool _track;
    private readonly (float Size, float Drill)? _custom;

    internal IReadOnlyList<(float Size, float Drill)> Presets => _presets;
    private int PresetIndex => _list.SelectedIndex > 0 && _list.SelectedIndex <= _presets.Count ? _list.SelectedIndex - 1 : -1;
    internal (float Size, float Drill)? SelectedSize => PresetIndex >= 0 ? _presets[PresetIndex] :
        _list.SelectedIndex > 0 ? _custom : null;

    internal PcbViaSizesDialog(IEnumerable<(float Size, float Drill)> presets,
        (float Size, float Drill) defaultSize, (float Size, float Drill)? current, Func<float, float, bool> valid,
        bool track = false)
    {
        _presets = presets.ToList();
        _default = defaultSize;
        _valid = valid;
        _track = track;
        int currentIndex = current is { } size ? _presets.FindIndex(entry => SameSize(entry, size)) : -1;
        _custom = currentIndex < 0 ? current : null;
        Text = track ? "배선 폭 프리셋" : "비아 크기 선택";
        AutoScaleMode = AutoScaleMode.Dpi;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new(670, 365);
        MinimumSize = new(615, 375);
        ShowInTaskbar = false;
        MinimizeBox = MaximizeBox = false;

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new(12), ColumnCount = 2, RowCount = 4 };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 42));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 58));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var fields = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true };
        fields.Controls.AddRange([new Label { Text = track ? "배선 폭 (mm)" : "직경 (mm)", AutoSize = true,
            Margin = new(3, 7, 3, 3) }, _diameter]);
        if (!track) fields.Controls.AddRange([new Label { Text = "드릴 (mm)", AutoSize = true, Margin = new(3, 7, 3, 3) }, _drill]);
        var add = new Button { Text = "추가", AutoSize = true };
        var choose = new Button { Text = "저장 및 선택", AutoSize = true };
        var cancel = new Button { Text = "취소", AutoSize = true, DialogResult = DialogResult.Cancel };
        var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true };
        actions.Controls.AddRange([add, _edit, _delete]);
        var accept = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, FlowDirection = FlowDirection.RightToLeft };
        accept.Controls.AddRange([cancel, choose]);
        layout.Controls.Add(new Label { Text = track ? "프로젝트 배선 폭 프리셋" : "프로젝트 비아 프리셋",
            AutoSize = true, Margin = new(3, 7, 3, 3) }, 0, 0);
        layout.Controls.Add(fields, 1, 0);
        layout.Controls.Add(_list, 0, 1);
        layout.Controls.Add(_preview, 1, 1);
        layout.Controls.Add(_message, 0, 2);
        layout.SetColumnSpan(_message, 2);
        layout.Controls.Add(actions, 0, 3);
        layout.Controls.Add(accept, 1, 3);
        Controls.Add(layout);
        AcceptButton = choose;
        CancelButton = cancel;

        _list.SelectedIndexChanged += (_, _) => LoadSelection();
        _diameter.ValueChanged += (_, _) => _preview.Invalidate();
        _drill.ValueChanged += (_, _) => _preview.Invalidate();
        _preview.Paint += DrawPreview;
        add.Click += (_, _) => SavePreset(null);
        _edit.Click += (_, _) => { if (PresetIndex is >= 0 and var row) SavePreset(row); };
        _delete.Click += (_, _) =>
        {
            int index = PresetIndex;
            if (index < 0) return;
            _presets.RemoveAt(index);
            RefreshList(Math.Min(index + 1, _presets.Count));
        };
        choose.Click += (_, _) => Choose();
        _list.DoubleClick += (_, _) => Choose();
        RefreshList(_custom.HasValue ? _presets.Count + 1 : currentIndex + 1);
    }

    private static NumericUpDown Dimension() => new()
    {
        Width = 95, DecimalPlaces = 4, Minimum = .0001m, Maximum = 100, Increment = .05m
    };

    private void RefreshList(int index)
    {
        _list.BeginUpdate();
        _list.Items.Clear();
        _list.Items.Add("넷 클래스 기본값");
        foreach (var (size, drill) in _presets)
            _list.Items.Add(SizeCaption(size, drill));
        if (_custom is { } custom && !_presets.Any(entry => SameSize(entry, custom)))
            _list.Items.Add("현재 사용자 치수 · " + SizeCaption(custom.Size, custom.Drill));
        _list.SelectedIndex = index;
        _list.EndUpdate();
    }

    private string SizeCaption(float size, float drill) =>
        _track ? $"{size:0.####} mm  ({size / 0.0254f:0.00} mils)" : $"Ø {size:0.####}  /  드릴 {drill:0.####} mm";

    private void LoadSelection()
    {
        if (_list.SelectedIndex < 0) return;
        SetFields(SelectedSize ?? _default);
        _edit.Enabled = _delete.Enabled = PresetIndex >= 0;
        _message.Text = "";
    }

    private void SetFields((float Size, float Drill) size)
    {
        _diameter.Value = Math.Clamp((decimal)size.Size, _diameter.Minimum, _diameter.Maximum);
        if (!_track) _drill.Value = Math.Clamp((decimal)size.Drill, _drill.Minimum, _drill.Maximum);
    }

    private (float Size, float Drill) EnteredSize =>
        ((float)_diameter.Value, _track ? 0 : (float)_drill.Value);

    private static bool SameSize((float Size, float Drill) a, (float Size, float Drill) b) =>
        Math.Abs(a.Size - b.Size) < .00005f && Math.Abs(a.Drill - b.Drill) < .00005f;

    private bool SavePreset(int? index)
    {
        var size = EnteredSize;
        if (!ValidateSize(size)) return false;
        int duplicate = _presets.FindIndex(entry => SameSize(entry, size));
        if (duplicate >= 0 && duplicate != index)
        {
            _message.Text = "같은 치수의 프리셋이 이미 있습니다.";
            return false;
        }
        if (index is { } row && row >= 0) _presets[row] = size;
        else { _presets.Add(size); index = _presets.Count - 1; }
        RefreshList(index.Value + 1);
        return true;
    }

    private bool ValidateSize((float Size, float Drill) size)
    {
        if (_valid(size.Size, size.Drill)) return true;
        _message.Text = _track ? "배선 폭이 기판에서 허용하는 최소 폭 이상인지 확인하세요."
            : "직경, 드릴 및 환형 링의 기판 최소 치수를 확인하세요.";
        return false;
    }

    private void Choose()
    {
        if (!SameSize(EnteredSize, SelectedSize ?? _default))
        {
            int existing = _presets.FindIndex(entry => SameSize(entry, EnteredSize));
            if (existing >= 0) RefreshList(existing + 1);
            else if (!SavePreset(PresetIndex >= 0 ? PresetIndex : null)) return;
        }
        if (SelectedSize is { } size && !ValidateSize(size)) return;
        DialogResult = DialogResult.OK;
    }

    private void DrawPreview(object? sender, PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        float x = _preview.ClientSize.Width / 2f, y = _preview.ClientSize.Height / 2f;
        if (_track)
        {
            float height = Math.Max(2, Math.Min(_preview.Height * .4f, (float)_diameter.Value * 36 * DeviceDpi / 96));
            float length = Math.Max(1, _preview.Width * .66f - height);
            using var pen = new Pen(Color.Goldenrod, height)
            {
                StartCap = System.Drawing.Drawing2D.LineCap.Round, EndCap = System.Drawing.Drawing2D.LineCap.Round
            };
            g.DrawLine(pen, x - length / 2, y, x + length / 2, y);
            return;
        }
        float radius = Math.Max(1, Math.Min(_preview.Width, _preview.Height) * .32f);
        float hole = radius * Math.Clamp((float)(_drill.Value / _diameter.Value), 0, .999f);
        using var ring = new System.Drawing.Drawing2D.GraphicsPath();
        ring.AddEllipse(x - radius, y - radius, radius * 2, radius * 2);
        ring.AddEllipse(x - hole, y - hole, hole * 2, hole * 2);
        using var copper = new SolidBrush(Color.Goldenrod);
        using var axis = new Pen(SystemColors.GrayText);
        g.DrawLine(axis, x - radius - 8, y, x + radius + 8, y);
        g.DrawLine(axis, x, y - radius - 8, x, y + radius + 8);
        g.FillPath(copper, ring);
    }

}

internal sealed class PcbSizePreviewPanel : Panel
{
    internal PcbSizePreviewPanel()
    {
        DoubleBuffered = true;
        ResizeRedraw = true;
    }
}
