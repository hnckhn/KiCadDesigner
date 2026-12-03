namespace KiCadDesigner.Controls;

internal sealed record CanvasGrid(float Grid, float Snap, bool Visible, bool SnapEnabled)
{
    private static string SettingsPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "GreenEnco", "KiCadDesigner", "canvas-grid.json");
    private static readonly Dictionary<string, CanvasGrid> Settings = new();
    private static bool _loaded;

    public static CanvasGrid Get(string key, float fallback)
    {
        if (!_loaded)
        {
            _loaded = true;
            try
            {
                if (File.Exists(SettingsPath))
                {
                    var saved = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, CanvasGrid>>(File.ReadAllText(SettingsPath));
                    if (saved != null)
                        foreach (var (name, value) in saved)
                            if (value != null && value.Grid is >= .001f and <= 100f && value.Snap is >= .001f and <= 100f)
                                Settings[name] = value;
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException) { }
        }
        return Settings.GetValueOrDefault(key) ?? new CanvasGrid(fallback, fallback, true, true);
    }

    public static CanvasGrid? Edit(IWin32Window owner, string key, CanvasGrid current)
    {
        using var dialog = new ThemedDialog { Text = "그리드 · 스냅 설정", Width = 410, Height = 230,
            StartPosition = FormStartPosition.CenterParent, FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false, MinimizeBox = false, BackColor = Theme.BgPrimary, ForeColor = Theme.TextPrimary };
        var table = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Padding = new Padding(12) };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 145));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        NumericUpDown AddNumber(string title, float number, int row)
        {
            table.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
            var input = new NumericUpDown { Dock = DockStyle.Fill, DecimalPlaces = 4, Minimum = .001m, Maximum = 100m,
                Increment = .05m, Value = Math.Clamp((decimal)number, .001m, 100m), AccessibleName = title };
            table.Controls.Add(new Label { Text = title, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft }, 0, row);
            table.Controls.Add(input, 1, row);
            return input;
        }
        var grid = AddNumber("그리드 간격 (mm)", current.Grid, 0);
        var snap = AddNumber("스냅 간격 (mm)", current.Snap, 1);
        var visible = new CheckBox { Text = "그리드 표시", Checked = current.Visible, AutoSize = true };
        var enabled = new CheckBox { Text = "그리드에 스냅", Checked = current.SnapEnabled, AutoSize = true };
        table.Controls.Add(visible, 0, 2); table.Controls.Add(enabled, 1, 2);
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, Height = 42 };
        var ok = new Button { Text = "적용", DialogResult = DialogResult.OK };
        var cancel = new Button { Text = "취소", DialogResult = DialogResult.Cancel };
        buttons.Controls.AddRange([cancel, ok]);
        dialog.Controls.Add(table); dialog.Controls.Add(buttons);
        dialog.AcceptButton = ok; dialog.CancelButton = cancel;
        if (dialog.ShowDialog(owner) != DialogResult.OK) return null;
        var result = new CanvasGrid((float)grid.Value, (float)snap.Value, visible.Checked, enabled.Checked);
        Settings[key] = result;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
            File.WriteAllText(SettingsPath, System.Text.Json.JsonSerializer.Serialize(Settings));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return result;
    }
}
