using System.Text.Json;
using KiCadDesigner.PCB;
using Node = KiCadDesigner.PCB.PcbFileIo.SNode;

namespace KiCadDesigner.Controls;

internal sealed partial class LibraryEditor
{
    private enum FootprintObject { Pads, Graphics, References, Values, Text }
    private readonly HashSet<FootprintObject> _hiddenObjects = [];
    private readonly Dictionary<FootprintObject, int> _objectOpacity = [];
    private readonly PcbLayerAppearance _footprintAppearance = new("footprint-layer-appearance.json");
    private readonly Dictionary<string, Color> _libraryNetColors = new(StringComparer.Ordinal);
    private readonly HashSet<string> _hiddenLibraryNets = new(StringComparer.Ordinal);
    private string? _highlightedLibraryNet;
    private bool _useNetColors = true;
    private bool _bottomLibraryView;
    private PcbLayerDisplay _layerDisplay;
    private ComboBox? _displayModeBox, _libraryPresets;
    private Action? FootprintAppearanceChanged;
    private Action? GridVisibilityChanged;
    private Action? FootprintContentChanged;
    private readonly List<LibraryPreset> _customPresets = [];
    private sealed record LibraryPreset(string Name, PcbLayer[] Layers, PcbLayer Active, bool Bottom);
    private static readonly string[] StandardPresets = ["모든 구리 레이어", "모든 레이어", "후면 조립 보기",
        "후면 레이어", "전면 조립 보기", "전면 레이어", "내부 구리 레이어", "레이어 숨김"];
    private static string LibraryPresetsFile => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "GreenEnco", "KiCadDesigner", "footprint-layer-presets.json");
    private PcbLayer ActiveLibraryLayer => PcbFileIo.ParseLayer(_layer.SelectedItem as string ?? "F.SilkS");

    private static FootprintObject ObjectKind(Node node) => node.Name switch
    {
        "pad" => FootprintObject.Pads,
        "property" or "fp_text" when node.StrAt(0).Equals("Reference", StringComparison.OrdinalIgnoreCase)
            => FootprintObject.References,
        "property" or "fp_text" when node.StrAt(0).Equals("Value", StringComparison.OrdinalIgnoreCase)
            => FootprintObject.Values,
        "property" or "fp_text" => FootprintObject.Text,
        _ => FootprintObject.Graphics
    };

    private static string LibraryNet(Node node)
    {
        var net = node.Child("net");
        if (net == null) return "";
        if (net.RawAtoms.Count > 1) return net.StrAt(1);
        if (net.RawAtoms.Count == 1 && net.RawAtoms[0].StartsWith('"')) return net.StrAt(0);
        return "";
    }

    private bool FootprintObjectShown(Node node) =>
        !_hiddenObjects.Contains(ObjectKind(node)) && !_hiddenLibraryNets.Contains(LibraryNet(node));

    private Color FootprintInk(Node node)
    {
        string layer = node.Child("layer")?.StrAt(0) ?? "";
        if (node.Name == "pad")
        {
            var layers = node.Child("layers")?.Atoms ?? [];
            bool On(PcbLayer candidate) => layers.Contains(PcbLayerInfo.Name(candidate)) ||
                (PcbLayerInfo.IsCopper(candidate) && layers.Contains("*.Cu"));
            var visible = _layers.Keys.Where(candidate => On(candidate) && IsLibraryLayerVisible(candidate)).ToArray();
            var surface = _bottomLibraryView ? PcbLayer.BCu : PcbLayer.FCu;
            var paintLayer = visible.Contains(ActiveLibraryLayer) ? ActiveLibraryLayer :
                visible.Contains(surface) ? surface : visible.FirstOrDefault(candidate => PcbLayerInfo.IsCopper(candidate),
                visible.FirstOrDefault(layers.Contains("B.Cu") ? PcbLayer.BCu : PcbLayer.FCu));
            layer = PcbLayerInfo.Name(paintLayer);
        }
        var parsed = PcbFileIo.ParseLayer(layer);
        bool known = PcbFileIo.IsKnownLayer(layer);
        Color paint = known ? _footprintAppearance.Paint(parsed) : Color.LightGray;
        string net = LibraryNet(node);
        if (_useNetColors && _libraryNetColors.TryGetValue(net, out var netColor))
            paint = Color.FromArgb(paint.A, netColor);
        float alpha = paint.A * _objectOpacity.GetValueOrDefault(ObjectKind(node), 100) / 100f;
        if (known && _layerDisplay == PcbLayerDisplay.DimInactive && parsed != ActiveLibraryLayer) alpha *= 0.3f;
        if (_highlightedLibraryNet != null && net != _highlightedLibraryNet) alpha *= 0.28f;
        return Color.FromArgb((int)alpha, paint);
    }

    private TabPage BuildObjectsTab()
    {
        var page = NewLibraryTab("객체");
        var rows = SettingsTable(page, 2);
        foreach (var (kind, caption, opacity) in new[]
        {
            (FootprintObject.Pads, "패드", true), (FootprintObject.Graphics, "그래픽", true),
            (FootprintObject.References, "참조", false), (FootprintObject.Values, "값", false),
            (FootprintObject.Text, "풋프린트 텍스트", false)
        })
        {
            int row = rows.RowCount++;
            rows.RowStyles.Add(new RowStyle(SizeType.Absolute, 31));
            var check = new CheckBox { Text = caption, Checked = true, Dock = DockStyle.Fill };
            check.CheckedChanged += (_, _) =>
            {
                if (check.Checked) _hiddenObjects.Remove(kind); else _hiddenObjects.Add(kind);
                if (!check.Checked && _selected != null && _selected != _item && ObjectKind(_selected) == kind)
                    Select(_item);
                _canvas.Invalidate();
            };
            rows.Controls.Add(check, 0, row);
            if (!opacity) continue;
            var bar = new TrackBar { Maximum = 100, Value = 100, TickStyle = TickStyle.None,
                Dock = DockStyle.Fill, AccessibleName = caption + " 불투명도" };
            bar.ValueChanged += (_, _) => { _objectOpacity[kind] = bar.Value; _canvas.Invalidate(); };
            rows.Controls.Add(bar, 1, row);
        }
        var grid = new CheckBox { Text = "그리드", Checked = _grid, Dock = DockStyle.Fill };
        grid.CheckedChanged += (_, _) => SetLibraryGrid(grid.Checked);
        GridVisibilityChanged += () => grid.Checked = _grid;
        rows.Controls.Add(grid, 0, rows.RowCount++);
        return page;
    }

    private void SetLibraryGrid(bool show)
    {
        if (_grid == show) return;
        _grid = show;
        GridVisibilityChanged?.Invoke();
        _canvas.Invalidate();
    }

    private TabPage BuildNetsTab()
    {
        var page = NewLibraryTab("넷");
        var search = new TextBox { Dock = DockStyle.Top, PlaceholderText = "넷 이름 검색" };
        var list = new ListView { Dock = DockStyle.Fill, CheckBoxes = true, View = View.Details,
            FullRowSelect = true, HideSelection = false, MultiSelect = false };
        list.Columns.Add("넷 이름", 155);
        list.Columns.Add("패드", 60);
        var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true };
        var color = PcbLayerPanel.NewButton("넷 색상");
        var clear = PcbLayerPanel.NewButton("강조 해제");
        var useColor = new CheckBox { Text = "넷 색상 표시", Checked = true, AutoSize = true };
        bottom.Controls.AddRange([color, clear, useColor]);
        var empty = new Label { Text = "풋프린트에 연결된 넷이 없습니다.", Dock = DockStyle.Top, Height = 42,
            TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(6, 0, 0, 0) };
        page.Controls.Add(list);
        page.Controls.Add(empty);
        page.Controls.Add(search);
        page.Controls.Add(bottom);
        bool refreshing = false;
        string? SelectedNet() => list.SelectedItems.Count == 1 ? list.SelectedItems[0].Text : null;
        void Refresh()
        {
            var entries = EditableObjects().Where(node => node.Name == "pad").GroupBy(LibraryNet)
                .Where(group => group.Key.Length > 0).OrderBy(group => group.Key).ToArray();
            empty.Visible = entries.Length == 0;
            refreshing = true;
            list.BeginUpdate();
            list.Items.Clear();
            foreach (var group in entries.Where(group => group.Key.Contains(search.Text.Trim(), StringComparison.OrdinalIgnoreCase)))
            {
                var item = new ListViewItem([group.Key, group.Count().ToString()])
                    { Checked = !_hiddenLibraryNets.Contains(group.Key) };
                if (_libraryNetColors.TryGetValue(group.Key, out var ink)) item.ForeColor = ink;
                list.Items.Add(item);
            }
            list.EndUpdate();
            refreshing = false;
        }
        page.VisibleChanged += (_, _) => { if (page.Visible) Refresh(); };
        FootprintContentChanged += () => { if (page.Visible) Refresh(); };
        search.TextChanged += (_, _) => Refresh();
        list.ItemChecked += (_, e) =>
        {
            if (refreshing) return;
            if (e.Item.Checked) _hiddenLibraryNets.Remove(e.Item.Text); else _hiddenLibraryNets.Add(e.Item.Text);
            _canvas.Invalidate();
        };
        list.DoubleClick += (_, _) => { _highlightedLibraryNet = SelectedNet(); _canvas.Invalidate(); };
        clear.Click += (_, _) => { _highlightedLibraryNet = null; _canvas.Invalidate(); };
        useColor.CheckedChanged += (_, _) => { _useNetColors = useColor.Checked; _canvas.Invalidate(); };
        color.Click += (_, _) =>
        {
            if (SelectedNet() is not { } name) return;
            using var dialog = new ColorDialog { Color = _libraryNetColors.GetValueOrDefault(name, Color.Gold), FullOpen = true };
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            _libraryNetColors[name] = dialog.Color;
            Refresh();
            _canvas.Invalidate();
        };
        return page;
    }

    private TabPage BuildComponentsTab()
    {
        var page = NewLibraryTab("부품");
        var list = new ListView { View = View.Details, Dock = DockStyle.Fill, FullRowSelect = true };
        list.Columns.Add("참조", 65);
        list.Columns.Add("풋프린트", 150);
        list.Columns.Add("패드", 55);
        var info = new Label { Dock = DockStyle.Bottom, Height = 48, Padding = new Padding(6, 2, 6, 0),
            AutoEllipsis = true };
        var zoom = PcbLayerPanel.NewButton("풋프린트 위치로 이동");
        zoom.Dock = DockStyle.Bottom;
        void FocusComponent()
        {
            if (_item == null) return;
            Select(_item);
            _canvas.Fit();
            _canvas.Focus();
        }
        void Refresh()
        {
            list.Items.Clear();
            zoom.Enabled = _item != null;
            info.Text = _path ?? "";
            if (_item == null) return;
            string reference = _item.Children.Find(node => node.Name == "property" && node.StrAt(0) == "Reference")?.StrAt(1)
                ?? _item.Children.Find(node => node.Name == "fp_text" && node.StrAt(0) == "reference")?.StrAt(1) ?? "";
            list.Items.Add(new ListViewItem([reference, _item.StrAt(0),
                _item.Children.Count(node => node.Name == "pad").ToString()]));
        }
        zoom.Click += (_, _) => FocusComponent();
        list.DoubleClick += (_, _) => FocusComponent();
        page.VisibleChanged += (_, _) => { if (page.Visible) Refresh(); };
        FootprintContentChanged += () => { if (page.Visible) Refresh(); };
        page.Controls.Add(list);
        page.Controls.Add(zoom);
        page.Controls.Add(info);
        return page;
    }

    private TabPage BuildLayerAppearanceTab()
    {
        var page = NewLibraryTab("색상 · 투명도");
        var table = SettingsTable(page, 2);
        var choice = new ComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList };
        choice.Items.AddRange(PcbLayerPanel.Layers.Select(PcbLayerInfo.Name).ToArray());
        var color = PcbLayerPanel.NewButton("색상 변경");
        color.Dock = DockStyle.Fill;
        color.UseVisualStyleBackColor = false;
        var opacity = new NumericUpDown { Dock = DockStyle.Fill, Maximum = 100, Increment = 5,
            AccessibleName = "레이어 불투명도 (%)" };
        var reset = PcbLayerPanel.NewButton("이 레이어 기본값");
        PcbLayerPanel.AddSetting(table, "레이어", choice);
        PcbLayerPanel.AddSetting(table, "색상", color);
        PcbLayerPanel.AddSetting(table, "불투명도 %", opacity);
        PcbLayerPanel.AddSetting(table, "", reset);
        bool refreshing = false;
        PcbLayer ChosenLayer() => PcbFileIo.ParseLayer(choice.SelectedItem as string ?? "F.Cu");
        void Refresh()
        {
            refreshing = true;
            color.BackColor = _footprintAppearance.BaseColor(ChosenLayer());
            color.ForeColor = color.BackColor.GetBrightness() > 0.52f ? Color.Black : Color.White;
            opacity.Value = _footprintAppearance.Opacity(ChosenLayer());
            refreshing = false;
            FootprintAppearanceChanged?.Invoke();
            _canvas.Invalidate();
        }
        choice.SelectedIndexChanged += (_, _) => Refresh();
        opacity.ValueChanged += (_, _) =>
        {
            if (refreshing) return;
            _footprintAppearance.SetOpacity(ChosenLayer(), (int)opacity.Value);
            Refresh();
        };
        color.Click += (_, _) =>
        {
            using var dialog = new ColorDialog { Color = color.BackColor, FullOpen = true };
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            _footprintAppearance.SetColor(ChosenLayer(), dialog.Color);
            Refresh();
        };
        reset.Click += (_, _) => { _footprintAppearance.Reset(ChosenLayer()); Refresh(); };
        choice.SelectedIndex = 0;
        return page;
    }

    private TabPage BuildDisplayOptionsTab()
    {
        var page = NewLibraryTab("표시 옵션");
        var table = SettingsTable(page, 1);
        table.Controls.Add(new Label { Text = "사전 설정 (Ctrl+Tab)", AutoSize = true });
        var presets = _libraryPresets = new ComboBox { Dock = DockStyle.Top, DropDownStyle = ComboBoxStyle.DropDownList };
        table.Controls.Add(presets);
        var actions = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true };
        var save = PcbLayerPanel.NewButton("사전 설정 저장…");
        var remove = PcbLayerPanel.NewButton("삭제…");
        actions.Controls.AddRange([save, remove]);
        table.Controls.Add(actions);
        table.Controls.Add(new Label { Text = "비활성 레이어", AutoSize = true });
        var modes = _displayModeBox = new ComboBox { Dock = DockStyle.Top, DropDownStyle = ComboBoxStyle.DropDownList };
        modes.Items.AddRange(["일반 표시", "흐리게 표시", "숨기기"]);
        modes.SelectedIndex = 0;
        modes.SelectedIndexChanged += (_, _) => { _layerDisplay = (PcbLayerDisplay)modes.SelectedIndex; _canvas.Invalidate(); };
        table.Controls.Add(modes);
        var flip = new CheckBox { Text = "반대 면에서 보기", AutoSize = true };
        flip.CheckedChanged += (_, _) =>
        {
            if (_bottomLibraryView == flip.Checked) return;
            _bottomLibraryView = flip.Checked;
            _canvas.MirrorHorizontally();
        };
        table.Controls.Add(flip);
        try
        {
            if (File.Exists(LibraryPresetsFile))
                _customPresets.AddRange((JsonSerializer.Deserialize<List<LibraryPreset>>(File.ReadAllText(LibraryPresetsFile)) ?? [])
                    .Where(preset => preset != null && !string.IsNullOrWhiteSpace(preset.Name) && preset.Layers != null));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException) { }
        bool refreshing = false;
        void Populate(int index)
        {
            refreshing = true;
            presets.Items.Clear();
            presets.Items.AddRange(StandardPresets.Concat(_customPresets.Select(item => item.Name)).ToArray());
            presets.SelectedIndex = index;
            remove.Enabled = index >= StandardPresets.Length;
            refreshing = false;
        }
        void Store()
        {
            Run(() =>
            {
                Directory.CreateDirectory(Path.GetDirectoryName(LibraryPresetsFile)!);
                File.WriteAllText(LibraryPresetsFile, JsonSerializer.Serialize(_customPresets));
            });
        }
        presets.SelectedIndexChanged += (_, _) =>
        {
            int index = presets.SelectedIndex;
            if (refreshing || index < 0) return;
            var preset = index < StandardPresets.Length ? DefaultLibraryPreset(index) : _customPresets[index - StandardPresets.Length];
            var layers = preset.Layers.ToHashSet();
            foreach (var (layer, check) in _layers) check.Checked = layers.Contains(layer);
            _layer.SelectedItem = PcbLayerInfo.Name(preset.Active);
            flip.Checked = preset.Bottom;
            remove.Enabled = index >= StandardPresets.Length;
            _canvas.Invalidate();
        };
        save.Click += (_, _) =>
        {
            using var dialog = new InputDialog("사전 설정 이름");
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            string name = dialog.InputText.Trim();
            if (name.Length == 0 || StandardPresets.Contains(name, StringComparer.OrdinalIgnoreCase)) return;
            int index = _customPresets.FindIndex(preset => preset.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            var preset = new LibraryPreset(name, _layers.Where(pair => pair.Value.Checked).Select(pair => pair.Key).ToArray(),
                ActiveLibraryLayer, _bottomLibraryView);
            if (index < 0) { index = _customPresets.Count; _customPresets.Add(preset); }
            else _customPresets[index] = preset;
            Populate(index + StandardPresets.Length);
            Store();
        };
        remove.Click += (_, _) =>
        {
            int index = presets.SelectedIndex - StandardPresets.Length;
            if (index < 0 || MessageBox.Show(this, "선택한 사전 설정을 삭제할까요?", "표시 옵션",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            _customPresets.RemoveAt(index);
            Populate(-1);
            Store();
        };
        Populate(-1);
        return page;
    }

    private LibraryPreset DefaultLibraryPreset(int index)
    {
        bool back = index is 2 or 3;
        bool front = index is 4 or 5;
        PcbLayer side = back ? PcbLayer.BCu : PcbLayer.FCu;
        var all = PcbLayerPanel.Layers;
        PcbLayer[] layers = index switch
        {
            0 => all.Where(PcbLayerInfo.IsCopper).ToArray(),
            1 => all,
            2 or 4 => [side, back ? PcbLayer.BSilkS : PcbLayer.FSilkS, PcbLayer.EdgeCuts],
            3 or 5 => all.Where(layer => PcbLayerInfo.Name(layer).StartsWith(back ? "B." : "F.", StringComparison.Ordinal))
                .Append(PcbLayer.EdgeCuts).ToArray(),
            6 => all.Where(layer => PcbLayerInfo.IsCopper(layer) && layer is not (PcbLayer.FCu or PcbLayer.BCu)).ToArray(),
            _ => []
        };
        PcbLayer active = back || front ? side : layers.Contains(ActiveLibraryLayer) ? ActiveLibraryLayer :
            layers.FirstOrDefault(ActiveLibraryLayer);
        return new(StandardPresets[index], layers, active, back || (!front && _bottomLibraryView));
    }

    private static TabPage NewLibraryTab(string title) => new(title) { AutoScroll = true, BackColor = Theme.BgSecondary };

    private static TableLayoutPanel SettingsTable(Control page, int columns)
    {
        var table = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = columns, Padding = new Padding(8) };
        if (columns == 2)
        {
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 53));
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 47));
        }
        page.Controls.Add(table);
        return table;
    }
}
