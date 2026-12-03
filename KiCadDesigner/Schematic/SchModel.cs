using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace KiCadDesigner.Schematic
{
    // ══════════════════════════════════════════════════════════════
    // KiCad Schematic 모델 (s-expression 스펙 기반)
    // 단위: mm (KiCad 기본 그리드 1.27mm = 50mil)
    // 파일: .kicad_sch
    // ══════════════════════════════════════════════════════════════

    // ── 좌표 (mm)
    public struct SchPoint
    {
        public float X, Y;
        public SchPoint(float x, float y) { X = x; Y = y; }
        public float DistanceTo(SchPoint o) =>
            MathF.Sqrt((X - o.X) * (X - o.X) + (Y - o.Y) * (Y - o.Y));
        public override string ToString() => $"(xy {X:F6} {Y:F6})";
    }

    // ── 스트로크 (선 스타일)
    public enum StrokeType { Default, Dash, Dot, DashDot, DashDotDot, Solid }
    public record SchStroke(float Width = 0f, StrokeType Type = StrokeType.Default, Color Color = default);

    // ── 텍스트 효과
    public record SchFont(string Face = "default", float Size = 1.27f, bool Bold = false, bool Italic = false, Color Color = default);
    public enum Justify { Left, Right, Center, Top, Bottom, Mirror }
    public record SchEffects(SchFont? Font = null, Justify HJustify = Justify.Center, bool Hidden = false);

    // ── 베이스 아이템
    public abstract class SchItem
    {
        public string Uuid { get; init; } = Guid.NewGuid().ToString("D");
        public bool Selected { get; set; }
        public abstract RectangleF Bounds { get; }
        public abstract void Draw(Graphics g, SchViewTransform vt);
        public abstract bool HitTest(SchPoint pt, float tol = 0.5f);
    }

    // ══════════════════════════════════════════════════════════════
    // Wire / Bus / Bus Entry
    // (wire (pts (xy X1 Y1) (xy X2 Y2)) (stroke ...) (uuid ...))
    // ══════════════════════════════════════════════════════════════
    public class SchWire : SchItem
    {
        public SchPoint Start { get; set; }
        public SchPoint End   { get; set; }
        public bool     IsBus { get; set; } = false;   // bus vs wire
        public bool IsBusEntry { get; set; }
        public SchStroke Stroke { get; set; } = new();

        public override RectangleF Bounds =>
            new(Math.Min(Start.X, End.X), Math.Min(Start.Y, End.Y),
                Math.Abs(End.X - Start.X), Math.Abs(End.Y - Start.Y));

        public override void Draw(Graphics g, SchViewTransform vt)
        {
            var p1 = vt.ToScreen(Start);
            var p2 = vt.ToScreen(End);
            var col = IsBus ? Color.FromArgb(0, 0, 200) : Color.FromArgb(0, 150, 0);
            if (!Stroke.Color.IsEmpty) col = Stroke.Color;
            if (Selected) col = Color.Orange;
            float w = Stroke.Width > 0 ? Math.Max(1, Stroke.Width * vt.Scale) : IsBus ? 3f : 1.5f;
            using var pen = new Pen(col, w);
            if (Stroke.Type == StrokeType.DashDotDot) pen.DashPattern = [4, 2, 1, 2, 1, 2];
            else pen.DashStyle = Stroke.Type switch
            {
                StrokeType.Dash => DashStyle.Dash, StrokeType.Dot => DashStyle.Dot,
                StrokeType.DashDot => DashStyle.DashDot, _ => DashStyle.Solid
            };
            g.DrawLine(pen, p1, p2);
        }

        public override bool HitTest(SchPoint pt, float tol)
        {
            float dx = End.X - Start.X, dy = End.Y - Start.Y;
            float len2 = dx * dx + dy * dy;
            if (len2 < 1e-6f) return Start.DistanceTo(pt) <= tol;
            float t = Math.Clamp(((pt.X - Start.X) * dx + (pt.Y - Start.Y) * dy) / len2, 0, 1);
            float cx = Start.X + t * dx, cy = Start.Y + t * dy;
            return new SchPoint(cx, cy).DistanceTo(pt) <= tol;
        }
    }

    // ══════════════════════════════════════════════════════════════
    // Junction
    // (junction (at X Y) (diameter D) (color R G B A) (uuid ...))
    // ══════════════════════════════════════════════════════════════
    public class SchJunction : SchItem
    {
        public SchPoint At       { get; set; }
        public float    Diameter { get; set; } = 0f;   // 0 = system default (1.0mm)
        public Color    Color    { get; set; } = System.Drawing.Color.Empty;

        float EffectiveDiameter => Diameter > 0f ? Diameter : 1.0f;

        public override RectangleF Bounds
        {
            get { float r = EffectiveDiameter / 2; return new(At.X - r, At.Y - r, EffectiveDiameter, EffectiveDiameter); }
        }

        public override void Draw(Graphics g, SchViewTransform vt)
        {
            var sc = vt.ToScreen(At);
            float r = EffectiveDiameter / 2f * vt.Scale;
            r = Math.Max(2f, r);
            var col = Color == System.Drawing.Color.Empty
                      ? (Selected ? System.Drawing.Color.Orange : System.Drawing.Color.FromArgb(0, 150, 0))
                      : Color;
            using var br = new SolidBrush(col);
            g.FillEllipse(br, sc.X - r, sc.Y - r, r * 2, r * 2);
        }

        public override bool HitTest(SchPoint pt, float tol) =>
            At.DistanceTo(pt) <= EffectiveDiameter / 2f + tol;
    }

    // ══════════════════════════════════════════════════════════════
    // Net Label
    // (label "TEXT" (at X Y ANGLE) (effects ...) (uuid ...))
    // ══════════════════════════════════════════════════════════════
    public enum LabelKind { Local, Global, Hierarchical }
    public enum LabelShape { Input, Output, Bidirectional, TriState, Passive }

    public class SchLabel : SchItem
    {
        public string     Text    { get; set; } = "NET";
        public SchPoint   At      { get; set; }
        public float      Angle   { get; set; } = 0f;
        public LabelKind  Kind    { get; set; } = LabelKind.Local;
        public LabelShape Shape   { get; set; } = LabelShape.Passive;  // global/hier only
        public SchField Style { get; set; } = new("Label");
        public Dictionary<string, SchField> Fields { get; } = new(StringComparer.OrdinalIgnoreCase);
        public bool FieldsAutoplaced { get; set; }

        private int Orientation => ((int)MathF.Round(Angle / 90) % 4 + 4) % 4;
        private float TextSize => Math.Clamp(Style.Size, 0.1f, 100f);
        private bool Enclosed => Kind != LabelKind.Local;

        private PointF ToWorld(float length, float cross)
        {
            return Orientation switch
            {
                1 => new(At.X + cross, At.Y - length),
                2 => new(At.X - length, At.Y - cross),
                3 => new(At.X - cross, At.Y + length),
                _ => new(At.X + length, At.Y + cross)
            };
        }

        private PointF[] Flag(float length, float height)
        {
            float half = height / 2;
            bool nose = Shape is LabelShape.Input or LabelShape.Bidirectional or LabelShape.TriState;
            bool tail = Shape is LabelShape.Output or LabelShape.Bidirectional or LabelShape.TriState;
            float shoulder = nose ? half : 0;
            var points = new List<PointF>
            {
                ToWorld(0, 0), ToWorld(shoulder, -half), ToWorld(length, -half)
            };
            if (tail) points.Add(ToWorld(length + half, 0));
            points.Add(ToWorld(length, half));
            points.Add(ToWorld(shoulder, half));
            return points.ToArray();
        }

        public override RectangleF Bounds
        {
            get
            {
                float size = TextSize;
                float width = Math.Max(size * 2, Text.Length * size * 1.05f + size);
                PointF[] points = Enclosed ? Flag(width, size * 1.75f)
                    : [ToWorld(0, -size * 1.65f), ToWorld(width, -size * 1.65f), ToWorld(width, size * 0.3f), ToWorld(0, size * 0.3f)];
                return RectangleF.FromLTRB(points.Min(p => p.X), points.Min(p => p.Y),
                    points.Max(p => p.X), points.Max(p => p.Y));
            }
        }

        public override void Draw(Graphics graphics, SchViewTransform view)
        {
            float size = Math.Clamp(view.Scale * TextSize, 4f, 150f);
            var style = (Style.Bold ? FontStyle.Bold : FontStyle.Regular) |
                (Style.Italic ? FontStyle.Italic : FontStyle.Regular);
            using var font = new Font(string.IsNullOrWhiteSpace(Style.FontName) ? "Segoe UI" : Style.FontName,
                size, style, GraphicsUnit.Pixel);
            using var format = (StringFormat)StringFormat.GenericTypographic.Clone();
            var extent = graphics.MeasureString(Text, font, PointF.Empty, format);
            var color = Style.Color.IsEmpty ? Kind switch
            {
                LabelKind.Global => Theme.IsLight ? Color.Maroon : Color.Salmon,
                LabelKind.Hierarchical => Theme.IsLight ? Color.Indigo : Color.Plum,
                _ => Theme.TextPrimary
            } : Style.Color;
            if (Selected) color = Color.Orange;
            using var brush = new SolidBrush(color);
            if (Enclosed)
            {
                float h = Math.Max(extent.Height, size * 1.38f) / view.Scale;
                float length = extent.Width / view.Scale + h * 0.9f;
                if (Shape is LabelShape.Input or LabelShape.Bidirectional or LabelShape.TriState) length += h / 2;
                var polygon = Flag(length, h).Select(p => view.ToScreen(new SchPoint(p.X, p.Y))).ToArray();
                using var pen = new Pen(color, Math.Clamp(size * 0.1f, 1, 3));
                graphics.DrawPolygon(pen, polygon);
                DrawTextAt(ToWorld((length + (Shape is LabelShape.Input or LabelShape.Bidirectional or LabelShape.TriState ? h / 2 : 0)) / 2, 0),
                    -extent.Width / 2, -extent.Height / 2);
            }
            else
            {
                float x = Orientation is 2 or 3 ? -extent.Width : 0;
                DrawTextAt(new PointF(At.X, At.Y), x, -extent.Height - 1);
            }

            void DrawTextAt(PointF point, float x, float y)
            {
                var screen = view.ToScreen(new SchPoint(point.X, point.Y));
                var state = graphics.Save();
                graphics.TranslateTransform(screen.X, screen.Y);
                if (Orientation is 1 or 3) graphics.RotateTransform(-90);
                graphics.DrawString(Text, font, brush, x, y, format);
                graphics.Restore(state);
            }

            if (view.ShowFields)
                foreach (var field in Fields.Values.Where(f => !f.Hidden && f.At.HasValue && f.Value.Length > 0))
                {
                    var anchor = field.At!.Value;
                    var screen = view.ToScreen(anchor);
                    string text = field.ShowName ? $"{field.Name}: {field.Value}" : field.Value;
                    using var fieldFont = new Font(font.FontFamily, Math.Clamp(field.Size * view.Scale, 4, 150), GraphicsUnit.Pixel);
                    graphics.DrawString(text, fieldFont, brush, screen, format);
                }
        }

        public override bool HitTest(SchPoint point, float tol)
        {
            var bounds = Bounds;
            bounds.Inflate(tol, tol);
            return bounds.Contains(point.X, point.Y);
        }
    }

    // ══════════════════════════════════════════════════════════════
    // No-Connect
    // (no_connect (at X Y) (uuid ...))
    // ══════════════════════════════════════════════════════════════
    public class SchNoConnect : SchItem
    {
        public SchPoint At { get; set; }

        public override RectangleF Bounds => new(At.X - 1.27f, At.Y - 1.27f, 2.54f, 2.54f);

        public override void Draw(Graphics g, SchViewTransform vt)
        {
            var sc = vt.ToScreen(At);
            float r = Math.Max(4f, 1.27f * vt.Scale);
            var col = Selected ? Color.Orange : Color.FromArgb(180, 0, 0);
            using var pen = new Pen(col, 1.5f);
            g.DrawLine(pen, sc.X - r, sc.Y - r, sc.X + r, sc.Y + r);
            g.DrawLine(pen, sc.X + r, sc.Y - r, sc.X - r, sc.Y + r);
        }

        public override bool HitTest(SchPoint pt, float tol) =>
            At.DistanceTo(pt) <= 1.27f + tol;
    }

    // ══════════════════════════════════════════════════════════════
    // Power Symbol (전원 심볼 — 특수 심볼 인스턴스)
    // KiCad에서 Power는 일반 Symbol과 동일한 구조 (PWR_FLAG, VCC, GND 등)
    // ══════════════════════════════════════════════════════════════

    // ══════════════════════════════════════════════════════════════
    // Symbol Pin 정의 (라이브러리 내)
    // (pin ELECTRICAL_TYPE GRAPHIC_STYLE (at X Y ANGLE) (length L)
    //      (name "NAME" (effects ...)) (number "NUM" (effects ...)))
    // ══════════════════════════════════════════════════════════════
    public enum PinElecType
    {
        Input, Output, Bidirectional, TriState, Passive,
        Free, Unspecified, PowerIn, PowerOut,
        OpenCollector, OpenEmitter, NoConnect
    }
    public enum PinGraphicStyle
    {
        Line, Inverted, Clock, InvertedClock, InputLow,
        ClockLow, OutputLow, EdgeClockHigh, NonLogic
    }

    public class SchPin
    {
        public List<string> AlternateFunctions { get; } = new();
        public string         Name        { get; set; } = "~";
        public string         Number      { get; set; } = "1";
        public PinElecType    ElecType    { get; set; } = PinElecType.Passive;
        public PinGraphicStyle GraphicStyle { get; set; } = PinGraphicStyle.Line;
        public SchPoint       At          { get; set; }
        public float          Angle       { get; set; } = 0f;   // 0=right, 90=up, 180=left, 270=down
        public float          Length      { get; set; } = 2.54f;
        public bool           Hidden      { get; set; } = false;
    }

    // ══════════════════════════════════════════════════════════════
    // Symbol Definition (라이브러리 항목)
    // (symbol "LIB_ID"
    //   [(extends "LIB_ID")]
    //   [(pin_numbers hide)] [(pin_names [(offset OFFSET)] hide)]
    //   (in_bom yes|no) (on_board yes|no)
    //   PROPERTIES...  GRAPHIC_ITEMS...  PINS...  UNITS...)
    // ══════════════════════════════════════════════════════════════

    // 심볼 그래픽 도형들
    public record SymArc(SchPoint Start, SchPoint Mid, SchPoint End,
                         SchStroke Stroke, bool Fill);
    public record SymCircle(SchPoint Center, float Radius,
                            SchStroke Stroke, bool Fill);
    public record SymPolyline(List<SchPoint> Points,
                              SchStroke Stroke, bool Fill);
    public record SymRectangle(SchPoint Start, SchPoint End,
                               SchStroke Stroke, bool Fill);
    public record SymText(string Text, SchPoint At, float Angle,
                          SchEffects Effects);

    public class SchSymbolDef
    {
        public int Unit { get; set; } = 1;
        public int UnitCount { get; set; } = 1;
        public string DisplayName => UnitCount > 1 ? $"{Name} · 유닛 {Unit}" : Name;
        public string ReferencePrefix { get; set; } = "";
        public string DefaultValue { get; set; } = "";
        public bool ShowPinNames { get; set; }
        public bool ShowPinNumbers { get; set; }
        internal string? KiCadDefinition { get; set; }

        public string LibId   { get; set; } = "";   // "Library:Name"
        public string Name    { get; set; } = "";
        public string Desc    { get; set; } = "";
        public string Keyword { get; set; } = "";
        public string Datasheet { get; set; } = "~";
        public string Footprint  { get; set; } = "";
        public bool   InBom      { get; set; } = true;
        public bool   OnBoard    { get; set; } = true;

        internal RectangleF GetDrawingBounds()
        {
            var points = Polylines.SelectMany(p => p.Points)
                .Concat(Rects.SelectMany(r => new[] { r.Start, r.End }))
                .Concat(Arcs.SelectMany(a => new[] { a.Start, a.Mid, a.End }))
                .Concat(Circles.SelectMany(c => new[] {
                    new SchPoint(c.Center.X - c.Radius, c.Center.Y - c.Radius),
                    new SchPoint(c.Center.X + c.Radius, c.Center.Y + c.Radius) }))
                .Concat(Pins.Select(p => p.At))
                .Concat(Texts.Select(t => t.At))
                .Append(new SchPoint(-1.27f, -1.27f))
                .Append(new SchPoint(1.27f, 1.27f)).ToArray();
            return RectangleF.FromLTRB(points.Min(p => p.X) - 0.4f, points.Min(p => p.Y) - 0.4f,
                points.Max(p => p.X) + 0.4f, points.Max(p => p.Y) + 0.4f);
        }

        // 그래픽 요소들
        public List<SchPin>        Pins      { get; } = new();
        public List<SymPolyline>   Polylines { get; } = new();
        public List<SymRectangle>  Rects     { get; } = new();
        public List<SymCircle>     Circles   { get; } = new();
        public List<SymArc>        Arcs      { get; } = new();
        public List<SymText>       Texts     { get; } = new();
    }

    // ══════════════════════════════════════════════════════════════
    // Component Instance (캔버스에 배치된 심볼)
    // (symbol "LIB_ID" (at X Y ANGLE) (unit N) (in_bom yes) (on_board yes)
    //   (uuid ...) (property "Reference" "R1" ...) (property "Value" "10k" ...)
    //   (pin "1" (uuid ...)) ...)
    // ══════════════════════════════════════════════════════════════
    public class SchComponent : SchItem
    {
        public string        LibId      { get; set; } = "Device:R";
        public Dictionary<string, SchField> Fields { get; } = new(StringComparer.OrdinalIgnoreCase)
        {
            ["Reference"] = new("Reference") { Value = "R?" },
            ["Value"] = new("Value") { Value = "10k" },
            ["Footprint"] = new("Footprint") { Hidden = true },
            ["Datasheet"] = new("Datasheet") { Value = "~", Hidden = true },
            ["Description"] = new("Description") { Hidden = true }
        };
        public string Reference { get => Fields["Reference"].Value; set => Fields["Reference"].Value = value; }
        public string Value { get => Fields["Value"].Value; set => Fields["Value"].Value = value; }
        public string Footprint { get => Fields["Footprint"].Value; set => Fields["Footprint"].Value = value; }
        public string Datasheet { get => Fields["Datasheet"].Value; set => Fields["Datasheet"].Value = value; }
        private SchPoint _position;
        public SchPoint At
        {
            get => _position;
            set
            {
                var dx = value.X - _position.X;
                var dy = value.Y - _position.Y;
                foreach (var entry in Fields.Values)
                    if (entry.At is { } position) entry.At = new SchPoint(position.X + dx, position.Y + dy);
                _position = value;
            }
        }
        // History restores field positions separately.
        internal void RestorePosition(SchPoint position) => _position = position;

        public float         Angle      { get; set; } = 0f;
        public bool          MirrorX    { get; set; } = false;
        public bool          MirrorY    { get; set; } = false;
        public int           Unit       { get; set; } = 1;
        public int           BodyStyle  { get; set; } = 1;
        public bool          InBom      { get; set; } = true;
        public bool          OnBoard    { get; set; } = true;
        internal string? Instances { get; set; }
        public bool ExcludeSimulation { get; set; }
        public bool ExcludePositionFiles { get; set; }
        public bool DoNotPopulate { get; set; }
        public bool? ShowPinNames { get; set; }
        public bool? ShowPinNumbers { get; set; }
        internal List<string> ExtraProperties { get; } = new();
        internal Dictionary<string, string> PinUuids { get; } = new();
        internal Dictionary<string, string> PinFunctions { get; } = new();

        public SchPoint FieldPosition(SchField entry)
        {
            bool standard = entry.Name is "Reference" or "Value";
            if (!standard) return entry.At ?? At;
            var body = BodyBounds();
            float size = DisplayFieldSize(entry);
            float width = Math.Max(size, FieldText(entry).Length * size * 0.63f);
            float height = size * 1.34f;
            if (entry.At is { } saved)
            {
                float left = entry.Horizontal switch { "left" => 0, "right" => -width, _ => -width / 2 };
                float top = entry.Vertical switch { "top" => 0, "bottom" => -height, _ => -height / 2 };
                using var transform = new Matrix();
                transform.Translate(saved.X, saved.Y);
                transform.Rotate(-entry.Angle);
                PointF[] corners = [new(left, top), new(left + width, top), new(left, top + height), new(left + width, top + height)];
                transform.TransformPoints(corners);
                var box = RectangleF.FromLTRB(corners.Min(p => p.X), corners.Min(p => p.Y),
                    corners.Max(p => p.X), corners.Max(p => p.Y));
                if (!body.IntersectsWith(box)) return saved;
            }

            RectangleF pins = Bounds;
            float gap = size * 0.4f;
            bool side = Def?.Pins.Count <= 2 && pins.Height > pins.Width * 1.25f;
            float textLeft = side ? body.Right + gap : body.Left;
            float textY = side ? At.Y + (entry.Name == "Reference" ? -height - gap / 2 : gap / 2)
                : entry.Name == "Reference" ? body.Top - height - gap : body.Bottom + gap;
            if (!side && entry.At is null && Def?.Pins.Count <= 2)
                textLeft = At.X - width / 2;
            float anchorX = textLeft + (entry.Horizontal == "left" ? 0 : entry.Horizontal == "right" ? width : width / 2);
            float anchorY = textY + (entry.Vertical == "top" ? 0 : entry.Vertical == "bottom" ? height : height / 2);
            if (Math.Abs(entry.Angle % 180) > 1)
                return new SchPoint(body.Right + Math.Max(width, height) + gap, anchorY);
            return new SchPoint(anchorX, anchorY);
        }
        public SchSymbolDef? Def { get; set; }

        private RectangleF BodyBounds()
        {
            if (Def == null) return new(At.X - 2.54f, At.Y - 2.54f, 5.08f, 5.08f);
            var points = Def.Polylines.SelectMany(line => line.Points)
                .Concat(Def.Rects.SelectMany(rect => new[] { rect.Start, rect.End }))
                .Concat(Def.Circles.SelectMany(circle => new[] {
                    new SchPoint(circle.Center.X - circle.Radius, circle.Center.Y - circle.Radius),
                    new SchPoint(circle.Center.X + circle.Radius, circle.Center.Y + circle.Radius) }))
                .Concat(Def.Arcs.SelectMany(arc => new[] { arc.Start, arc.Mid, arc.End }))
                .Select(p => new PointF(p.X, p.Y)).ToArray();
            if (points.Length == 0) return Bounds;
            using var transform = LocalTransform();
            transform.TransformPoints(points);
            return RectangleF.FromLTRB(points.Min(p => p.X) - 0.1f, points.Min(p => p.Y) - 0.1f,
                points.Max(p => p.X) + 0.1f, points.Max(p => p.Y) + 0.1f);
        }

        private RectangleF LocalBounds => Def?.GetDrawingBounds() ?? new(-2.54f, -2.54f, 5.08f, 5.08f);

        private Matrix LocalTransform()
        {
            var transform = new Matrix();
            transform.Translate(At.X, At.Y);
            transform.Scale(MirrorY ? -1 : 1, MirrorX ? -1 : 1);
            transform.Rotate(-Angle);
            return transform;
        }

        internal IEnumerable<SchPoint> PinPositions()
        {
            if (Def == null || Def.Pins.Count == 0) return [];
            var pins = Def.Pins.Select(p => new PointF(p.At.X, p.At.Y)).ToArray();
            using var transform = LocalTransform();
            transform.TransformPoints(pins);
            return pins.Select(p => new SchPoint(p.X, p.Y));
        }

        public override RectangleF Bounds
        {
            get
            {
                var b = LocalBounds;
                PointF[] corners = [new(b.Left, b.Top), new(b.Right, b.Top),
                    new(b.Right, b.Bottom), new(b.Left, b.Bottom)];
                using var transform = LocalTransform();
                transform.TransformPoints(corners);
                return RectangleF.FromLTRB(corners.Min(p => p.X), corners.Min(p => p.Y),
                    corners.Max(p => p.X), corners.Max(p => p.Y));
            }
        }

        public override void Draw(Graphics g, SchViewTransform vt)
        {
            bool highlight = Selected || vt.HighlightedSymbols?.Contains(this) == true;
            var state = g.Save();
            g.TranslateTransform(vt.OffsetX, vt.OffsetY);
            g.ScaleTransform(vt.Scale, vt.Scale);
            using var transform = LocalTransform();
            g.MultiplyTransform(transform);

            if (Def != null)
                DrawSymbolDef(g, Def, false, false, vt.ShowPins, highlight: highlight);
            else
                DrawGenericSymbol(g);

            g.Restore(state);
            if (Def != null && vt.ShowPins) DrawPinLabels(g, vt, highlight);

            if (vt.ShowFields)
                foreach (var entry in Fields.Values)
                    if (!entry.Hidden && entry.Value.Length > 0) DrawField(g, vt, entry, highlight);

            // 선택 박스
            if (highlight)
            {
                var b = vt.RectToScreen(Bounds);
                using var selPen = new Pen(SelectionInk, 1.5f);
                g.DrawRectangle(selPen, b.X - 4, b.Y - 4, b.Width + 8, b.Height + 8);
            }
        }

        private static Color SelectionInk => Theme.IsLight ? Color.FromArgb(0, 126, 156) : Color.FromArgb(115, 225, 249);
        private void DrawPinLabels(Graphics graphics, SchViewTransform view, bool highlight)
        {
            var definition = Def!;
            if (!(ShowPinNames ?? definition.ShowPinNames) && !(ShowPinNumbers ?? definition.ShowPinNumbers)) return;
            using var transform = LocalTransform();
            using var font = new Font("Segoe UI", Math.Clamp(view.Scale * 1.1f, 4f, 150f), GraphicsUnit.Pixel);
            using var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Far };
            using var pinNumber = new SolidBrush(highlight ? SelectionInk : PinLineColor);
            using var pinName = new SolidBrush(highlight ? SelectionInk : SymbolTextColor);
            float gap = Math.Max(1f, view.Scale * 0.18f);
            foreach (var pin in definition.Pins.Where(pin => !pin.Hidden))
            {
                float angle = pin.Angle * MathF.PI / 180;
                PointF[] points = [new(pin.At.X, pin.At.Y), new(pin.At.X + MathF.Cos(angle) * pin.Length,
                    pin.At.Y + MathF.Sin(angle) * pin.Length)];
                transform.TransformPoints(points);
                var start = view.ToScreen(new SchPoint(points[0].X, points[0].Y));
                var end = view.ToScreen(new SchPoint(points[1].X, points[1].Y));
                float dx = end.X - start.X, dy = end.Y - start.Y;
                if (ShowPinNumbers ?? definition.ShowPinNumbers)
                    graphics.DrawString(pin.Number, font, pinNumber,
                        new PointF((start.X + end.X) / 2, (start.Y + end.Y) / 2 - gap), format);
                string name = PinFunctions.GetValueOrDefault(pin.Number, pin.Name);
                if (!(ShowPinNames ?? definition.ShowPinNames) || string.IsNullOrWhiteSpace(name) || name == "~") continue;
                using var nameFormat = new StringFormat
                {
                    Alignment = Math.Abs(dx) < Math.Abs(dy) ? StringAlignment.Center : dx >= 0 ? StringAlignment.Near : StringAlignment.Far,
                    LineAlignment = Math.Abs(dx) < Math.Abs(dy) && dy < 0 ? StringAlignment.Far : StringAlignment.Center
                };
                graphics.DrawString(name, font, pinName,
                    new PointF(end.X + (Math.Abs(dx) >= Math.Abs(dy) ? MathF.Sign(dx) * gap * 2 : 0),
                        end.Y + (Math.Abs(dx) < Math.Abs(dy) ? MathF.Sign(dy) * font.Size * 0.55f : -gap)), nameFormat);
            }
        }

        private static float DisplayFieldSize(SchField entry) =>
            entry.Name is "Reference" or "Value" ? entry.Size * 1.23f : entry.Size;

        private static Color SymbolTextColor => CanvasColors.Get("Schematic", CanvasColors.Paper).GetBrightness() >= 0.5f
            ? Color.FromArgb(0, 88, 94) : Color.FromArgb(124, 227, 222);

        private static Font FieldFont(SchField entry, SchViewTransform view)
        {
            var style = (entry.Bold ? FontStyle.Bold : FontStyle.Regular) | (entry.Italic ? FontStyle.Italic : FontStyle.Regular);
            return new Font(string.IsNullOrWhiteSpace(entry.FontName) ? "Segoe UI" : entry.FontName,
                Math.Clamp(DisplayFieldSize(entry) * view.Scale, 3f, 240f), style, GraphicsUnit.Pixel);
        }

        private static string FieldText(SchField entry) => entry.ShowName ? $"{entry.Name}: {entry.Value}" : entry.Value;

        private static RectangleF FieldLayout(Graphics graphics, SchField entry, Font font, StringFormat format)
        {
            var extent = graphics.MeasureString(FieldText(entry), font, PointF.Empty, format);
            float x = entry.Horizontal switch { "left" => 0, "right" => -extent.Width, _ => -extent.Width / 2 };
            float y = entry.Vertical switch { "top" => 0, "bottom" => -extent.Height, _ => -extent.Height / 2 };
            return new RectangleF(x, y, extent.Width, extent.Height);
        }

        private void DrawField(Graphics graphics, SchViewTransform view, SchField entry, bool highlight)
        {
            using var font = FieldFont(entry, view);
            using var format = (StringFormat)StringFormat.GenericTypographic.Clone();
            var rect = FieldLayout(graphics, entry, font, format);
            var anchor = view.ToScreen(FieldPosition(entry));
            var state = graphics.Save();
            graphics.TranslateTransform(anchor.X, anchor.Y);
            graphics.RotateTransform(-entry.Angle);
            using var brush = new SolidBrush(highlight || ReferenceEquals(entry, view.SelectedField)
                ? SelectionInk : entry.Color.IsEmpty ? SymbolTextColor : entry.Color);
            graphics.DrawString(FieldText(entry), font, brush, rect.Location, format);
            graphics.Restore(state);
        }

        internal SchField? HitField(Graphics graphics, SchViewTransform view, Point screen, string? name = null)
        {
            foreach (var entry in Fields.Values.Reverse())
            {
                if (entry.Hidden || entry.Value.Length == 0 || (name != null && entry.Name != name)) continue;
                using var font = FieldFont(entry, view);
                using var format = (StringFormat)StringFormat.GenericTypographic.Clone();
                var bounds = FieldLayout(graphics, entry, font, format);
                var anchor = view.ToScreen(FieldPosition(entry));
                float angle = entry.Angle * MathF.PI / 180f;
                float dx = screen.X - anchor.X, dy = screen.Y - anchor.Y;
                bounds.Inflate(2, 2);
                if (bounds.Contains(dx * MathF.Cos(angle) - dy * MathF.Sin(angle),
                    dx * MathF.Sin(angle) + dy * MathF.Cos(angle))) return entry;
            }
            return null;
        }

        private static Color BodyColor => CanvasColors.Get("Schematic", CanvasColors.Paper).GetBrightness() >= 0.5f
            ? Color.FromArgb(128, 18, 23) : Color.FromArgb(255, 148, 139);
        private static Color PinLineColor => BodyColor;
        private static Color BodyFill => CanvasColors.Get("Schematic", CanvasColors.Paper).GetBrightness() >= 0.5f
            ? Color.FromArgb(255, 253, 190) : Color.FromArgb(65, 52, 32);

        // mm 좌표계 (ScaleTransform 적용된 상태) 에서 그리기
        // → Pen 두께는 mm 단위, 최소 0.01f 보장
        internal static void DrawSymbolDef(Graphics g, SchSymbolDef def, bool? pinNames = null, bool? pinNumbers = null, bool showPins = true, IReadOnlyDictionary<string, string>? pinFunctions = null, bool highlight = false)
        {
            var outline = highlight ? SelectionInk : BodyColor;
            var fill = highlight ? (Theme.IsLight ? Color.FromArgb(246, 254, 255) : Color.FromArgb(35, 67, 83)) : BodyFill;
            // Polylines
            foreach (var pl in def.Polylines)
            {
                if (pl.Points.Count < 2) continue;
                var pts = pl.Points.ConvertAll(p => new PointF(p.X, p.Y)).ToArray();
                using var pen = new Pen(outline, pl.Stroke.Width > 0 ? pl.Stroke.Width : 0.16f);
                if (pl.Fill && pl.Points.Count > 2)
                {
                    using var br = new SolidBrush(fill);
                    g.FillPolygon(br, pts);
                }
                g.DrawLines(pen, pts);
            }
            // Rectangles
            foreach (var r in def.Rects)
            {
                float x = Math.Min(r.Start.X, r.End.X);
                float y = Math.Min(r.Start.Y, r.End.Y);
                float w = Math.Max(0.001f, Math.Abs(r.End.X - r.Start.X));
                float h = Math.Max(0.001f, Math.Abs(r.End.Y - r.Start.Y));
                if (r.Fill)
                    using (var br = new SolidBrush(fill))
                        g.FillRectangle(br, x, y, w, h);
                using var pen = new Pen(outline, r.Stroke.Width > 0 ? r.Stroke.Width : 0.16f);
                g.DrawRectangle(pen, x, y, w, h);
            }
            // Circles
            foreach (var c in def.Circles)
            {
                float r = Math.Max(0.001f, c.Radius);
                if (c.Fill)
                    using (var br = new SolidBrush(fill))
                        g.FillEllipse(br, c.Center.X - r, c.Center.Y - r, r * 2, r * 2);
                using var pen = new Pen(outline, c.Stroke.Width > 0 ? c.Stroke.Width : 0.16f);
                g.DrawEllipse(pen, c.Center.X - r, c.Center.Y - r, r * 2, r * 2);
            }
            // Arcs (start/mid/end 방식)
            foreach (var arc in def.Arcs)
            {
                using var pen = new Pen(outline, arc.Stroke.Width > 0 ? arc.Stroke.Width : 0.16f);
                DrawArc(g, pen, arc);
            }
            // Texts
            foreach (var t in def.Texts)
            {
                // ScaleTransform mm 좌표계에서 Font는 Point 단위 → 최소 1pt
                float ptSz = Math.Max(1f, t.Effects.Font?.Size ?? 1.27f);
                using var font = new Font("Arial", ptSz, GraphicsUnit.Point);
                using var br = new SolidBrush(highlight ? SelectionInk : Color.FromArgb(180, 180, 180));
                g.DrawString(t.Text, font, br, t.At.X, t.At.Y);
            }
            // Pins
            foreach (var pin in def.Pins)
            {
                if (pin.Hidden || !showPins) continue;
                float rad = pin.Angle * MathF.PI / 180f;
                float ex = pin.At.X + MathF.Cos(rad) * pin.Length;
                float ey = pin.At.Y + MathF.Sin(rad) * pin.Length;
                using var pen = new Pen(highlight ? SelectionInk : PinLineColor, 0.16f);
                g.DrawLine(pen, pin.At.X, pin.At.Y, ex, ey);
                if ((pinNames ?? def.ShowPinNames) || (pinNumbers ?? def.ShowPinNumbers))
                {
                    using var font = new Font("Segoe UI", 0.95f, GraphicsUnit.Pixel);
                    using var text = new SolidBrush(PinLineColor);
                    if (pinNumbers ?? def.ShowPinNumbers)
                        g.DrawString(pin.Number, font, text, (pin.At.X + ex) / 2, (pin.At.Y + ey) / 2 - 0.9f);
                    var name = pinFunctions?.GetValueOrDefault(pin.Number, pin.Name) ?? pin.Name;
                    if ((pinNames ?? def.ShowPinNames) && name != "~")
                        g.DrawString(name, font, text, ex, ey);
                }
            }
        }

        private static void DrawArc(Graphics g, Pen pen, SymArc arc)
        {
            var (a, b, c) = (arc.Start, arc.Mid, arc.End);
            float bx = b.X - a.X, by = b.Y - a.Y;
            float cx = c.X - a.X, cy = c.Y - a.Y;
            float determinant = 2 * (bx * cy - by * cx);
            if (Math.Abs(determinant) < 0.00001f)
            {
                g.DrawLine(pen, a.X, a.Y, c.X, c.Y);
                return;
            }

            float centerX = a.X + ((bx * bx + by * by) * cy - (cx * cx + cy * cy) * by) / determinant;
            float centerY = a.Y + (bx * (cx * cx + cy * cy) - cx * (bx * bx + by * by)) / determinant;
            float radius = MathF.Sqrt(MathF.Pow(a.X - centerX, 2) + MathF.Pow(a.Y - centerY, 2));
            float Angle(SchPoint p) => MathF.Atan2(p.Y - centerY, p.X - centerX) * 180 / MathF.PI;
            float start = Angle(a);
            float sweep = (Angle(c) - start + 360) % 360;
            if ((Angle(b) - start + 360) % 360 > sweep) sweep -= 360;
            if (radius > 0 && float.IsFinite(radius))
                g.DrawArc(pen, centerX - radius, centerY - radius, 2 * radius, 2 * radius, start, sweep);
        }

        // 정의 없을 때 기본 사각형
        private static void DrawGenericSymbol(Graphics g)
        {
            using var pen = new Pen(Color.FromArgb(0, 100, 220), 0.1f);
            using var br  = new SolidBrush(Color.FromArgb(20, 0, 60, 120));
            g.FillRectangle(br,  -2.54f, -2.54f, 5.08f, 5.08f);
            g.DrawRectangle(pen, -2.54f, -2.54f, 5.08f, 5.08f);
            g.DrawLine(pen, -2.54f, 0f, -4.0f, 0f);
            g.DrawLine(pen,  2.54f, 0f,  4.0f, 0f);
        }

        public override bool HitTest(SchPoint pt, float tol = 0.5f)
        {
            using var transform = LocalTransform();
            transform.Invert();
            PointF[] point = [new(pt.X, pt.Y)];
            transform.TransformPoints(point);
            var bounds = LocalBounds;
            bounds.Inflate(tol, tol);
            return bounds.Contains(point[0]);
        }
    }

    // ══════════════════════════════════════════════════════════════
    // Schematic Sheet (도면 메타)
    // (title_block (title "...") (date "...") (rev "...") (company "..."))
    // ══════════════════════════════════════════════════════════════
    public class SchSheet
    {
        public string Uuid { get; set; } = Guid.NewGuid().ToString("D");
        internal List<string> ExtraItems { get; } = new();
        internal List<string> ChildSheets { get; } = new();

        public string Title    { get; set; } = "";
        public string Date     { get; set; } = "";
        public string Revision { get; set; } = "1";
        public string Company  { get; set; } = "";
        public string Paper    { get; set; } = "A4";   // A4=297×210mm

        public bool Portrait { get; set; }
        public SizeF? CustomPaperSize { get; set; }

        public SizeF PageSize => ResolvePageSize(Paper, Portrait, CustomPaperSize);

        public static SizeF ResolvePageSize(string paper, bool portrait, SizeF? custom)
        {
                var landscape = paper.ToUpperInvariant() switch
                {
                    "A0" => new SizeF(1189, 841), "A1" => new SizeF(841, 594),
                    "A2" => new SizeF(594, 420), "A3" => new SizeF(420, 297),
                    "A5" => new SizeF(210, 148),
                    "A" or "USLETTER" => new SizeF(279.4f, 215.9f),
                    "USLEGAL" => new SizeF(355.6f, 215.9f), "B" or "USLEDGER" => new SizeF(431.8f, 279.4f),
                    "C" => new SizeF(558.8f, 431.8f), "D" => new SizeF(863.6f, 558.8f),
                    "E" => new SizeF(1117.6f, 863.6f),
                    "USER" when custom is { } size => size,
                    _ => new SizeF(297, 210)
                };
                return portrait ? new SizeF(landscape.Height, landscape.Width) : landscape;
        }

        // 항목 컬렉션
        public List<SchWire>      Wires      { get; } = new();
        public List<SchJunction>  Junctions  { get; } = new();
        public List<SchLabel>     Labels     { get; } = new();
        public List<SchNoConnect> NoConnects { get; } = new();
        public List<SchComponent> Components { get; } = new();
        internal List<SchDrawing> Drawings { get; } = new();

        public IEnumerable<SchItem> AllItems()
        {
            foreach (var graphic in Drawings) yield return graphic;
            foreach (var w in Wires)      yield return w;
            foreach (var j in Junctions)  yield return j;
            foreach (var l in Labels)     yield return l;
            foreach (var n in NoConnects) yield return n;
            foreach (var c in Components) yield return c;
        }

        public void Remove(SchItem item)
        {
            if (item is SchWire      w) Wires.Remove(w);
            else if (item is SchJunction  j) Junctions.Remove(j);
            else if (item is SchLabel     l) Labels.Remove(l);
            else if (item is SchNoConnect n) NoConnects.Remove(n);
            else if (item is SchComponent c) Components.Remove(c);
            else if (item is SchDrawing drawing) Drawings.Remove(drawing);
        }
    }

    // ══════════════════════════════════════════════════════════════
    // 뷰 변환 (mm → screen pixel)
    // ══════════════════════════════════════════════════════════════
    public class SchViewTransform
    {
        internal HashSet<SchItem>? HighlightedSymbols { get; set; }
        public SchField? SelectedField { get; set; }
        public bool ShowFields { get; set; } = true;
        public bool ShowPins { get; set; } = true;
        public float Scale   { get; set; } = 6f;   // px/mm
        public float OffsetX { get; set; } = 0f;
        public float OffsetY { get; set; } = 0f;

        public PointF  ToScreen(SchPoint w) =>
            new(w.X * Scale + OffsetX, w.Y * Scale + OffsetY);
        public SchPoint ToWorld(PointF s) =>
            new((s.X - OffsetX) / Scale, (s.Y - OffsetY) / Scale);

        public RectangleF RectToScreen(RectangleF r) =>
            new(r.X * Scale + OffsetX, r.Y * Scale + OffsetY,
                r.Width * Scale, r.Height * Scale);
    }
}
