namespace KiCadDesigner.Schematic;

internal static class TextEditor
{
    public static bool Edit(IWin32Window owner, SchDrawing drawing)
    {
        using var dialog = new ThemedDialog
        {
            Text = "텍스트 속성", StartPosition = FormStartPosition.CenterParent,
            ClientSize = new Size(630, 390), MinimumSize = new Size(520, 400),
            MinimizeBox = false, MaximizeBox = false, ShowInTaskbar = false
        };
        var style = drawing.TextStyle;
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(16),
            ColumnCount = 2, RowCount = 8 };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 110));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        for (int row = 1; row < layout.RowCount; row++) layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
        dialog.Controls.Add(layout);

        var text = new TextBox { Text = drawing.Text, Multiline = true, AcceptsReturn = true,
            ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill };
        var exclude = new CheckBox { Text = "시뮬레이션에서 제외", Checked = drawing.ExcludeSimulation, AutoSize = true };
        var font = new ComboBox { Dock = DockStyle.Fill, Text = style.FontName };
        font.Items.Add("");
        font.Items.AddRange(FontFamily.Families.Select(family => family.Name).Cast<object>().ToArray());
        var size = new NumericUpDown { Minimum = 1, Maximum = 3937, DecimalPlaces = 2, Width = 100,
            Value = Math.Clamp((decimal)style.Size / 0.0254m, 1, 3937) };
        var bold = new CheckBox { Text = "굵게", Checked = style.Bold, AutoSize = true };
        var italic = new CheckBox { Text = "기울임", Checked = style.Italic, AutoSize = true };
        ComboBox Choice(string[] items, int index)
        {
            var choice = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 98 };
            choice.Items.AddRange(items);
            choice.SelectedIndex = index;
            return choice;
        }
        var horizontal = Choice(["왼쪽", "가운데", "오른쪽"], style.Horizontal == "left" ? 0 : style.Horizontal == "right" ? 2 : 1);
        var vertical = Choice(["위", "가운데", "아래"], style.Vertical == "top" ? 0 : style.Vertical == "bottom" ? 2 : 1);
        var orientation = Choice(["가로", "세로"], Math.Abs(drawing.Angle % 180) > 45 ? 1 : 0);
        int originalOrientation = orientation.SelectedIndex;
        var color = style.Color;
        var colorButton = new Button { AutoSize = true };
        void UpdateColor() => colorButton.Text = color.IsEmpty ? "색상 선택" : $"색상 #{color.R:X2}{color.G:X2}{color.B:X2}";
        UpdateColor();
        colorButton.Click += (_, _) =>
        {
            using var picker = new ColorDialog { Color = color.IsEmpty ? Color.Black : color, FullOpen = true };
            if (picker.ShowDialog(dialog) != DialogResult.OK) return;
            color = picker.Color;
            UpdateColor();
        };
        var reset = new Button { Text = "기본 색상", AutoSize = true };
        reset.Click += (_, _) => { color = Color.Empty; UpdateColor(); };
        var linkEnabled = new CheckBox { Text = "링크", Checked = drawing.Link.Length > 0, AutoSize = true };
        var link = new TextBox { Text = drawing.Link, Enabled = linkEnabled.Checked, Dock = DockStyle.Fill };
        linkEnabled.CheckedChanged += (_, _) => link.Enabled = linkEnabled.Checked;
        var ok = new Button { Text = "확인", DialogResult = DialogResult.OK };
        var cancel = new Button { Text = "취소", DialogResult = DialogResult.Cancel };
        dialog.AcceptButton = ok;
        dialog.CancelButton = cancel;

        Label LabelFor(string value) => new() { Text = value, AutoSize = true, Anchor = AnchorStyles.Left };
        FlowLayoutPanel Row(params Control[] controls)
        {
            var flow = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, Margin = Padding.Empty };
            flow.Controls.AddRange(controls);
            return flow;
        }
        void Add(int row, Control label, Control content)
        {
            layout.Controls.Add(label, 0, row);
            layout.Controls.Add(content, 1, row);
        }
        Add(0, LabelFor("텍스트"), text);
        layout.Controls.Add(exclude, 1, 1);
        Add(2, LabelFor("글꼴"), font);
        Add(3, LabelFor("텍스트 크기"), Row(size, LabelFor("mils"), colorButton, reset));
        Add(4, LabelFor("정렬 및 방향"), Row(horizontal, vertical, orientation));
        Add(5, LabelFor("서식"), Row(bold, italic));
        Add(6, linkEnabled, link);
        var buttons = Row(cancel, ok);
        buttons.FlowDirection = FlowDirection.RightToLeft;
        layout.Controls.Add(buttons, 1, 7);
        dialog.Shown += (_, _) => { text.Focus(); text.SelectAll(); };
        if (dialog.ShowDialog(owner) != DialogResult.OK) return false;

        drawing.TextEdited = true;
        drawing.Text = (text.Text ?? "").ReplaceLineEndings("\n");
        drawing.ExcludeSimulation = exclude.Checked;
        drawing.Link = linkEnabled.Checked ? link.Text.Trim() : "";
        if (orientation.SelectedIndex != originalOrientation) drawing.Angle = orientation.SelectedIndex * 90;
        style.FontName = font.Text.Trim();
        style.Size = (float)(size.Value * 0.0254m);
        style.Color = color;
        style.Bold = bold.Checked;
        style.Italic = italic.Checked;
        style.Horizontal = new[] { "left", "center", "right" }[horizontal.SelectedIndex];
        style.Vertical = new[] { "top", "center", "bottom" }[vertical.SelectedIndex];
        return true;
    }
}
