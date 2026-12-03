using System.ComponentModel;
using KiCadDesigner.Schematic;
using KiCadDesigner.PCB;

namespace KiCadDesigner.Controls;

public sealed class SymbolInspector(SchComponent component)
{
    [Category("필드"), DisplayName("참조")] public string Reference { get => component.Reference; set => component.Reference = value.Trim(); }
    [Category("필드"), DisplayName("값")] public string Value { get => component.Value; set => component.Value = value; }
    [Category("필드"), DisplayName("풋프린트")] public string Footprint { get => component.Footprint; set => component.Footprint = value.Trim(); }
    [Category("필드"), DisplayName("데이터 시트")] public string Datasheet { get => component.Datasheet; set => component.Datasheet = value; }
    [Category("필드"), DisplayName("설명")] public string Description { get => component.Fields["Description"].Value; set => component.Fields["Description"].Value = value; }
    [Category("필드"), DisplayName("라이브러리")] public string Library => component.LibId;
    [Category("배치"), DisplayName("X (mm)")] public float X { get => component.At.X; set { if (float.IsFinite(value)) component.At = new(value, Y); } }
    [Category("배치"), DisplayName("Y (mm)")] public float Y { get => component.At.Y; set { if (float.IsFinite(value)) component.At = new(X, value); } }
    [Category("배치"), DisplayName("각도 (°)")] public float Angle { get => component.Angle; set { if (float.IsFinite(value)) component.Angle = value; } }
    [Category("배치"), DisplayName("미러 X")] public bool MirrorX { get => component.MirrorX; set => component.MirrorX = value; }
    [Category("배치"), DisplayName("미러 Y")] public bool MirrorY { get => component.MirrorY; set => component.MirrorY = value; }
    [Category("핀"), DisplayName("핀 이름 표시")] public bool PinNames { get => component.ShowPinNames ?? component.Def?.ShowPinNames ?? false; set => component.ShowPinNames = value; }
    [Category("핀"), DisplayName("핀 번호 표시")] public bool PinNumbers { get => component.ShowPinNumbers ?? component.Def?.ShowPinNumbers ?? false; set => component.ShowPinNumbers = value; }
    [Category("속성"), DisplayName("BOM에서 제외")] public bool ExcludeBom { get => !component.InBom; set => component.InBom = !value; }
    [Category("속성"), DisplayName("기판에서 제외")] public bool ExcludeBoard { get => !component.OnBoard; set => component.OnBoard = !value; }
    [Category("속성"), DisplayName("시뮬레이션에서 제외")] public bool ExcludeSimulation { get => component.ExcludeSimulation; set => component.ExcludeSimulation = value; }
    [Category("속성"), DisplayName("부품 위치 파일에서 제외")] public bool ExcludePositionFiles { get => component.ExcludePositionFiles; set => component.ExcludePositionFiles = value; }
    [Category("속성"), DisplayName("부착하지 않음")] public bool DoNotPopulate { get => component.DoNotPopulate; set => component.DoNotPopulate = value; }
}

internal sealed class FieldInspector(SchField entry, SchPoint origin)
{
    public enum HorizontalAlignment { Left, Center, Right }
    public enum VerticalAlignment { Top, Center, Bottom }

    [Category("필드"), DisplayName("값")] public string Value { get => entry.Value; set => entry.Value = value; }
    [Category("필드"), DisplayName("표시")] public bool Visible { get => !entry.Hidden; set => entry.Hidden = !value; }
    [Category("필드"), DisplayName("이름 표시")] public bool ShowName { get => entry.ShowName; set => entry.ShowName = value; }
    [Category("서식"), DisplayName("글꼴")] public string FontName { get => entry.FontName; set => entry.FontName = value.Trim(); }
    [Category("서식"), DisplayName("크기 (mm)")] public float Size { get => entry.Size; set { if (float.IsFinite(value) && value > 0) entry.Size = value; } }
    [Category("서식"), DisplayName("색상")] public Color Color { get => entry.Color; set => entry.Color = value; }
    [Category("서식"), DisplayName("굵게")] public bool Bold { get => entry.Bold; set => entry.Bold = value; }
    [Category("서식"), DisplayName("기울임")] public bool Italic { get => entry.Italic; set => entry.Italic = value; }
    [Category("서식"), DisplayName("가로 정렬")] public HorizontalAlignment Horizontal { get => Enum.Parse<HorizontalAlignment>(entry.Horizontal, true); set => entry.Horizontal = value.ToString().ToLowerInvariant(); }
    [Category("서식"), DisplayName("세로 정렬")] public VerticalAlignment Vertical { get => Enum.Parse<VerticalAlignment>(entry.Vertical, true); set => entry.Vertical = value.ToString().ToLowerInvariant(); }
    [Category("위치"), DisplayName("X (mm)")] public float X { get => (entry.At ?? origin).X; set { if (float.IsFinite(value)) entry.At = new(value, Y); } }
    [Category("위치"), DisplayName("Y (mm)")] public float Y { get => (entry.At ?? origin).Y; set { if (float.IsFinite(value)) entry.At = new(X, value); } }
    [Category("위치"), DisplayName("각도 (°)")] public float Angle { get => entry.Angle; set { if (float.IsFinite(value)) entry.Angle = value; } }
}

internal static class SymbolEditors
{
    private static ThemedDialog Dialog(string title, Size size) => new()
    {
        Text = title, ClientSize = size, MinimumSize = new Size(410, 390),
        StartPosition = FormStartPosition.CenterParent, BackColor = Theme.BgPrimary, ForeColor = Theme.TextPrimary,
        Font = Theme.FontNormal, MinimizeBox = false, MaximizeBox = false
    };

    internal static PropertyGrid Properties(object? selected = null) => new()
    {
        Dock = DockStyle.Fill, SelectedObject = selected, ToolbarVisible = false, HelpVisible = false,
        ViewBackColor = Theme.BgPrimary, ViewForeColor = Theme.TextPrimary,
        BackColor = Theme.BgSecondary, LineColor = Theme.BorderSubtle,
        CategoryForeColor = Theme.TextPrimary, CategorySplitterColor = Theme.BgTertiary
    };

    private static void AddActions(Form form)
    {
        var actions = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 47,
            Padding = new Padding(8), FlowDirection = FlowDirection.RightToLeft, BackColor = Theme.BgSecondary };
        var cancel = new Button { Text = "취소", DialogResult = DialogResult.Cancel };
        var ok = new Button { Text = "적용", DialogResult = DialogResult.OK };
        actions.Controls.AddRange([cancel, ok]);
        form.Controls.Add(actions);
        form.AcceptButton = ok;
        form.CancelButton = cancel;
    }

    public static SchField? EditField(IWin32Window owner, SchComponent component, SchField source)
    {
        var entry = source with { };
        using var form = Dialog($"{source.Name} 필드 편집", new Size(495, 535));
        form.Controls.Add(Properties(new FieldInspector(entry, component.FieldPosition(source))));
        AddActions(form);
        return form.ShowDialog(owner) == DialogResult.OK ? entry : null;
    }

    public static SchComponent? EditSymbol(IWin32Window owner, SchComponent component,
        Func<string, PcbFootprint?>? lookup = null, Action<bool>? editGraphics = null, SchSheet? sheet = null)
    {
        using var dialog = new SymbolPropertiesDialog(component, lookup, editGraphics, sheet);
        return dialog.ShowDialog(owner) == DialogResult.OK ? dialog.Draft : null;
    }
}
