using KiCadDesigner.PCB;

namespace KiCadDesigner.Controls;

internal sealed class PcbObjectsPanel : UserControl
{
    public PcbObjectsPanel(PcbCanvas canvas)
    {
        BackColor = Theme.BgSecondary;
        AutoScroll = true;
        var list = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2,
            Padding = new Padding(8), GrowStyle = TableLayoutPanelGrowStyle.AddRows };
        list.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 53));
        list.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 47));
        var rows = new (PcbObjectKind Kind, string Label, bool Opacity)[]
        {
            (PcbObjectKind.Tracks,"배선",true),(PcbObjectKind.Vias,"비아",true),(PcbObjectKind.Pads,"패드",true),
            (PcbObjectKind.Zones,"동판 존",true),(PcbObjectKind.ZoneFill,"존 채움",true),
            (PcbObjectKind.FrontFootprints,"전면 풋프린트",false),(PcbObjectKind.BackFootprints,"후면 풋프린트",false),
            (PcbObjectKind.Values,"값",false),(PcbObjectKind.References,"참조",false),
            (PcbObjectKind.FootprintText,"풋프린트 텍스트",false),(PcbObjectKind.Ratsnest,"연결선",false),
            (PcbObjectKind.Sheet,"도면 시트",false),(PcbObjectKind.Grid,"그리드",false)
        };
        foreach (var (kind, label, opacity) in rows)
        {
            int row = list.RowCount++;
            list.RowStyles.Add(new RowStyle(SizeType.Absolute, 31));
            var visible = new CheckBox { Text = label, Checked = canvas.ObjectChecked(kind), Dock = DockStyle.Fill };
            visible.CheckedChanged += (_, _) =>
            {
                if (visible.Checked != canvas.ObjectChecked(kind)) canvas.SetObjectVisibility(kind, visible.Checked);
            };
            canvas.AppearanceChanged += (_, _) => visible.Checked = canvas.ObjectChecked(kind);
            list.Controls.Add(visible, 0, row);
            if (opacity)
            {
                var slider = new TrackBar { Minimum = 0, Maximum = 100, TickStyle = TickStyle.None,
                    SmallChange = 5, LargeChange = 10, Value = canvas.ObjectAppearance.Opacity(kind), Dock = DockStyle.Fill,
                    AccessibleName = $"{label} 불투명도" };
                slider.ValueChanged += (_, _) => canvas.SetObjectOpacity(kind, slider.Value);
                list.Controls.Add(slider, 1, row);
            }
        }
        Controls.Add(list);
    }
}

internal sealed class PcbNetsPanel : UserControl
{
    private readonly PcbCanvas _canvas;
    private readonly DataGridView _nets = Grid();
    private readonly DataGridView _classes = Grid();
    private readonly TextBox _search = new() { Dock = DockStyle.Top, PlaceholderText = "넷 이름 검색" };
    private bool _refreshing;

    public PcbNetsPanel(PcbCanvas canvas)
    {
        _canvas = canvas;
        BackColor = Theme.BgSecondary;
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 6, Padding = new Padding(8) };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 23));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 62));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 26));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 38));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 108));
        layout.Controls.Add(new Label { Text = "넷", Dock = DockStyle.Fill }, 0, 0);
        layout.Controls.Add(_search, 0, 1);
        layout.Controls.Add(_nets, 0, 2);
        layout.Controls.Add(new Label { Text = "넷 클래스", Dock = DockStyle.Fill }, 0, 3);
        layout.Controls.Add(_classes, 0, 4);
        var options = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4 };
        options.Controls.Add(new Label { Text = "넷 색상", AutoSize = true }, 0, 0);
        options.Controls.Add(Choices(["모두", "연결선", "없음"], (int)canvas.NetColorMode,
            value => canvas.NetColorMode = (NetColorMode)value), 0, 1);
        options.Controls.Add(new Label { Text = "연결선 표시", AutoSize = true }, 0, 2);
        options.Controls.Add(Choices(["모두", "표시 레이어", "없음"], (int)canvas.RatsnestMode,
            value => canvas.RatsnestMode = (RatsnestMode)value), 0, 3);
        layout.Controls.Add(options, 0, 5);
        Controls.Add(layout);
        Bind(_nets, () => canvas.HiddenRatsnestNets, () => canvas.NetColors);
        Bind(_classes, () => canvas.HiddenRatsnestClasses, () => canvas.NetClassColors);
        _nets.CellDoubleClick += (_, e) =>
        {
            if (e.RowIndex >= 0 && e.ColumnIndex == 2 && _nets.Rows[e.RowIndex].Tag is string net)
                _canvas.HighlightNet(net);
        };
        _classes.CellDoubleClick += (_, e) =>
        {
            if (e.RowIndex >= 0 && e.ColumnIndex == 2 && _classes.Rows[e.RowIndex].Tag is string name)
                _canvas.HighlightNetClass(name);
        };
        canvas.BoardOpened += (_, _) => RefreshRows();
        canvas.BoardChanged += (_, _) => RefreshRows();
        _search.TextChanged += (_, _) => RefreshRows();
        RefreshRows();
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData) =>
        keyData == Keys.Escape && _canvas.ClearNetHighlight() || base.ProcessCmdKey(ref msg, keyData);

    private Control Choices(string[] choices, int current, Action<int> apply)
    {
        var row = new FlowLayoutPanel { Dock = DockStyle.Fill, Height = 26, Margin = Padding.Empty, WrapContents = false };
        for (int index = 0; index < choices.Length; index++)
        {
            int captured = index;
            var button = new RadioButton { Text = choices[index], Checked = index == current, AutoSize = true };
            button.CheckedChanged += (_, _) =>
            {
                if (!button.Checked) return;
                apply(captured);
                _canvas.Invalidate();
            };
            row.Controls.Add(button);
        }
        return row;
    }

    private static DataGridView Grid()
    {
        var grid = new DataGridView
        {
            Dock = DockStyle.Fill, RowHeadersVisible = false, AllowUserToAddRows = false,
            AllowUserToDeleteRows = false, BackgroundColor = Theme.BgPrimary, BorderStyle = BorderStyle.None,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect, MultiSelect = false
        };
        grid.Columns.Add(new DataGridViewCheckBoxColumn { HeaderText = "보기", Width = 48, ToolTipText = "연결선 표시" });
        grid.Columns.Add(new DataGridViewButtonColumn { HeaderText = "색", Width = 44, FlatStyle = FlatStyle.Flat });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "이름", ReadOnly = true, AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
        foreach (DataGridViewColumn column in grid.Columns) column.SortMode = DataGridViewColumnSortMode.NotSortable;
        return grid;
    }

    private void Bind(DataGridView grid, Func<HashSet<string>> hidden, Func<Dictionary<string, Color>> colors)
    {
        grid.CurrentCellDirtyStateChanged += (_, _) =>
        {
            if (grid.IsCurrentCellDirty) grid.CommitEdit(DataGridViewDataErrorContexts.Commit);
        };
        grid.CellValueChanged += (_, e) =>
        {
            if (_refreshing || e.RowIndex < 0 || e.ColumnIndex != 0) return;
            var row = grid.Rows[e.RowIndex];
            if (row.Tag is not string name) return;
            if (row.Cells[0].Value is true) hidden().Remove(name); else hidden().Add(name);
            _canvas.Invalidate();
        };
        grid.CellContentClick += (_, e) =>
        {
            if (e.RowIndex < 0 || e.ColumnIndex != 1 || grid.Rows[e.RowIndex].Tag is not string name) return;
            using var dialog = new ColorDialog { Color = colors().GetValueOrDefault(name, Color.Teal), FullOpen = true };
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            colors()[name] = dialog.Color;
            RefreshRows();
            _canvas.Invalidate();
        };
        var menu = new ContextMenuStrip();
        menu.Items.Add("색상 초기화", null, (_, _) =>
        {
            if (grid.CurrentRow?.Tag is not string name || !colors().Remove(name)) return;
            RefreshRows();
            _canvas.Invalidate();
        });
        grid.CellMouseDown += (_, e) =>
        {
            if (e.Button == MouseButtons.Right && e.RowIndex >= 0) grid.CurrentCell = grid.Rows[e.RowIndex].Cells[2];
        };
        grid.ContextMenuStrip = menu;
    }

    private void RefreshRows()
    {
        _refreshing = true;
        try
        {
            var all = PcbRatsnest.Names(_canvas.Board).Order(StringComparer.OrdinalIgnoreCase).ToArray();
            Fill(_nets, all.Where(name => name.Contains(_search.Text.Trim(), StringComparison.OrdinalIgnoreCase)),
                _canvas.HiddenRatsnestNets, _canvas.NetColors);
            Fill(_classes, all.SelectMany(_canvas.Board.TrackRules.ClassesFor).Concat(_canvas.Board.TrackRules.ClassNames)
                .Append("Default").Distinct().Order(StringComparer.OrdinalIgnoreCase),
                _canvas.HiddenRatsnestClasses, _canvas.NetClassColors);
        }
        finally { _refreshing = false; }
    }

    private static void Fill(DataGridView grid, IEnumerable<string> names, HashSet<string> hidden, Dictionary<string, Color> colors)
    {
        var ordered = names.ToArray();
        if (grid.Rows.Count == ordered.Length)
        {
            int i = 0;
            for (; i < ordered.Length && Equals(grid.Rows[i].Tag, ordered[i]); i++) { }
            if (i == ordered.Length)
            {
                for (i = 0; i < ordered.Length; i++) Update(grid.Rows[i], ordered[i]);
                return;
            }
        }
        grid.Rows.Clear();
        foreach (var name in ordered)
        {
            var row = grid.Rows[grid.Rows.Add(!hidden.Contains(name), "", name)];
            row.Tag = name;
            Update(row, name);
        }

        void Update(DataGridViewRow row, string name)
        {
            bool visible = !hidden.Contains(name);
            bool hasColor = colors.TryGetValue(name, out var color);
            if (!Equals(row.Cells[0].Value, visible)) row.Cells[0].Value = visible;
            if (!Equals(row.Cells[1].Value, hasColor ? "" : "·")) row.Cells[1].Value = hasColor ? "" : "·";
            if ((row.Cells[1].HasStyle || hasColor) && row.Cells[1].Style.BackColor != color)
                row.Cells[1].Style.BackColor = color;
        }
    }
}
