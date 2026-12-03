using System.Drawing.Drawing2D;

namespace KiCadDesigner.PCB;

internal static class PcbFootprintText
{
    private const float Em = 100;

    internal static void Draw(Graphics graphics, PcbText text, string value, PcbViewTransform view, Color color, PcbPoint at)
    {
        if (string.IsNullOrWhiteSpace(value) || view.Scale * text.Size < 2.5f) return;

        var style = (text.Bold ? FontStyle.Bold : FontStyle.Regular) |
            (text.Italic ? FontStyle.Italic : FontStyle.Regular);
        using var font = new Font(text.FontName.Length == 0 ? "Consolas" : text.FontName, Em, style, GraphicsUnit.Pixel);
        using var format = (StringFormat)StringFormat.GenericTypographic.Clone();
        using var capital = new GraphicsPath();
        capital.AddString("H", font.FontFamily, (int)font.Style, Em, PointF.Empty, format);
        var caps = capital.GetBounds();
        if (caps.Height <= 0) return;
        float scaleX = text.TextWidth * view.Scale / caps.Height;
        float scaleY = text.Size * view.Scale / caps.Height;
        if (!float.IsFinite(scaleX) || !float.IsFinite(scaleY) || scaleX <= 0 || scaleY <= 0) return;

        var lines = value.ReplaceLineEndings("\n").Split('\n');
        float lineStep = caps.Height * 1.45f;
        float height = caps.Height + lineStep * (lines.Length - 1);
        float top = text.DrawVertical switch { "bottom" => -height, "center" => -height / 2, _ => 0 };
        using var glyphs = new GraphicsPath();
        for (int i = 0; i < lines.Length; i++)
        {
            if (string.IsNullOrWhiteSpace(lines[i])) continue;
            using var line = new GraphicsPath();
            line.AddString(lines[i], font.FontFamily, (int)font.Style, Em, PointF.Empty, format);
            var bounds = line.GetBounds();
            float left = text.DrawHorizontal switch { "right" => -bounds.Width, "center" => -bounds.Width / 2, _ => 0 };
            using var translation = new Matrix();
            translation.Translate(left - bounds.Left, top + i * lineStep - caps.Top);
            line.Transform(translation);
            glyphs.AddPath(line, false);
        }
        if (glyphs.PointCount == 0) return;

        var screen = view.ToScreen(at);
        var saved = graphics.Save();
        try
        {
            graphics.TranslateTransform(screen.X, screen.Y);
            graphics.RotateTransform(-text.DrawAngle);
            graphics.ScaleTransform(text.Mirrored ? -scaleX : scaleX, scaleY);
            using var brush = new SolidBrush(color);
            if (text.Knockout)
            {
                using var background = new GraphicsPath(FillMode.Alternate);
                var bounds = glyphs.GetBounds();
                bounds.Inflate(caps.Height * .15f, caps.Height * .12f);
                background.AddRectangle(bounds);
                background.AddPath(glyphs, false);
                graphics.FillPath(brush, background);
            }
            else graphics.FillPath(brush, glyphs);
        }
        finally { graphics.Restore(saved); }
    }
}
