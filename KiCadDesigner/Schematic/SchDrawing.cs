using System.Drawing.Drawing2D;

namespace KiCadDesigner.Schematic;

internal enum SchGraphicKind { Polyline, Rectangle, Circle, Arc, Bezier }

internal sealed class SchDrawing : SchItem
{
    public string NativeDefinition { get; init; } = "";
    public SchPoint[] Points { get; set; } = [];
    public string? Text { get; set; }
    public SchField TextStyle { get; init; } = new("Text");
    public bool TextEdited { get; set; }
    public string Link { get; set; } = "";
    public bool ExcludeSimulation { get; set; }
    public float Angle { get; set; }
    public SchGraphicKind Kind { get; init; }

    private static StringAlignment Alignment(string value) => value switch
    {
        "left" or "top" => StringAlignment.Near,
        "right" or "bottom" => StringAlignment.Far,
        _ => StringAlignment.Center
    };

    private Font TextFont(float size)
    {
        var style = (TextStyle.Bold ? FontStyle.Bold : FontStyle.Regular) |
            (TextStyle.Italic ? FontStyle.Italic : FontStyle.Regular);
        return new Font(string.IsNullOrWhiteSpace(TextStyle.FontName) ? "Segoe UI" : TextStyle.FontName,
            size, style, GraphicsUnit.Pixel);
    }

    private StringFormat TextFormat() => new()
    {
        Alignment = Alignment(TextStyle.Horizontal),
        LineAlignment = Alignment(TextStyle.Vertical)
    };

    public override RectangleF Bounds
    {
        get
        {
            if (Points.Length == 0) return RectangleF.Empty;
            if (Text == null)
            {
                var outline = Outline(Kind, Points);
                return RectangleF.FromLTRB(outline.Min(p => p.X), outline.Min(p => p.Y),
                    outline.Max(p => p.X), outline.Max(p => p.Y));
            }

            const float measurementScale = 20;
            using var font = TextFont(Math.Clamp(TextStyle.Size * measurementScale, 2, 2000));
            var extent = TextRenderer.MeasureText(Text.Length == 0 ? " " : Text, font, Size.Empty,
                TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
            float width = Math.Max(TextStyle.Size, extent.Width / measurementScale);
            float height = Math.Max(TextStyle.Size, extent.Height / measurementScale);
            float x = Alignment(TextStyle.Horizontal) == StringAlignment.Near ? 0 :
                Alignment(TextStyle.Horizontal) == StringAlignment.Far ? -width : -width / 2;
            float y = Alignment(TextStyle.Vertical) == StringAlignment.Near ? 0 :
                Alignment(TextStyle.Vertical) == StringAlignment.Far ? -height : -height / 2;
            float angle = -Angle * MathF.PI / 180;
            using var rotation = new Matrix(MathF.Cos(angle), MathF.Sin(angle), -MathF.Sin(angle), MathF.Cos(angle),
                Points[0].X, Points[0].Y);
            PointF[] corners = [new(x, y), new(x + width, y), new(x, y + height), new(x + width, y + height)];
            rotation.TransformPoints(corners);
            return RectangleF.FromLTRB(corners.Min(p => p.X), corners.Min(p => p.Y),
                corners.Max(p => p.X), corners.Max(p => p.Y));
        }
    }

    public override bool HitTest(SchPoint point, float tolerance)
    {
        var box = Bounds;
        box.Inflate(tolerance, tolerance);
        return box.Contains(point.X, point.Y);
    }

    public override void Draw(Graphics graphics, SchViewTransform view)
    {
        if (Points.Length == 0) return;
        using var brush = new SolidBrush(Selected ? Color.Orange : TextStyle.Color.IsEmpty ? Theme.TextSecondary : TextStyle.Color);
        if (Text != null)
        {
            var anchor = view.ToScreen(Points[0]);
            using var font = TextFont(Math.Clamp(view.Scale * TextStyle.Size, 4f, 160f));
            var state = graphics.Save();
            graphics.TranslateTransform(anchor.X, anchor.Y);
            graphics.RotateTransform(-Angle);
            using var format = TextFormat();
            graphics.DrawString(Text, font, brush, PointF.Empty, format);
            graphics.Restore(state);
        }
        else if (Points.Length > 1)
        {
            using var pen = new Pen(brush, 1f);
            graphics.DrawLines(pen, Outline(Kind, Points).Select(view.ToScreen).ToArray());
        }
    }

    internal static SchPoint[] Outline(SchGraphicKind kind, SchPoint[] points)
    {
        if (kind == SchGraphicKind.Rectangle && points.Length == 2)
        {
            var a = points[0];
            var b = points[1];
            return [a, new(b.X, a.Y), b, new(a.X, b.Y), a];
        }
        if (kind == SchGraphicKind.Circle && points.Length == 2)
            return SampleCircle(points[0], points[0].DistanceTo(points[1]), 0, MathF.Tau, 72);
        if (kind == SchGraphicKind.Arc && points.Length == 3)
        {
            var a = points[0];
            var m = new SchPoint(points[1].X - a.X, points[1].Y - a.Y);
            var b = new SchPoint(points[2].X - a.X, points[2].Y - a.Y);
            double det = 2.0 * (m.X * b.Y - m.Y * b.X);
            if (Math.Abs(det) < .00001) return points;
            double mm = m.X * m.X + m.Y * m.Y;
            double bb = b.X * b.X + b.Y * b.Y;
            var center = new SchPoint(a.X + (float)((mm * b.Y - bb * m.Y) / det),
                a.Y + (float)((m.X * bb - b.X * mm) / det));
            float begin = Heading(a);
            float sweep = Forward(Heading(points[2]) - begin);
            if (Forward(Heading(points[1]) - begin) > sweep) sweep -= MathF.Tau;
            return SampleCircle(center, a.DistanceTo(center), begin, sweep, Math.Max(6, (int)MathF.Ceiling(MathF.Abs(sweep) * 12)));

            float Heading(SchPoint p) => MathF.Atan2(p.Y - center.Y, p.X - center.X);
            static float Forward(float angle) => (angle + MathF.Tau) % MathF.Tau;
        }
        if (kind == SchGraphicKind.Bezier && points.Length == 4)
        {
            var result = new SchPoint[41];
            for (int i = 0; i < result.Length; i++)
            {
                float t = i / 40f;
                float s = 1 - t;
                float a = s * s * s, b = 3 * s * s * t, c = 3 * s * t * t, d = t * t * t;
                result[i] = new(a * points[0].X + b * points[1].X + c * points[2].X + d * points[3].X,
                    a * points[0].Y + b * points[1].Y + c * points[2].Y + d * points[3].Y);
            }
            return result;
        }
        return points;
    }

    private static SchPoint[] SampleCircle(SchPoint center, float radius, float start, float sweep, int steps)
    {
        var points = new SchPoint[steps + 1];
        for (int i = 0; i <= steps; i++)
        {
            var (sine, cosine) = MathF.SinCos(start + sweep * i / steps);
            points[i] = new(center.X + radius * cosine, center.Y + radius * sine);
        }
        return points;
    }
}
