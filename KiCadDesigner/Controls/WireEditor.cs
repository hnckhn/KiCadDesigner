using KiCadDesigner.Schematic;

namespace KiCadDesigner.Controls;

internal static class WireEditor
{
    public static (SchStroke Stroke, float? JunctionDiameter)? Edit(IWin32Window owner, SchStroke stroke, bool hasJunction)
    {
        using var dialog = new ThemedDialog { Text = "배선 · 버스 속성", ClientSize = new Size(460, 245),
            StartPosition = FormStartPosition.CenterParent, FormBorderStyle = FormBorderStyle.FixedDialog,
            MinimizeBox = false, MaximizeBox = false, BackColor = Theme.BgPrimary, ForeColor = Theme.TextPrimary };
        var table = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(14), ColumnCount = 3 };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 120));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 64));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 36));

        var width = new NumericUpDown { DecimalPlaces = 2, Minimum = 0, Maximum = 2000, Dock = DockStyle.Fill,
            Value = Math.Clamp((decimal)(stroke.Width / 0.0254f), 0, 2000) };
        var type = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
        type.Items.AddRange(["기본값", "파선", "점선", "일점쇄선", "이점쇄선", "실선"]);
        type.SelectedIndex = (int)stroke.Type;
        var junction = new NumericUpDown { DecimalPlaces = 2, Minimum = -1, Maximum = 2000, Dock = DockStyle.Fill,
            Value = -1, Enabled = hasJunction };
        Color color = stroke.Color;
        var colorButton = new Button { Dock = DockStyle.Fill };
        void RefreshColor()
        {
            colorButton.Text = color.IsEmpty ? "기본 색상…" : "색상 변경…";
            colorButton.BackColor = color.IsEmpty ? Theme.BgTertiary : Color.FromArgb(255, color);
            colorButton.ForeColor = color.IsEmpty ? Theme.TextPrimary : color.GetBrightness() < .5 ? Color.White : Color.Black;
        }
        colorButton.Click += (_, _) =>
        {
            using var picker = new ColorDialog { FullOpen = true, Color = color.IsEmpty ? Color.Green : color };
            if (picker.ShowDialog(dialog) == DialogResult.OK) { color = picker.Color; RefreshColor(); }
        };
        RefreshColor();
        Control Caption(string name) => new Label { Text = name, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft };
        for (int i = 0; i < 3; i++) table.RowStyles.Add(new RowStyle(SizeType.Absolute, 35));
        table.Controls.Add(Caption("선 폭 (mil)"), 0, 0); table.Controls.Add(width, 1, 0); table.Controls.Add(colorButton, 2, 0);
        table.Controls.Add(Caption("선 스타일"), 0, 1); table.Controls.Add(type, 1, 1);
        table.Controls.Add(Caption("접합점 크기 (mil)"), 0, 2); table.Controls.Add(junction, 1, 2);
        var hint = Caption("선 폭 0은 기본 폭, 접합점 −1은 현재 크기를 유지합니다.");
        table.Controls.Add(hint, 0, 3); table.SetColumnSpan(hint, 3);
        table.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft };
        var cancel = new Button { Text = "취소", DialogResult = DialogResult.Cancel };
        var apply = new Button { Text = "적용", DialogResult = DialogResult.OK };
        var reset = new Button { Text = "기본값" };
        reset.Click += (_, _) => { width.Value = 0; type.SelectedIndex = 0; color = Color.Empty; junction.Value = -1; RefreshColor(); };
        actions.Controls.AddRange([cancel, apply, reset]);
        table.Controls.Add(actions, 0, 4); table.SetColumnSpan(actions, 3);
        table.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
        dialog.Controls.Add(table);
        dialog.AcceptButton = apply;
        dialog.CancelButton = cancel;
        if (dialog.ShowDialog(owner) != DialogResult.OK) return null;
        return (new SchStroke((float)width.Value * 0.0254f, (StrokeType)type.SelectedIndex, color),
            junction.Value < 0 ? null : (float)junction.Value * 0.0254f);
    }
}
