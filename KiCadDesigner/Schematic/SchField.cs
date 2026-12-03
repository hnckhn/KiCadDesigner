using System.Drawing;

namespace KiCadDesigner.Schematic;

public sealed record SchField(string Name)
{
    public string Value { get; set; } = "";
    public SchPoint? At { get; set; }
    public float Angle { get; set; }
    public float Size { get; set; } = 1.27f;
    public string FontName { get; set; } = "";
    public bool Hidden { get; set; }
    public bool ShowName { get; set; }
    public bool Bold { get; set; }
    public bool Italic { get; set; }
    public string Horizontal { get; set; } = "center";
    public string Vertical { get; set; } = "center";
    public Color Color { get; set; } = Color.Empty;
}
