using System.Drawing.Drawing2D;
using KiCadDesigner.PCB;
using Node = KiCadDesigner.PCB.PcbFileIo.SNode;

namespace KiCadDesigner.Controls;

internal sealed partial class LibraryEditor
{
    private Control BuildSymbolFieldVisibility()
    {
        var row = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true,
            Padding = new Padding(8, 0, 8, 4) };
        row.Controls.Add(new Label { Text = "필드 표시", AutoSize = true, ForeColor = Theme.TextPrimary,
            Margin = new Padding(2, 5, 8, 0) });
        foreach (string field in new[] { "이름", "Reference", "Value", "Footprint", "Datasheet", "Description",
                     "ki_keywords", "ki_fp_filters" })
        {
            var group = new FlowLayoutPanel { AutoSize = true, WrapContents = false,
                Margin = new Padding(3, 0, 6, 2) };
            bool showByDefault = field is "Reference" or "Value" or "Footprint" or "Datasheet" or "Description";
            var eye = new VisibilityButton(field, visible =>
            {
                if (!visible && _selected is { Name: "property" } selected &&
                    selected.StrAt(0).Equals(field, StringComparison.OrdinalIgnoreCase))
                    Select(_item);
                _canvas.Invalidate();
            }, showByDefault);
            if (field == "이름") _symbolNameVisibility = eye;
            else _fieldVisibility.Add(field, eye);
            var label = new Label { Text = field, AutoSize = true, ForeColor = Theme.TextPrimary,
                Margin = new Padding(1, 5, 0, 0), Cursor = Cursors.Hand };
            label.Click += (_, _) => eye.Checked = !eye.Checked;
            group.Controls.AddRange([eye, label]);
            row.Controls.Add(group);
        }
        return row;
    }

    private bool IsSymbolFieldShown(Node node) =>
        !_fieldVisibility.TryGetValue(node.StrAt(0), out var toggle) || toggle.Checked;

    private Control BuildLayerPanel()
    {
        var tabs = PcbLayerPanel.CreateLayerTabs();
        var page = new TabPage("레이어") { BackColor = Theme.BgSecondary };
        _footprintAppearance.Load();
        tabs.TabPages.AddRange([page, BuildObjectsTab(), BuildNetsTab(), BuildComponentsTab(),
            BuildLayerAppearanceTab(), BuildDisplayOptionsTab()]);
        PcbLayerPanel.BuildVisibilityTab(page, PcbLayerPanel.Layers, (layer, height) =>
        {
            var (row, check, swatch, label) = PcbLayerPanel.CreateLayerRow(layer, height, true);
            _layers.Add(layer, check);
            _layerLabels.Add(layer, label);
            void RefreshSwatch() => swatch.BackColor = check.Checked ? _footprintAppearance.BaseColor(layer) : Theme.BorderDefault;
            FootprintAppearanceChanged += RefreshSwatch;
            RefreshSwatch();
            check.CheckedChanged += (_, _) => { RefreshSwatch(); _canvas.Invalidate(); };
            label.Click += (_, _) => _layer.SelectedItem = PcbLayerInfo.Name(layer);
            return row;
        }, show =>
        {
            foreach (var check in _layers.Values) check.Checked = show;
            if (show && _displayModeBox != null) _displayModeBox.SelectedIndex = 0;
        }, wrapBulk: true);
        var grid = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 48, Padding = new Padding(5),
            BackColor = Theme.BgTertiary, WrapContents = false };
        foreach (float step in new[] { 0.25f, 1f, 2.54f })
        {
            var button = PcbLayerPanel.NewButton($"{step:0.##} mm");
            button.Click += (_, _) => _gridSize.SelectedItem = step;
            grid.Controls.Add(button);
        }
        page.Controls.Add(grid);
        void RefreshActive()
        {
            foreach (var (layer, label) in _layerLabels)
                label.BackColor = Equals(_layer.SelectedItem, PcbLayerInfo.Name(layer)) ? Theme.BgSelected : Theme.BgSecondary;
            _canvas.Invalidate();
        }
        _layer.SelectedIndexChanged += (_, _) => RefreshActive();
        RefreshActive();
        return tabs;
    }

    private bool IsLibraryLayerVisible(string layer)
    {
        if (layer.StartsWith("*.", StringComparison.Ordinal))
            return _layers.Keys.Where(candidate => PcbLayerInfo.Name(candidate).EndsWith(layer[1..], StringComparison.Ordinal))
                .Any(IsLibraryLayerVisible);
        return !PcbFileIo.IsKnownLayer(layer) || IsLibraryLayerVisible(PcbFileIo.ParseLayer(layer));
    }

    private bool IsLibraryLayerVisible(PcbLayer layer) =>
        (!_layers.TryGetValue(layer, out var check) || check.Checked) &&
        (_layerDisplay != PcbLayerDisplay.ActiveOnly || layer == ActiveLibraryLayer);

    private sealed class VisibilityButton : CheckBox
    {
        private readonly ToolTip _tip = new();
        private readonly string _category;

        internal VisibilityButton(string category, Action<bool> changed, bool initiallyVisible = true)
        {
            _category = category;
            Appearance = Appearance.Button;
            FlatStyle = FlatStyle.Flat;
            Width = 25;
            Height = 22;
            Margin = new Padding(0, 1, 1, 0);
            Checked = initiallyVisible;
            UpdateCaption();
            CheckedChanged += (_, _) => { UpdateCaption(); changed(Checked); Invalidate(); };
        }

        private void UpdateCaption()
        {
            AccessibleName = _category + (Checked ? " 숨기기" : " 표시");
            _tip.SetToolTip(this, AccessibleName);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var state = g.Save();
            g.TranslateTransform(Width / 2f, Height / 2f);
            float scale = Math.Min(Width, Height) / 22f;
            g.ScaleTransform(scale, scale);
            var ink = Checked ? Theme.AccentPrimary : Theme.TextMuted;
            using var pen = new Pen(ink, 1.35f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            using var eye = new GraphicsPath();
            eye.AddBezier(-8, 0, -3, -6, 3, -6, 8, 0);
            eye.AddBezier(8, 0, 3, 6, -3, 6, -8, 0);
            g.DrawPath(pen, eye);
            using var pupil = new SolidBrush(ink);
            g.FillEllipse(pupil, -2, -2, 4, 4);
            if (!Checked) g.DrawLine(pen, -7, 6, 7, -6);
            g.Restore(state);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) _tip.Dispose();
            base.Dispose(disposing);
        }
    }
}
