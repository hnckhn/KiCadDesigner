namespace KiCadDesigner.Controls;

internal enum SchFilter { Symbols, Wires, Buses, Labels, Fields, Pins, Graphics, Text, Other }

internal sealed class SchematicSidePanel : ThemedTabControl
{
    private readonly PropertyGrid _properties = SymbolEditors.Properties();

    public SchematicSidePanel(SchematicCanvas canvas)
    {
        Dock = DockStyle.Fill;
        var properties = new TabPage("심볼 속성") { BackColor = Theme.BgSecondary };

        TabPages.Add(properties);
        properties.Controls.Add(_properties);
        _properties.PropertyValueChanged += (_, e) => canvas.InspectorChanged(e.ChangedItem?.PropertyDescriptor?.Name, e.OldValue);
        canvas.SelectionChanged += (_, _) =>
        {
            var selected = canvas.SelectedSymbol;
            _properties.SelectedObject = selected == null ? null : new SymbolInspector(selected);
            if (selected != null) SelectedTab = properties;
        };

    }
}

internal sealed class SchematicFilterPanel : UserControl
{
    internal SchematicFilterPanel(SchematicCanvas canvas)
    {
        BackColor = Theme.BgSecondary;
        ForeColor = Theme.TextPrimary;
        AutoScroll = true;
        var strip = new ToolStrip
        {
            Dock = DockStyle.Top, GripStyle = ToolStripGripStyle.Hidden,
            BackColor = Theme.BgSecondary, ForeColor = Theme.TextPrimary,
            LayoutStyle = ToolStripLayoutStyle.HorizontalStackWithOverflow,
            AccessibleName = "회로도 보기 및 선택 필터"
        };
        foreach (var (kind, name, icon, fallback) in new (SchFilter, string, string, string)[]
        {
            (SchFilter.Symbols, "심볼", "add_component", "schematic"),
            (SchFilter.Wires, "배선", "add_line", "line"),
            (SchFilter.Buses, "버스", "add_bus", "line"),
            (SchFilter.Labels, "라벨", "add_line_label", "text"),
            (SchFilter.Fields, "필드", "text", "text"),
            (SchFilter.Pins, "핀", "pintype_input", "line"),
            (SchFilter.Graphics, "그래픽", "add_graphical_segments", "line"),
            (SchFilter.Text, "텍스트", "text", "text"),
            (SchFilter.Other, "기타", "add_junction", "via")
        })
        {
            var glyph = SchematicMenuIcons.Create(icon, fallback);
            var item = new ToolStripDropDownButton(name, glyph) { AccessibleName = name + " 필터" };
            item.Disposed += (_, _) => glyph.Dispose();
            AddOption("보기", true);
            if (kind != SchFilter.Pins) AddOption("선택", false);
            strip.Items.Add(item);

            ToolStripMenuItem AddOption(string caption, bool show)
            {
                var option = new ToolStripMenuItem(caption) { Checked = true, CheckOnClick = true };
                option.CheckedChanged += (_, _) =>
                {
                    canvas.SetFilter(kind, show, option.Checked);
                    bool visible = item.DropDownItems[0] is ToolStripMenuItem { Checked: true };
                    bool selectable = item.DropDownItems.Count < 2 || item.DropDownItems[1] is ToolStripMenuItem { Checked: true };
                    item.ForeColor = visible && selectable ? Theme.TextPrimary : Theme.TextMuted;
                    item.ToolTipText = $"{name} · 보기 {(visible ? "켜짐" : "꺼짐")} · 선택 {(selectable ? "켜짐" : "꺼짐")}";
                };
                item.DropDownItems.Add(option);
                return option;
            }
        }
        Controls.Add(strip);
    }
}
