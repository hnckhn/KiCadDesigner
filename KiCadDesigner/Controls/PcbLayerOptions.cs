using System.Text.Json;
using KiCadDesigner.PCB;

namespace KiCadDesigner.Controls;

internal enum PcbLayerDisplay { Normal, DimInactive, ActiveOnly }

internal sealed class PcbLayerOptions : UserControl
{
    private sealed record Preset(string Name, PcbLayer[] Layers, PcbLayer Active, bool Bottom);
    private readonly PcbCanvas _canvas;
    private readonly PcbLayerPanel _panel;
    private readonly ComboBox _presets;
    private readonly ComboBox _modes;
    private readonly List<Preset> _saved = [];
    private bool _refreshing;
    private static readonly string[] BuiltIn =
    [
        "모든 구리 레이어", "모든 레이어", "후면 조립 보기", "후면 레이어",
        "전면 조립 보기", "전면 레이어", "내부 구리 레이어", "레이어 숨김"
    ];
    private static string SettingsPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "GreenEnco", "KiCadDesigner", "pcb-layer-presets.json");

    public PcbLayerOptions(PcbCanvas canvas, PcbLayerPanel panel)
    {
        _canvas = canvas;
        _panel = panel;
        BackColor = Theme.BgSecondary;
        var grid = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 1, Padding = new Padding(12) };
        Controls.Add(grid);
        grid.Controls.Add(new Label { Text = "사전 설정 (Ctrl+Tab)", AutoSize = true });
        _presets = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Top };
        grid.Controls.Add(_presets);
        var actions = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true };
        var save = new Button { Text = "사전 설정 저장…", AutoSize = true };
        var remove = new Button { Text = "삭제…", AutoSize = true };
        actions.Controls.AddRange([save, remove]);
        grid.Controls.Add(actions);
        grid.Controls.Add(new Label { Text = "비활성 레이어", AutoSize = true, Margin = new Padding(0, 12, 0, 4) });
        var modes = _modes = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Top };
        modes.Items.AddRange(["일반 표시", "흐리게 표시", "숨기기"]);
        modes.SelectedIndex = 0;
        grid.Controls.Add(modes);
        var flip = new CheckBox { Text = "반대 면에서 보기", AutoSize = true, Margin = new Padding(0, 12, 0, 0) };
        grid.Controls.Add(flip);
        flip.CheckedChanged += (_, _) =>
        {
            if (flip.Checked != canvas.BottomView) canvas.FlipBoardView();
        };
        canvas.ViewChanged += (_, _) => flip.Checked = canvas.BottomView;
        modes.SelectedIndexChanged += (_, _) => canvas.SetLayerDisplay((PcbLayerDisplay)modes.SelectedIndex);
        _presets.SelectedIndexChanged += (_, _) =>
        {
            if (!_refreshing && _presets.SelectedIndex >= 0) Apply(_presets.SelectedIndex);
        };
        save.Click += (_, _) => SavePreset();
        remove.Click += (_, _) => DeletePreset();
        try
        {
            if (File.Exists(SettingsPath))
                _saved.AddRange(JsonSerializer.Deserialize<List<Preset>>(File.ReadAllText(SettingsPath)) ?? []);
            _saved.RemoveAll(preset => preset == null || string.IsNullOrWhiteSpace(preset.Name) ||
                preset.Layers == null || !Enum.IsDefined(preset.Active));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException) { }
        Populate(-1);
    }

    private void Populate(int index)
    {
        _refreshing = true;
        _presets.Items.Clear();
        _presets.Items.AddRange(BuiltIn.Concat(_saved.Select(preset => preset.Name)).Cast<object>().ToArray());
        _presets.SelectedIndex = index;
        _refreshing = false;
    }

    internal void ShowAllModes() => _modes.SelectedIndex = 0;

    public void Cycle() => _presets.SelectedIndex = (_presets.SelectedIndex + 1) % _presets.Items.Count;

    internal void ClearSelection()
    {
        if (!_refreshing) Populate(-1);
    }

    private void Apply(int index)
    {
        int custom = index - BuiltIn.Length;
        Preset preset;
        if (custom >= 0) preset = _saved[custom];
        else
        {
            var all = Enum.GetValues<PcbLayer>();
            var copper = _canvas.Board.CopperStack();
            bool back = index is 2 or 3;
            bool front = index is 4 or 5;
            var surface = back ? PcbLayer.BCu : PcbLayer.FCu;
            PcbLayer[] layers = index switch
            {
                0 => copper.ToArray(),
                1 => all,
                2 or 4 => [surface, back ? PcbLayer.BSilkS : PcbLayer.FSilkS, PcbLayer.EdgeCuts],
                3 or 5 => all.Where(layer => PcbLayerInfo.Name(layer).StartsWith(back ? "B." : "F.", StringComparison.Ordinal))
                    .Append(PcbLayer.EdgeCuts).ToArray(),
                6 => copper.Where(layer => layer is not (PcbLayer.FCu or PcbLayer.BCu)).ToArray(),
                _ => []
            };
            var active = back || front ? surface : layers.Contains(_canvas.ActiveLayer) ? _canvas.ActiveLayer :
                layers.FirstOrDefault(PcbLayerInfo.IsCopper, _canvas.ActiveLayer);
            preset = new(BuiltIn[index], layers, active, back || !front && _canvas.BottomView);
        }
        _refreshing = true;
        _panel.ApplyLayerPreset(preset.Layers, preset.Active);
        if (_canvas.BottomView != preset.Bottom) _canvas.FlipBoardView();
        _refreshing = false;
    }

    private void SavePreset()
    {
        using var dialog = new InputDialog("사전 설정 이름");
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        string name = dialog.InputText.Trim();
        if (name.Length == 0 || BuiltIn.Contains(name, StringComparer.OrdinalIgnoreCase)) return;
        int existing = _saved.FindIndex(preset => preset.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        var config = new Preset(name, Enum.GetValues<PcbLayer>().Where(_canvas.IsLayerChecked).ToArray(),
            _canvas.ActiveLayer, _canvas.BottomView);
        if (existing < 0)
        {
            existing = _saved.Count;
            _saved.Add(config);
        }
        else _saved[existing] = config;
        Populate(existing + BuiltIn.Length);
        Store();
    }

    private void DeletePreset()
    {
        int index = _presets.SelectedIndex - BuiltIn.Length;
        if (index < 0) return;
        if (MessageBox.Show(this, $"'{_saved[index].Name}' 사전 설정을 삭제할까요?", "레이어 표시 옵션",
            MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        _saved.RemoveAt(index);
        Populate(-1);
        Store();
    }

    private void Store()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
            File.WriteAllText(SettingsPath, JsonSerializer.Serialize(_saved));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, error.Message, "레이어 사전 설정", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }
}
