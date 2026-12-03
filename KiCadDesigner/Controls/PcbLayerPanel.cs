using KiCadDesigner.PCB;

namespace KiCadDesigner.Controls;

public class PcbLayerPanel : Panel
{
    public event EventHandler<PcbLayer>? LayerSelected;

    private PcbCanvas? _canvas;
    private PcbLayer _active = PcbLayer.FCu;
    private bool _updatingAppearance;
    private bool _applyingLayerPreset;
    private readonly TabPage _optionsTab;
    private readonly TabPage _objectsTab;
    private readonly TabPage _netsTab;
    private readonly TabPage _componentsTab;
    private PcbLayerOptions? _options;
    private readonly Dictionary<PcbLayer, (CheckBox Check, Panel Swatch, Button Label)> _rows = new();
    private readonly ComboBox _appearanceLayer;
    private readonly Button _color;
    private readonly NumericUpDown _opacity;

    internal static readonly PcbLayer[] Layers = [PcbLayer.FCu, PcbLayer.BCu, PcbLayer.In1Cu, PcbLayer.In2Cu, PcbLayer.In3Cu, PcbLayer.In4Cu,
        .. Enum.GetValues<PcbLayer>().Where(layer => !PcbLayerInfo.IsCopper(layer)),
        .. PcbLayerInfo.CopperLayers.Where(layer => (int)layer is >= 5 and <= 30)];

    public PcbLayerPanel()
    {
        BackColor = Theme.BgSecondary;
        Width = Theme.RightPanelWidth;

        var tabs = CreateLayerTabs();
        var visibility = new TabPage("레이어") { BackColor = Theme.BgSecondary };
        var appearance = new TabPage("색상 · 투명도") { BackColor = Theme.BgSecondary };
        _optionsTab = new TabPage("표시 옵션") { BackColor = Theme.BgSecondary, AutoScroll = true };
        tabs.SizeMode = TabSizeMode.Normal;
        _objectsTab = new TabPage("객체") { BackColor = Theme.BgSecondary };
        _netsTab = new TabPage("넷") { BackColor = Theme.BgSecondary };
        _componentsTab = new TabPage("부품") { BackColor = Theme.BgSecondary };
        tabs.TabPages.AddRange([visibility, _objectsTab, _netsTab, _componentsTab, appearance, _optionsTab]);
        Controls.Add(tabs);

        BuildVisibilityTab(visibility, Layers, BuildLayerRow, show =>
        {
            if (_canvas == null) return;
            ApplyLayerPreset(show ? Enum.GetValues<PcbLayer>() : [], _active);
            _options?.ClearSelection();
            if (show) _options?.ShowAllModes();
        });

        var grid = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.LeftToRight, Dock = DockStyle.Bottom, WrapContents = false,
            Height = 48, Padding = new Padding(5), BackColor = Theme.BgTertiary
        };
        foreach (float step in new[] { 0.25f, 1f, 2.54f })
        {
            var button = NewButton($"{step:0.##} mm");
            button.Click += (_, _) => { if (_canvas != null) { _canvas.GridMm = step; _canvas.Invalidate(); } };
            grid.Controls.Add(button);
        }
        visibility.Controls.Add(grid);

        var settings = new TableLayoutPanel
        {
            Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, Padding = new Padding(12, 12, 12, 8)
        };
        settings.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 93));
        settings.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        appearance.Controls.Add(settings);

        _appearanceLayer = new ComboBox
        {
            Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList,
            BackColor = Theme.BgPrimary, ForeColor = Theme.TextPrimary, Font = Theme.FontNormal
        };
        _appearanceLayer.Items.AddRange(Layers.Select(l => (object)new LayerChoice(l)).ToArray());
        AddSetting(settings, "레이어", _appearanceLayer);

        _color = NewButton("색상 변경");
        _color.Dock = DockStyle.Fill;
        _color.UseVisualStyleBackColor = false;
        AddSetting(settings, "색상", _color);

        _opacity = new NumericUpDown
        {
            Dock = DockStyle.Fill, Minimum = 0, Maximum = 100, Increment = 5,
            BackColor = Theme.BgPrimary, ForeColor = Theme.TextPrimary, Font = Theme.FontNormal,
            AccessibleName = "레이어 불투명도 (%)"
        };
        AddSetting(settings, "불투명도 %", _opacity);
        var reset = NewButton("이 레이어 기본값");
        AddSetting(settings, "", reset);

        _appearanceLayer.SelectedIndexChanged += (_, _) => RefreshAppearanceEditor();
        _color.Click += (_, _) =>
        {
            if (_canvas == null || _appearanceLayer.SelectedItem is not LayerChoice choice) return;
            using var dialog = new ColorDialog { Color = _canvas.LayerAppearance.BaseColor(choice.Layer), FullOpen = true };
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            _canvas.LayerAppearance.SetColor(choice.Layer, dialog.Color);
            RefreshLayerAppearance();
        };
        _opacity.ValueChanged += (_, _) =>
        {
            if (_updatingAppearance || _canvas == null || _appearanceLayer.SelectedItem is not LayerChoice choice) return;
            _canvas.LayerAppearance.SetOpacity(choice.Layer, (int)_opacity.Value);
            RefreshLayerAppearance();
        };
        reset.Click += (_, _) =>
        {
            if (_canvas == null || _appearanceLayer.SelectedItem is not LayerChoice choice) return;
            _canvas.LayerAppearance.Reset(choice.Layer);
            RefreshLayerAppearance();
        };
        _appearanceLayer.SelectedIndex = 0;
        SetActive(PcbLayer.FCu);
    }

    internal static TabControl CreateLayerTabs()
    {
        var tabs = new ThemedTabControl
        {
            Dock = DockStyle.Fill, SizeMode = TabSizeMode.Fixed, ItemSize = new Size(124, 35),
            DrawMode = TabDrawMode.OwnerDrawFixed
        };
        tabs.SizeMode = TabSizeMode.Normal;
        return tabs;
    }

    internal static void BuildVisibilityTab(Control visibility, IEnumerable<PcbLayer> layers,
        Func<PcbLayer, int, Control> buildRow, Action<bool> setAll, bool wrapBulk = false)
    {
        var bulk = new FlowLayoutPanel
        {
            Dock = DockStyle.Top, Height = 42, Padding = new Padding(4), WrapContents = wrapBulk,
            AutoSize = wrapBulk, AutoSizeMode = AutoSizeMode.GrowAndShrink
        };
        foreach (bool show in new[] { true, false })
        {
            var button = NewButton(show ? "모든 레이어 표시" : "모든 레이어 숨기기");
            button.AutoSize = true;
            button.Click += (_, _) => setAll(show);
            bulk.Controls.Add(button);
        }
        var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Theme.BgSecondary };
        int rowHeight = Math.Max(44, Theme.FontNormal.Height + 24);
        int rowTop = 6;
        foreach (var layer in layers)
        {
            var row = buildRow(layer, rowHeight);
            row.Location = new Point(6, rowTop);
            scroll.Controls.Add(row);
            rowTop += rowHeight + 3;
        }
        scroll.AutoScrollMinSize = new Size(0, rowTop + 5);
        void FitRows()
        {
            int rowWidth = Math.Max(120, scroll.ClientSize.Width - 12);
            foreach (Control row in scroll.Controls)
                row.Width = rowWidth;
        }
        scroll.Resize += (_, _) => FitRows();
        FitRows();
        visibility.Controls.Add(scroll);
        visibility.Controls.Add(bulk);
    }

    private Control BuildLayerRow(PcbLayer layer, int height)
    {
        var (row, check, swatch, label) = CreateLayerRow(layer, height, PcbLayerInfo.VisibleByDefault(layer));
        _rows[layer] = (check, swatch, label);
        check.CheckedChanged += (_, _) =>
        {
            if (!_applyingLayerPreset)
            {
                _canvas?.SetLayerVisibility(layer, check.Checked);
                _options?.ClearSelection();
            }
            RefreshSwatch(layer);
        };
        label.Click += (_, _) =>
        {
            if (_canvas?.RequestRoutingLayer(layer) == true) return;
            SetActive(layer);
            LayerSelected?.Invoke(this, layer);
        };
        return row;
    }

    internal static (Panel Row, CheckBox Check, Panel Swatch, Button Label) CreateLayerRow(PcbLayer layer, int height, bool visible)
    {
        var row = new Panel
        {
            Width = 240, Height = height, BackColor = Theme.BgSecondary
        };
        var check = new CheckBox
        {
            Checked = visible, AutoSize = false, Width = 21, Height = 24,
            Left = 7, Top = (height - 24) / 2, AccessibleName = PcbLayerInfo.Name(layer) + " 표시"
        };
        var swatch = new Panel
        {
            Width = 15, Height = 15, Left = 35, Top = (height - 15) / 2
        };
        var label = NewButton(PcbLayerInfo.Name(layer) + LayerDescription(layer));
        label.AutoSize = false;
        label.SetBounds(58, 2, row.Width - 62, height - 4);
        label.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        label.TextAlign = ContentAlignment.MiddleLeft;
        label.AutoEllipsis = true;
        label.FlatAppearance.BorderSize = 0;

        row.Controls.AddRange([check, swatch, label]);
        return (row, check, swatch, label);
    }

    private static string LayerDescription(PcbLayer layer) => layer switch
    {
        PcbLayer.FMask or PcbLayer.BMask => "  마스크",
        PcbLayer.FPaste or PcbLayer.BPaste => "  페이스트",
        PcbLayer.FSilkS or PcbLayer.BSilkS => "  실크",
        PcbLayer.FFab or PcbLayer.BFab => "  제작 도면",
        PcbLayer.FCrtYd or PcbLayer.BCrtYd => "  코트야드",
        _ => ""
    };

    internal void CyclePreset() => _options?.Cycle();

    internal void ApplyLayerPreset(IEnumerable<PcbLayer> layers, PcbLayer active)
    {
        _applyingLayerPreset = true;
        var selected = layers.ToHashSet();
        foreach (var (layer, row) in _rows) row.Check.Checked = selected.Contains(layer);
        SetActive(active);
        _canvas?.SetVisibleLayers(selected);
        _applyingLayerPreset = false;
    }

    internal void SetRoutingActive(PcbLayer layer)
    {
        if (_rows.TryGetValue(layer, out var row)) row.Check.Checked = true;
        SetActive(layer);
    }

    public void SetActive(PcbLayer layer)
    {
        _active = layer;
        if (_canvas != null)
        {
            _canvas.ActiveLayer = layer;
            _canvas.RefreshSelectionForLayers();
            if (!_applyingLayerPreset) _options?.ClearSelection();
        }
        _appearanceLayer.SelectedIndex = Array.IndexOf(Layers, layer);
        RefreshLayerAppearance();
    }

    public void Attach(PcbCanvas canvas)
    {
        _canvas = canvas;
        _objectsTab.Controls.Add(new PcbObjectsPanel(canvas) { Dock = DockStyle.Fill });
        _netsTab.Controls.Add(new PcbNetsPanel(canvas) { Dock = DockStyle.Fill });
        _options = new PcbLayerOptions(canvas, this) { Dock = DockStyle.Fill };
        _optionsTab.Controls.Add(_options);
        canvas.LayerAppearance.Load();
        foreach (var (layer, row) in _rows)
            canvas.SetLayerVisibility(layer, row.Check.Checked);
        RefreshLayerAppearance();
    }

    internal void AttachComponents(PcbCanvas canvas, Func<Func<PcbFootprint, string>> locate, Action<PcbFootprint> open)
    {
        _componentsTab.Controls.Add(new PcbComponentsPanel(canvas, locate, open));
    }

    internal void RevealComponentLayer(PcbLayer layer)
    {
        if (_canvas == null || !_rows.TryGetValue(layer, out var row)) return;
        row.Check.Checked = true;
        _canvas.ActiveLayer = layer;
        SetRoutingActive(layer);
        LayerSelected?.Invoke(this, layer);
    }

    public void RefreshLayerAppearance()
    {
        foreach (var layer in Layers) RefreshSwatch(layer);
        RefreshAppearanceEditor();
        _canvas?.Invalidate();
    }

    private void RefreshSwatch(PcbLayer layer)
    {
        var row = _rows[layer];
        row.Swatch.BackColor = row.Check.Checked
            ? _canvas?.LayerAppearance.BaseColor(layer) ?? PcbLayerInfo.Get(layer) : Theme.BorderDefault;
        row.Label.BackColor = _active == layer ? Theme.BgSelected : Theme.BgSecondary;
    }

    private void RefreshAppearanceEditor()
    {
        if (_appearanceLayer.SelectedItem is not LayerChoice choice) return;
        var color = _canvas?.LayerAppearance.BaseColor(choice.Layer) ?? PcbLayerInfo.Get(choice.Layer);
        _color.BackColor = color;
        _color.ForeColor = color.GetBrightness() > 0.52f ? Color.Black : Color.White;
        _updatingAppearance = true;
        _opacity.Value = _canvas?.LayerAppearance.Opacity(choice.Layer) ?? 100;
        _updatingAppearance = false;
    }

    internal static void AddSetting(TableLayoutPanel table, string title, Control input)
    {
        int index = table.RowCount++;
        table.RowStyles.Add(new RowStyle(SizeType.Absolute, 43));
        table.Controls.Add(new Label { Text = title, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft,
            ForeColor = Theme.TextPrimary, Font = Theme.FontNormal }, 0, index);
        table.Controls.Add(input, 1, index);
    }

    internal static Button NewButton(string text)
    {
        var button = new Button { Text = text, AutoSize = true, Height = 31,
            FlatStyle = FlatStyle.Flat, ForeColor = Theme.TextPrimary, BackColor = Theme.BgTertiary,
            Font = Theme.FontNormal };
        button.FlatAppearance.BorderColor = Theme.BorderDefault;
        return button;
    }

    private sealed record LayerChoice(PcbLayer Layer)
    {
        public override string ToString() => PcbLayerInfo.Name(Layer) + LayerDescription(Layer);
    }
}

