using KiCadDesigner.Schematic;

namespace KiCadDesigner.Controls;

internal static class LabelEditor
{
    public static bool Edit(IWin32Window owner, SchLabel label, IEnumerable<string> existingNames)
    {
        string title = label.Kind switch
        {
            LabelKind.Global => "전역 라벨 속성", LabelKind.Hierarchical => "계층 라벨 속성", _ => "라벨 속성"
        };
        using var form = new ThemedDialog { Text = title, ClientSize = new Size(680, 505),
            MinimumSize = new Size(570, 440), StartPosition = FormStartPosition.CenterParent,
            BackColor = Theme.BgPrimary, ForeColor = Theme.TextPrimary, Font = Theme.FontNormal,
            MinimizeBox = false, MaximizeBox = false };
        var table = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(13),
            ColumnCount = 2, RowCount = 5 };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 102));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        table.RowStyles.Add(new RowStyle(SizeType.Absolute, 39));
        table.RowStyles.Add(new RowStyle(SizeType.Absolute, 39));
        table.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        table.RowStyles.Add(new RowStyle(SizeType.Absolute, 37));
        table.RowStyles.Add(new RowStyle(SizeType.Absolute, 43));

        var name = new ComboBox { Dock = DockStyle.Fill, Text = label.Text, AccessibleName = "넷 이름" };
        name.Items.AddRange(existingNames.Where(s => !string.IsNullOrWhiteSpace(s)).Distinct(StringComparer.Ordinal)
            .Order(StringComparer.CurrentCulture).Cast<object>().ToArray());
        table.Controls.Add(Caption("넷 이름"), 0, 0);
        table.Controls.Add(name, 1, 0);

        var options = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false };
        var shapes = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 115, AccessibleName = "라벨 형상" };
        shapes.Items.AddRange(["입력", "출력", "양방향", "3상태", "수동"]);
        shapes.SelectedIndex = (int)label.Shape;
        var directions = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 115, AccessibleName = "라벨 방향" };
        directions.Items.AddRange(["오른쪽", "위", "왼쪽", "아래"]);
        directions.SelectedIndex = ((int)MathF.Round(label.Angle / 90) % 4 + 4) % 4;
        if (label.Kind != LabelKind.Local) options.Controls.Add(shapes);
        options.Controls.Add(directions);
        table.Controls.Add(Caption(label.Kind == LabelKind.Local ? "방향" : "형상 · 방향"), 0, 1);
        table.Controls.Add(options, 1, 1);

        var fields = label.Fields.ToDictionary(key => key.Key, value => value.Value with { }, StringComparer.OrdinalIgnoreCase);
        var grid = new DataGridView { Dock = DockStyle.Fill, RowHeadersVisible = false,
            AllowUserToAddRows = false, AllowUserToDeleteRows = false, MultiSelect = false,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect, BackgroundColor = Theme.BgPrimary,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            DefaultCellStyle = new DataGridViewCellStyle { BackColor = Theme.BgPrimary, ForeColor = Theme.TextPrimary } };
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "필드", FillWeight = 35, ReadOnly = true });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "값", FillWeight = 50 });
        grid.Columns.Add(new DataGridViewCheckBoxColumn { HeaderText = "표시", FillWeight = 15 });
        void RefreshRows()
        {
            grid.Rows.Clear();
            foreach (var field in fields.Values)
                grid.Rows[grid.Rows.Add(field.Name, field.Value, !field.Hidden)].Tag = field.Name;
        }
        void CommitRows()
        {
            grid.EndEdit();
            foreach (DataGridViewRow row in grid.Rows)
            {
                if (row.Tag is not string key) continue;
                var field = fields[key];
                field.Value = Convert.ToString(row.Cells[1].Value) ?? "";
                field.Hidden = row.Cells[2].Value is not true;
            }
        }
        RefreshRows();
        table.Controls.Add(grid, 0, 2);
        table.SetColumnSpan(grid, 2);

        var fieldActions = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false };
        void AddAction(string text, Action click)
        {
            var button = new Button { Text = text, AutoSize = true };
            button.Click += (_, _) => click();
            fieldActions.Controls.Add(button);
        }
        AddAction("필드 추가…", () =>
        {
            CommitRows();
            using var input = new InputDialog("새 필드 이름");
            if (input.ShowDialog(form) != DialogResult.OK) return;
            string fieldName = input.InputText.Trim();
            if (fieldName.Length == 0 || fields.ContainsKey(fieldName)) return;
            fields.Add(fieldName, new SchField(fieldName) { At = new(label.At.X, label.At.Y + 2.54f) });
            RefreshRows();
        });
        AddAction("필드 삭제", () =>
        {
            CommitRows();
            if (grid.CurrentRow?.Tag is not string fieldName) return;
            fields.Remove(fieldName);
            RefreshRows();
        });
        var style = label.Style with { };
        AddAction("라벨 서식…", () =>
        {
            using var formatting = new ThemedDialog { Text = "라벨 서식", ClientSize = new Size(405, 350),
                StartPosition = FormStartPosition.CenterParent, BackColor = Theme.BgPrimary };
            formatting.Controls.Add(SymbolEditors.Properties(new LabelStyle(style)));
            var ok = new Button { Text = "닫기", DialogResult = DialogResult.OK, Dock = DockStyle.Bottom, Height = 36 };
            formatting.Controls.Add(ok);
            formatting.AcceptButton = ok;
            formatting.ShowDialog(form);
        });
        table.Controls.Add(fieldActions, 0, 3);
        table.SetColumnSpan(fieldActions, 2);

        var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft };
        var cancel = new Button { Text = "취소", DialogResult = DialogResult.Cancel };
        var apply = new Button { Text = "적용" };
        apply.Click += (_, _) =>
        {
            if (string.IsNullOrWhiteSpace(name.Text))
            {
                name.Focus();
                return;
            }
            form.DialogResult = DialogResult.OK;
        };
        actions.Controls.AddRange([cancel, apply]);
        table.Controls.Add(actions, 0, 4);
        table.SetColumnSpan(actions, 2);
        form.Controls.Add(table);
        form.AcceptButton = apply;
        form.CancelButton = cancel;
        if (form.ShowDialog(owner) != DialogResult.OK) return false;

        CommitRows();
        label.Text = name.Text.Trim();
        label.Angle = directions.SelectedIndex * 90;
        if (label.Kind != LabelKind.Local) label.Shape = (LabelShape)shapes.SelectedIndex;
        style.Horizontal = directions.SelectedIndex is 2 or 3 ? "right" : "left";
        style.Vertical = label.Kind == LabelKind.Local ? "bottom" : "center";
        label.Style = style;
        label.Fields.Clear();
        foreach (var (key, field) in fields) label.Fields.Add(key, field);
        return true;
    }

    private static Label Caption(string text) => new() { Text = text, Dock = DockStyle.Fill,
        TextAlign = ContentAlignment.MiddleLeft };

    private sealed class LabelStyle(SchField style)
    {
        [System.ComponentModel.DisplayName("글꼴")] public string Font { get => style.FontName; set => style.FontName = value.Trim(); }
        [System.ComponentModel.DisplayName("크기 (mm)")] public float Size
        { get => style.Size; set { if (float.IsFinite(value) && value is > 0 and <= 100) style.Size = value; } }
        [System.ComponentModel.DisplayName("색상")] public Color Color { get => style.Color; set => style.Color = value; }
        [System.ComponentModel.DisplayName("굵게")] public bool Bold { get => style.Bold; set => style.Bold = value; }
        [System.ComponentModel.DisplayName("기울임")] public bool Italic { get => style.Italic; set => style.Italic = value; }
    }
}
