using System;
using System.Collections.Generic;
using System.Drawing;

namespace KiCadDesigner.PCB
{
    // ══════════════════════════════════════════════════════════════
    // 좌표계: mm 단위
    // ══════════════════════════════════════════════════════════════
    public record struct PcbPoint(float X, float Y)
    {
        public static PcbPoint operator +(PcbPoint a, PcbPoint b) => new(a.X + b.X, a.Y + b.Y);
        public static PcbPoint operator -(PcbPoint a, PcbPoint b) => new(a.X - b.X, a.Y - b.Y);

        public float DistanceTo(PcbPoint o) =>
            MathF.Sqrt((X - o.X) * (X - o.X) + (Y - o.Y) * (Y - o.Y));
    }

    // ── 레이어 정의
    public enum PcbLayer
    {
        FCu      = 0,
        BCu      = 31,
        FAdhes   = 32, BAdhes  = 33,
        FPaste   = 34, BPaste  = 35,
        FSilkS   = 36, BSilkS  = 37,
        FMask    = 38, BMask   = 39,
        Dwgs     = 41, Cmts    = 42,
        ECO1     = 43,
        EdgeCuts = 44,
        Margin   = 45,
        FCrtYd   = 46, BCrtYd  = 47,
        FFab     = 48, BFab    = 49,
        ECO2 = 40,
        User1 = 50, User2 = 51, User3 = 52, User4 = 53, User5 = 54,
        User6 = 55, User7 = 56, User8 = 57, User9 = 58, User10 = 59,
        User11 = 60, User12 = 61, User13 = 62, User14 = 63, User15 = 64,
        User16 = 65, User17 = 66, User18 = 67, User19 = 68, User20 = 69,
        User21 = 70, User22 = 71, User23 = 72, User24 = 73, User25 = 74,
        User26 = 75, User27 = 76, User28 = 77, User29 = 78, User30 = 79,
        User31 = 80, User32 = 81, User33 = 82, User34 = 83, User35 = 84,
        User36 = 85, User37 = 86, User38 = 87, User39 = 88, User40 = 89,
        User41 = 90, User42 = 91, User43 = 92, User44 = 93, User45 = 94,
        In1Cu = 1, In2Cu = 2, In3Cu = 3, In4Cu = 4, In5Cu = 5,
        In6Cu = 6, In7Cu = 7, In8Cu = 8, In9Cu = 9, In10Cu = 10,
        In11Cu = 11, In12Cu = 12, In13Cu = 13, In14Cu = 14, In15Cu = 15,
        In16Cu = 16, In17Cu = 17, In18Cu = 18, In19Cu = 19, In20Cu = 20,
        In21Cu = 21, In22Cu = 22, In23Cu = 23, In24Cu = 24, In25Cu = 25,
        In26Cu = 26, In27Cu = 27, In28Cu = 28, In29Cu = 29, In30Cu = 30
    }

    public static class PcbLayerInfo
    {
        public static readonly Dictionary<PcbLayer, Color> Colors = new()
        {
            [PcbLayer.FCu] = Color.FromArgb(200, 52, 52),
            [PcbLayer.BCu] = Color.FromArgb(77, 127, 196),
            [PcbLayer.In1Cu] = Color.FromArgb(127, 200, 127),
            [PcbLayer.In2Cu] = Color.FromArgb(206, 125, 44),
            [PcbLayer.In3Cu] = Color.FromArgb(79, 203, 203),
            [PcbLayer.In4Cu] = Color.FromArgb(219, 98, 139),
            [PcbLayer.In5Cu] = Color.FromArgb(167, 165, 198),
            [PcbLayer.In6Cu] = Color.FromArgb(40, 204, 217),
            [PcbLayer.In7Cu] = Color.FromArgb(232, 178, 167),
            [PcbLayer.In8Cu] = Color.FromArgb(242, 237, 161),
            [PcbLayer.In9Cu] = Color.FromArgb(141, 203, 129),
            [PcbLayer.In10Cu] = Color.FromArgb(237, 124, 51),
            [PcbLayer.In11Cu] = Color.FromArgb(91, 195, 235),
            [PcbLayer.In12Cu] = Color.FromArgb(247, 111, 142),
            [PcbLayer.In13Cu] = Color.FromArgb(77, 127, 196),
            [PcbLayer.In14Cu] = Color.FromArgb(167, 165, 198),
            [PcbLayer.In15Cu] = Color.FromArgb(40, 204, 217),
            [PcbLayer.In16Cu] = Color.FromArgb(242, 237, 161),
            [PcbLayer.In17Cu] = Color.FromArgb(237, 124, 51),
            [PcbLayer.In18Cu] = Color.FromArgb(91, 195, 235),
            [PcbLayer.In19Cu] = Color.FromArgb(247, 111, 142),
            [PcbLayer.In20Cu] = Color.FromArgb(167, 165, 198),
            [PcbLayer.In21Cu] = Color.FromArgb(40, 204, 217),
            [PcbLayer.In22Cu] = Color.FromArgb(232, 178, 167),
            [PcbLayer.In23Cu] = Color.FromArgb(141, 203, 129),
            [PcbLayer.In24Cu] = Color.FromArgb(242, 237, 161),
            [PcbLayer.In25Cu] = Color.FromArgb(91, 195, 235),
            [PcbLayer.In26Cu] = Color.FromArgb(247, 111, 142),
            [PcbLayer.In27Cu] = Color.FromArgb(167, 165, 198),
            [PcbLayer.In28Cu] = Color.FromArgb(40, 204, 217),
            [PcbLayer.In29Cu] = Color.FromArgb(232, 178, 167),
            [PcbLayer.In30Cu] = Color.FromArgb(242, 237, 161),
            [PcbLayer.FSilkS] = Color.FromArgb(242, 237, 161),
            [PcbLayer.BSilkS] = Color.FromArgb(232, 178, 167),
            [PcbLayer.FMask] = Color.FromArgb(216, 100, 255),
            [PcbLayer.BMask] = Color.FromArgb(2, 255, 238),
            [PcbLayer.FPaste] = Color.FromArgb(180, 160, 154),
            [PcbLayer.BPaste] = Color.FromArgb(0, 194, 194),
            [PcbLayer.FAdhes] = Color.FromArgb(132, 0, 132),
            [PcbLayer.BAdhes] = Color.FromArgb(0, 0, 132),
            [PcbLayer.EdgeCuts] = Color.FromArgb(208, 210, 205),
            [PcbLayer.FFab] = Color.FromArgb(175, 175, 175),
            [PcbLayer.BFab] = Color.FromArgb(88, 93, 132),
            [PcbLayer.FCrtYd] = Color.FromArgb(255, 38, 226),
            [PcbLayer.BCrtYd] = Color.FromArgb(38, 233, 255),
            [PcbLayer.Dwgs] = Color.FromArgb(194, 194, 194),
            [PcbLayer.Cmts] = Color.FromArgb(89, 148, 220),
            [PcbLayer.ECO1] = Color.FromArgb(180, 219, 210),
            [PcbLayer.Margin] = Color.FromArgb(255, 38, 226),
        };

        public static string Name(PcbLayer l) => l switch
        {
            PcbLayer.FCu      => "F.Cu",
            PcbLayer.BCu      => "B.Cu",
            PcbLayer.In1Cu    => "In1.Cu",
            PcbLayer.In2Cu    => "In2.Cu",
            PcbLayer.In3Cu    => "In3.Cu",
            PcbLayer.In4Cu    => "In4.Cu",
            PcbLayer.FAdhes   => "F.Adhes",
            PcbLayer.BAdhes   => "B.Adhes",
            PcbLayer.FPaste   => "F.Paste",
            PcbLayer.BPaste   => "B.Paste",
            PcbLayer.FSilkS   => "F.SilkS",
            PcbLayer.BSilkS   => "B.SilkS",
            PcbLayer.FMask    => "F.Mask",
            PcbLayer.BMask    => "B.Mask",
            PcbLayer.Dwgs     => "Dwgs.User",
            PcbLayer.Cmts     => "Cmts.User",
            PcbLayer.ECO1     => "Eco1.User",
            PcbLayer.ECO2     => "Eco2.User",
            _ when IsUserLayer(l) => $"User.{(int)l - 49}",
            PcbLayer.EdgeCuts => "Edge.Cuts",
            PcbLayer.Margin   => "Margin",
            PcbLayer.FFab     => "F.Fab",
            PcbLayer.BFab     => "B.Fab",
            PcbLayer.FCrtYd   => "F.CrtYd",
            PcbLayer.BCrtYd   => "B.CrtYd",
            _ when (int)l is >= 5 and <= 30 => $"In{(int)l}.Cu",
            _                 => l.ToString()
        };

        public static readonly PcbLayer[] CopperLayers =
            Enumerable.Range(0, 32).Select(index => (PcbLayer)index).ToArray();

        public static bool IsCopper(PcbLayer layer) => (uint)layer <= (uint)PcbLayer.BCu;

        internal static bool IsUserLayer(PcbLayer layer) => (int)layer is >= 50 and <= 94;

        internal static bool VisibleByDefault(PcbLayer layer) => !IsUserLayer(layer) &&
            layer is not (PcbLayer.FFab or PcbLayer.BFab or PcbLayer.FCrtYd or PcbLayer.BCrtYd or
                PcbLayer.Dwgs or PcbLayer.Cmts or PcbLayer.ECO1 or PcbLayer.ECO2 or PcbLayer.Margin);

        public static Color Get(PcbLayer layer) => Colors.GetValueOrDefault(layer, Color.Gray);
    }

    // ══════════════════════════════════════════════════════════════
    // 기본 PCB 아이템
    // ══════════════════════════════════════════════════════════════
    public abstract class PcbItem
    {
        public string Uuid     { get; init; } = Guid.NewGuid().ToString("D")[..8];
        public bool   Selected { get; set; }
        public bool   Locked   { get; set; }

        // layerVisible: 레이어 가시성 콜백 (Func<PcbLayer, bool>)
        public abstract void Draw(System.Drawing.Graphics g, PcbViewTransform vt,
                                  Func<PcbLayer, bool> layerVisible);
        public abstract bool HitTest(PcbPoint pt, float tolerance);
        public abstract RectangleF BoundingBox { get; }
    }

    // ── 트랙 세그먼트
    public class PcbTrack : PcbItem
    {
        public PcbPoint Start { get; set; }
        public PcbPoint End   { get; set; }
        public float    Width { get; set; } = 0.25f;
        public PcbLayer Layer { get; set; } = PcbLayer.FCu;
        public string   Net   { get; set; } = "";

        public PcbPoint? Mid { get; set; }
        public IReadOnlyList<PcbPoint>? ArcVertices { get; set; }
        internal bool DragConflict { get; init; }
        internal bool MaskOpening { get; set; }
        internal float? MaskExpansion { get; set; }
        internal PcbLayer? MaskLayer => !MaskOpening ? null : Layer switch
        {
            PcbLayer.FCu => PcbLayer.FMask, PcbLayer.BCu => PcbLayer.BMask, _ => null
        };

        public override void Draw(System.Drawing.Graphics g, PcbViewTransform vt,
                                  Func<PcbLayer, bool> layerVisible)
        {
            bool mask = !layerVisible(Layer) && MaskLayer is { } aperture && layerVisible(aperture);
            if (!layerVisible(Layer) && !mask) return;
            var col = vt.ColorFor(mask ? MaskLayer!.Value : Layer, this, Net);
            if (DragConflict) col = Color.OrangeRed;
            else if (Selected && vt.IsNetHighlighted == null) col = Color.FromArgb(col.A, Color.Yellow);
            float width = (Width + (mask ? 2 * (MaskExpansion ?? vt.MaskMargin) : 0)) * vt.Scale;
            if (!float.IsFinite(width) || width < 0 || col.A == 0) return;
            width = Math.Max(1f, width);

            bool outline = (mask || vt.TrackOutline) && width >= 2;
            if (!outline && ArcVertices is not { Count: > 1 } && vt.TrackStroke != null)
            {
                var start = vt.ToScreen(Start);
                var end = vt.ToScreen(End);
                if (!float.IsFinite(start.X) || !float.IsFinite(start.Y) ||
                    !float.IsFinite(end.X) || !float.IsFinite(end.Y)) return;
                float dx = end.X - start.X, dy = end.Y - start.Y;
                if (dx * dx + dy * dy >= .0001f)
                {
                    g.DrawLine(vt.TrackStroke(col, width), start, end);
                    return;
                }
            }

            var source = ArcVertices is { Count: > 1 } arc ? arc : new[] { Start, End };
            var points = new List<PointF>(source.Count);
            foreach (var vertex in source)
            {
                var point = vt.ToScreen(vertex);
                if (!float.IsFinite(point.X) || !float.IsFinite(point.Y)) return;
                if (points.Count == 0 || Length(point.X - points[^1].X, point.Y - points[^1].Y) >= 0.01f)
                    points.Add(point);
            }

            using var pen = new Pen(col, outline ? 1f : width)
            {
                StartCap = System.Drawing.Drawing2D.LineCap.Round,
                EndCap = System.Drawing.Drawing2D.LineCap.Round,
                LineJoin = System.Drawing.Drawing2D.LineJoin.Round
            };
            if (points.Count == 1)
            {
                var bounds = CapBounds(points[0], width);
                if (outline) g.DrawEllipse(pen, bounds);
                else
                {
                    using var brush = new SolidBrush(col);
                    g.FillEllipse(brush, bounds);
                }
            }
            else if (outline)
                DrawOutline(g, pen, points.ToArray(), width);
            else
                g.DrawLines(pen, points.ToArray());
        }

        // Offset the centerline and draw round caps without asking GDI+ to widen the path.
        private static void DrawOutline(Graphics graphics, Pen pen, PointF[] points, float width)
        {
            var normals = new PointF[points.Length - 1];
            for (int index = 0; index < normals.Length; index++)
            {
                float x = points[index + 1].X - points[index].X, y = points[index + 1].Y - points[index].Y;
                float length = Length(x, y);
                normals[index] = new(-y / length, x / length);
            }

            float radius = width / 2;
            int start = 0;
            for (int index = 1; index < normals.Length; index++)
            {
                if (Dot(normals[index - 1], normals[index]) > -0.85f) continue;
                DrawSection(start, index);
                start = index;
            }
            DrawSection(start, points.Length - 1);

            void DrawSection(int first, int last)
            {
                var left = new PointF[last - first + 1];
                var right = new PointF[left.Length];
                for (int index = first; index <= last; index++)
                {
                    var before = normals[Math.Max(first, index - 1)];
                    var after = normals[Math.Min(last - 1, index)];
                    float factor = radius / Math.Max(1 + Dot(before, after), 0.5f);
                    var offset = new PointF((before.X + after.X) * factor, (before.Y + after.Y) * factor);
                    var point = points[index];
                    left[index - first] = new(point.X + offset.X, point.Y + offset.Y);
                    right[index - first] = new(point.X - offset.X, point.Y - offset.Y);
                }
                graphics.DrawLines(pen, left);
                graphics.DrawLines(pen, right);
                graphics.DrawArc(pen, CapBounds(points[first], width), Angle(normals[first]), 180);
                graphics.DrawArc(pen, CapBounds(points[last], width), Angle(normals[last - 1]) + 180, 180);
            }
        }

        private static float Length(float x, float y) => float.Hypot(x, y);
        private static float Dot(PointF a, PointF b) => a.X * b.X + a.Y * b.Y;
        private static float Angle(PointF direction) => MathF.Atan2(direction.Y, direction.X) * 180 / MathF.PI;

        private static RectangleF CapBounds(PointF point, float width) =>
            new(point.X - width / 2, point.Y - width / 2, width, width);

        public override bool HitTest(PcbPoint pt, float tol)
        {
            if (ArcVertices is { Count: > 1 } points)
                return Enumerable.Range(1, points.Count - 1).Any(i => HitsSegment(pt, tol, points[i - 1], points[i]));
            return HitsSegment(pt, tol, Start, End);
        }

        private bool HitsSegment(PcbPoint pt, float tol, PcbPoint start, PcbPoint end)
        {
            float dx = end.X - start.X, dy = end.Y - start.Y;
            float len2 = dx * dx + dy * dy;
            if (len2 < 1e-6f)
                return start.DistanceTo(pt) <= tol + Width / 2f;
            float t = Math.Clamp(((pt.X - start.X) * dx + (pt.Y - start.Y) * dy) / len2, 0, 1);
            float cx = start.X + t * dx, cy = start.Y + t * dy;
            return new PcbPoint(cx, cy).DistanceTo(pt) <= tol + Width / 2f;
        }

        public override RectangleF BoundingBox
        {
            get
            {
                float x = Math.Min(Start.X, End.X), y = Math.Min(Start.Y, End.Y);
                float w = Math.Abs(End.X - Start.X) + Width;
                float h = Math.Abs(End.Y - Start.Y) + Width;
                return new RectangleF(x - Width / 2, y - Width / 2, w, h);
            }
        }
    }

    // ── 비아
    public class PcbVia : PcbItem
    {
        public PcbPoint At        { get; set; }
        public float    Drill     { get; set; } = 0.4f;
        public float    Size      { get; set; } = 0.8f;
        public string   Net       { get; set; } = "";
        public PcbLayer LayerFrom { get; set; } = PcbLayer.FCu;
        public PcbLayer LayerTo   { get; set; } = PcbLayer.BCu;
        internal string? NativeDefinition { get; init; }
        public string ViaKind { get; set; } = "";
        public bool? FrontTented { get; set; }
        public bool? BackTented { get; set; }
        internal ViaHoleTreatment HoleTreatment { get; set; }

        public bool ConnectsLayer(PcbLayer layer)
        {
            var copper = PcbLayerInfo.CopperLayers;
            int index = Array.IndexOf(copper, layer);
            int start = Array.IndexOf(copper, LayerFrom);
            int end = Array.IndexOf(copper, LayerTo);
            return index >= 0 && start >= 0 && end >= 0 && index >= Math.Min(start, end) && index <= Math.Max(start, end);
        }

        public bool IsVisible(Func<PcbLayer, bool> visible, bool frontTented = true, bool backTented = true) =>
            PcbLayerInfo.CopperLayers.Any(layer => ConnectsLayer(layer) && visible(layer)) ||
            (visible(PcbLayer.FMask) && ConnectsLayer(PcbLayer.FCu) && !(FrontTented ?? frontTented)) ||
            (visible(PcbLayer.BMask) && ConnectsLayer(PcbLayer.BCu) && !(BackTented ?? backTented));

        public override void Draw(System.Drawing.Graphics g, PcbViewTransform vt,
                                  Func<PcbLayer, bool> layerVisible)
        {
            var layers = (vt.CopperStack ?? PcbLayerInfo.CopperLayers)
                .Where(layer => ConnectsLayer(layer) && layerVisible(layer)).ToArray();
            var center = vt.ToScreen(At);
            float radius = Math.Max(1, Size * vt.Scale / 2);
            float holeRadius = Drill * vt.Scale / 2;
            if (layers.Length > 0)
            {
                var layer = layers.Contains(vt.ActiveLayer) ? vt.ActiveLayer : layers[0];
                var color = vt.ColorFor(layer, this, Net);
                using var outer = new SolidBrush(Selected ? Color.FromArgb(color.A, Color.Yellow) : color);
                using var ring = new System.Drawing.Drawing2D.GraphicsPath();
                ring.AddEllipse(center.X - radius, center.Y - radius, radius * 2, radius * 2);
                if (holeRadius > 0 && holeRadius < radius)
                    ring.AddEllipse(center.X - holeRadius, center.Y - holeRadius, holeRadius * 2, holeRadius * 2);
                g.FillPath(outer, ring);
            }
            void Mask(PcbLayer maskLayer, PcbLayer side, bool tented)
            {
                float maskRadius = radius + vt.MaskMargin * vt.Scale;
                if (maskRadius <= 0 || tented || !ConnectsLayer(side) || !layerVisible(maskLayer)) return;
                using var pen = new Pen(vt.ColorFor(maskLayer, this), 1.35f);
                g.DrawEllipse(pen, center.X - maskRadius, center.Y - maskRadius, maskRadius * 2, maskRadius * 2);
            }
            Mask(PcbLayer.FMask, PcbLayer.FCu, FrontTented ?? vt.FrontViasTented);
            Mask(PcbLayer.BMask, PcbLayer.BCu, BackTented ?? vt.BackViasTented);
        }

        public override bool HitTest(PcbPoint pt, float tol) =>
            At.DistanceTo(pt) <= Size / 2f + tol;

        public override RectangleF BoundingBox =>
            new(At.X - Size / 2f, At.Y - Size / 2f, Size, Size);
    }

    public sealed class PcbGraphicPath : PcbItem
    {
        public required IReadOnlyList<PcbPoint> Vertices { get; set; }
        public required PcbLayer Layer { get; init; }
        public required string Definition { get; set; }
        public float Width { get; init; } = 0.15f;
        public bool Filled { get; init; }

        public override RectangleF BoundingBox => RectangleF.FromLTRB(
            Vertices.Min(p => p.X) - Width / 2, Vertices.Min(p => p.Y) - Width / 2,
            Vertices.Max(p => p.X) + Width / 2, Vertices.Max(p => p.Y) + Width / 2);

        public override bool HitTest(PcbPoint point, float tol)
        {
            for (int i = 1; i < Vertices.Count; i++)
            {
                var a = Vertices[i - 1];
                var b = Vertices[i];
                var d = b - a;
                float lengthSquared = d.X * d.X + d.Y * d.Y;
                float t = lengthSquared == 0 ? 0 : Math.Clamp(
                    ((point.X - a.X) * d.X + (point.Y - a.Y) * d.Y) / lengthSquared, 0, 1);
                if (point.DistanceTo(new PcbPoint(a.X + t * d.X, a.Y + t * d.Y)) <= tol + Width / 2)
                    return true;
            }
            return false;
        }

        public override void Draw(Graphics graphics, PcbViewTransform view, Func<PcbLayer, bool> visible)
        {
            if (!visible(Layer)) return;
            var points = Vertices.Select(view.ToScreen).ToArray();
            var color = view.ColorFor(Layer);
            using var pen = new Pen(Selected ? Color.FromArgb(color.A, Color.Orange) : color, Math.Max(1, Width * view.Scale));
            if (Filled && points.Length >= 3)
            {
                using var fill = new SolidBrush(pen.Color);
                graphics.FillPolygon(fill, points);
            }
            graphics.DrawLines(pen, points);
        }
    }

    // ── 그래픽 선 (실크, 에지 등)
    public class PcbGraphicLine : PcbItem
    {
        public PcbPoint Start { get; set; }
        public PcbPoint End   { get; set; }
        public float    Width { get; set; } = 0.1f;
        public PcbLayer Layer { get; set; } = PcbLayer.FSilkS;

        public override void Draw(System.Drawing.Graphics g, PcbViewTransform vt,
                                  Func<PcbLayer, bool> layerVisible)
        {
            if (!layerVisible(Layer)) return;
            var col = vt.ColorFor(Layer);
            if (Selected) col = Color.FromArgb(col.A, Color.Yellow);
            float pw = Math.Max(1f, Width * vt.Scale);
            using var pen = new Pen(col, pw)
            {
                StartCap = System.Drawing.Drawing2D.LineCap.Round,
                EndCap = System.Drawing.Drawing2D.LineCap.Round
            };
            g.DrawLine(pen, vt.ToScreen(Start), vt.ToScreen(End));
        }

        public override bool HitTest(PcbPoint pt, float tol)
        {
            float dx = End.X - Start.X, dy = End.Y - Start.Y;
            float len2 = dx * dx + dy * dy;
            if (len2 < 1e-6f) return Start.DistanceTo(pt) <= tol;
            float t = Math.Clamp(((pt.X - Start.X) * dx + (pt.Y - Start.Y) * dy) / len2, 0, 1);
            float cx = Start.X + t * dx, cy = Start.Y + t * dy;
            return new PcbPoint(cx, cy).DistanceTo(pt) <= tol;
        }

        public override RectangleF BoundingBox =>
            new(Math.Min(Start.X, End.X), Math.Min(Start.Y, End.Y),
                Math.Abs(End.X - Start.X), Math.Abs(End.Y - Start.Y));
    }

    // ── 그래픽 원
    public class PcbGraphicCircle : PcbItem
    {
        public PcbPoint Center { get; set; }
        public float    Radius { get; set; } = 1f;
        public float    Width  { get; set; } = 0.1f;
        public PcbLayer Layer  { get; set; } = PcbLayer.FSilkS;
        public bool     Filled { get; set; }

        public override void Draw(System.Drawing.Graphics g, PcbViewTransform vt,
                                  Func<PcbLayer, bool> layerVisible)
        {
            if (!layerVisible(Layer)) return;
            var col = vt.ColorFor(Layer);
            if (Selected) col = Color.FromArgb(col.A, Color.Yellow);
            var sc = vt.ToScreen(Center);
            float sr = Radius * vt.Scale;
            float pw = Width * vt.Scale;
            if (sr <= 0 || !float.IsFinite(sr) || !float.IsFinite(pw) ||
                !float.IsFinite(sc.X) || !float.IsFinite(sc.Y)) return;

            if (Filled)
            {
                using var br = new SolidBrush(col);
                g.FillEllipse(br, sc.X - sr, sc.Y - sr, sr * 2, sr * 2);
            }
            if (Filled && pw <= 0) return;
            using var pen = new Pen(col, pw > 0 ? pw : 1f);
            g.DrawEllipse(pen, sc.X - sr, sc.Y - sr, sr * 2, sr * 2);
        }

        public override bool HitTest(PcbPoint pt, float tol) =>
            Math.Abs(Center.DistanceTo(pt) - Radius) <= tol;

        public override RectangleF BoundingBox =>
            new(Center.X - Radius, Center.Y - Radius, Radius * 2, Radius * 2);
    }

    // ── 텍스트 (실크 등)
    public class PcbText : PcbItem
    {
        public PcbPoint At     { get; set; }
        public string   Text   { get; set; } = "";
        public float    Size   { get; set; } = 1.0f;
        public float    Angle  { get; set; }
        public PcbLayer Layer  { get; set; } = PcbLayer.FSilkS;
        public bool     Hidden { get; set; }
        public bool     Mirrored { get; set; }
        public bool KeepUpright { get; set; }
        public bool Knockout { get; set; }

        internal bool TurnedUpright => KeepUpright && Math.Abs(MathF.IEEERemainder(Angle, 360)) > 90;
        internal float DrawAngle => TurnedUpright ? Angle + 180 : Angle;
        internal string DrawHorizontal => TurnedUpright ? Horizontal switch { "left" => "right", "right" => "left", _ => Horizontal } : Horizontal;
        internal string DrawVertical => TurnedUpright ? Vertical switch { "top" => "bottom", "bottom" => "top", _ => Vertical } : Vertical;
        internal string? FootprintField { get; set; }
        internal int NativeTextIndex { get; set; } = -1;
        internal string? NativeDefinition { get; init; }
        internal bool StyleEdited { get; set; }
        public float TextWidth { get; set; } = 1f;
        public float Thickness { get; set; } = 0.15f;
        public string FontName { get; set; } = "";
        public bool Bold { get; set; }
        public bool Italic { get; set; }
        public string Horizontal { get; set; } = "left";
        public string Vertical { get; set; } = "top";

        public override void Draw(System.Drawing.Graphics g, PcbViewTransform vt,
                                  Func<PcbLayer, bool> layerVisible) => DrawText(g, vt, layerVisible, Text);

        internal void DrawText(Graphics g, PcbViewTransform vt, Func<PcbLayer, bool> layerVisible, string value, PcbPoint? anchor = null)
        {
            if (Hidden || !layerVisible(Layer)) return;
            value = vt.ResolveText?.Invoke(value) ?? value;
            var col = vt.ColorFor(Layer);
            if (Selected) col = Color.FromArgb(col.A, Color.Yellow);
            if (FootprintField is "reference" or "value")
            {
                PcbFootprintText.Draw(g, this, value, vt, col, anchor ?? At);
                return;
            }
            var sc = vt.ToScreen(anchor ?? At);
            float sz = Math.Clamp(Size * vt.Scale, 5f, 200f);
            var style = (Bold ? FontStyle.Bold : FontStyle.Regular) | (Italic ? FontStyle.Italic : FontStyle.Regular);
            using var font = new Font(FontName.Length == 0 ? "Consolas" : FontName, sz, style, GraphicsUnit.Pixel);
            using var format = new StringFormat
            {
                Alignment = DrawHorizontal == "right" ? StringAlignment.Far : DrawHorizontal == "center" ? StringAlignment.Center : StringAlignment.Near,
                LineAlignment = DrawVertical == "bottom" ? StringAlignment.Far : DrawVertical == "center" ? StringAlignment.Center : StringAlignment.Near
            };
            using var br   = new SolidBrush(col);

            var state = g.Save();
            g.TranslateTransform(sc.X, sc.Y);
            if (DrawAngle != 0) g.RotateTransform(-DrawAngle);
            g.ScaleTransform((Mirrored ? -1 : 1) * Math.Clamp(TextWidth / Math.Max(0.001f, Size), 0.01f, 100f), 1);
            if (Knockout && value.Length > 0)
            {
                var extent = g.MeasureString(value, font, PointF.Empty, format);
                float x = DrawHorizontal == "right" ? -extent.Width : DrawHorizontal == "center" ? -extent.Width / 2 : 0;
                float y = DrawVertical == "bottom" ? -extent.Height : DrawVertical == "center" ? -extent.Height / 2 : 0;
                using var background = new System.Drawing.Drawing2D.GraphicsPath(System.Drawing.Drawing2D.FillMode.Alternate);
                background.AddRectangle(new RectangleF(x - sz * 0.13f, y - sz * 0.08f, extent.Width + sz * 0.26f, extent.Height + sz * 0.16f));
                using var glyphs = new System.Drawing.Drawing2D.GraphicsPath();
                glyphs.AddString(value, font.FontFamily, (int)style, sz, PointF.Empty, format);
                background.AddPath(glyphs, false);
                g.FillPath(br, background);
            }
            else g.DrawString(value, font, br, PointF.Empty, format);
            g.Restore(state);
        }

        public override bool HitTest(PcbPoint pt, float tol) =>
            At.DistanceTo(pt) <= tol + Size;

        public override RectangleF BoundingBox =>
            new(At.X - Size, At.Y - Size, Size * Text.Length * 0.6f, Size * 1.5f);
    }

    // ── 패드
    public enum PadShape { Rect, Round, Oval, Custom, RoundedRect }
    public enum PadType  { Thru, SMD, NPTH }

    public class PcbPad : PcbItem
    {
        public string   Number { get; set; } = "1";
        public PcbPoint At     { get; set; }
        public SizeF    Size   { get; set; } = new(1.6f, 1.6f);
        public float    Drill  { get; set; } = 0.8f;
        public PadShape Shape  { get; set; } = PadShape.Round;
        public PadType  Type   { get; set; } = PadType.Thru;
        public string   Net    { get; set; } = "";
        public float    Angle  { get; set; }

        internal bool ShapeEdited { get; set; }
        internal bool PadEdited { get; set; }
        public float? Clearance { get; set; }
        public float DrillHeight { get; set; }
        public PcbPoint DrillOffset { get; set; }
        public float RoundRectRatio { get; set; } = 0.25f;
        public string[]? Layers { get; set; }
        public float? MaskMargin { get; set; }
        public float? PasteMargin { get; set; }
        public float? PasteRatio { get; set; }

        public bool HasCopper(PcbLayer layer, PcbLayer footprintLayer) => Type != PadType.NPTH &&
            (Layers is { Length: > 0 } ? Layers.Contains("*.Cu") ||
                Layers.Contains(PcbLayerInfo.Name(layer)) ||
                (Layers.Contains("F&B.Cu") && layer is PcbLayer.FCu or PcbLayer.BCu)
                : Type != PadType.SMD || layer == footprintLayer);

        internal bool OnTechnicalLayer(PcbLayer layer, PcbLayer footprintLayer)
        {
            if (Layers is { Length: > 0 })
                return Layers.Contains(PcbLayerInfo.Name(layer)) ||
                    (Layers.Contains("*.Mask") && layer is PcbLayer.FMask or PcbLayer.BMask) ||
                    (Layers.Contains("*.Paste") && layer is PcbLayer.FPaste or PcbLayer.BPaste);
            return layer switch
            {
                PcbLayer.FMask => Type != PadType.SMD || footprintLayer == PcbLayer.FCu,
                PcbLayer.BMask => Type != PadType.SMD || footprintLayer == PcbLayer.BCu,
                PcbLayer.FPaste => Type == PadType.SMD && footprintLayer == PcbLayer.FCu,
                PcbLayer.BPaste => Type == PadType.SMD && footprintLayer == PcbLayer.BCu,
                _ => false
            };
        }

        public bool VisibleOnCopper(PcbLayer footprintLayer, Func<PcbLayer, bool> visible) =>
            PcbLayerInfo.CopperLayers.Any(layer => visible(layer) && HasCopper(layer, footprintLayer));

        public bool VisibleOnTechnicalLayer(PcbLayer footprintLayer, Func<PcbLayer, bool> visible) =>
            new[] { PcbLayer.FMask, PcbLayer.BMask, PcbLayer.FPaste, PcbLayer.BPaste }
                .Any(layer => visible(layer) && OnTechnicalLayer(layer, footprintLayer));

        public override void Draw(Graphics g, PcbViewTransform vt, Func<PcbLayer, bool> layerVisible)
        {
            if (layerVisible(vt.ActiveLayer))
                DrawLayer(g, vt, vt.ActiveLayer, Size, showNumber: true);
        }

        internal System.Drawing.Drawing2D.GraphicsPath CreateOutline(RectangleF rect, PadShape? overrideShape = null)
        {
            var shape = overrideShape ?? Shape;
            var path = new System.Drawing.Drawing2D.GraphicsPath();
            if (shape == PadShape.Round)
                path.AddEllipse(rect);
            else if (shape is PadShape.Oval or PadShape.RoundedRect)
            {
                float ratio = shape == PadShape.Oval ? 0.5f : Math.Clamp(RoundRectRatio, 0, 0.5f);
                float diameter = Math.Min(rect.Width, rect.Height) * ratio * 2;
                if (diameter > 0)
                {
                    path.AddArc(rect.Left, rect.Top, diameter, diameter, 180, 90);
                    path.AddArc(rect.Right - diameter, rect.Top, diameter, diameter, 270, 90);
                    path.AddArc(rect.Right - diameter, rect.Bottom - diameter, diameter, diameter, 0, 90);
                    path.AddArc(rect.Left, rect.Bottom - diameter, diameter, diameter, 90, 90);
                    path.CloseFigure();
                }
                else path.AddRectangle(rect);
            }
            else path.AddRectangle(rect);

            return path;
        }

        internal void DrawLayer(Graphics graphics, PcbViewTransform view, PcbLayer layer,
            SizeF size, bool showNumber = false)
        {
            var color = view.ColorFor(layer, this, Net);
            if (color.A == 0 || size.Width <= 0 || size.Height <= 0) return;
            var origin = view.ToScreen(At);
            float width = Math.Max(1, size.Width * view.Scale), height = Math.Max(1, size.Height * view.Scale);
            var rect = new RectangleF(origin.X - width / 2, origin.Y - height / 2, width, height);
            using var path = CreateOutline(rect);

            if (layer is PcbLayer.FPaste or PcbLayer.BPaste)
            {
                using var paste = new SolidBrush(Color.FromArgb(color.A * 45 / 100, color));
                using var edge = new Pen(color);
                graphics.FillPath(paste, path);
                graphics.DrawPath(edge, path);
                return;
            }

            if (layer is PcbLayer.FMask or PcbLayer.BMask)
            {
                using var outline = new Pen(color, 1.35f);
                graphics.DrawPath(outline, path);
                return;
            }

            using var brush = new SolidBrush(color);
            if (PcbLayerInfo.IsCopper(layer) && Type != PadType.SMD && Drill > 0)
            {
                float dw = Drill * view.Scale;
                float dh = (DrillHeight > 0 ? DrillHeight : Drill) * view.Scale;
                using var area = new Region(path);
                using var hole = new System.Drawing.Drawing2D.GraphicsPath();
                hole.AddEllipse(origin.X + DrillOffset.X * view.Scale - dw / 2,
                    origin.Y + DrillOffset.Y * view.Scale - dh / 2, dw, dh);
                area.Exclude(hole);
                graphics.FillRegion(brush, area);
            }
            else graphics.FillPath(brush, path);

            if (showNumber && view.Scale > 4 && Math.Min(width, height) > 5)
            {
                using var font = new Font("Arial", Math.Clamp(width * 0.4f, 5, 24), GraphicsUnit.Pixel);
                using var text = new SolidBrush(Color.FromArgb(color.A, color.GetBrightness() > 0.52 ? Color.Black : Color.White));
                using var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                graphics.DrawString(Number, font, text, rect, format);
            }
        }

        public override bool HitTest(PcbPoint pt, float tol) =>
            At.DistanceTo(pt) <= Math.Max(Size.Width, Size.Height) / 2f + tol;

        public override RectangleF BoundingBox =>
            new(At.X - Size.Width / 2, At.Y - Size.Height / 2, Size.Width, Size.Height);
    }

    // ── 풋프린트
    public class PcbFootprint : PcbItem
    {
        internal string? NativeDefinition { get; set; }
        internal bool RekeyNativeIds { get; set; }
        public string? SchematicPath { get; set; }
        internal string? SchematicSheetFile { get; init; }
        internal string? SchematicSheetName { get; init; }
        public PcbLayer ReferenceLayer => Layer == PcbLayer.BCu ? PcbLayer.BSilkS : PcbLayer.FSilkS;
        public bool IsVisible(Func<PcbLayer, bool> visible) => visible(ReferenceLayer) ||
            Pads.Any(p => p.VisibleOnCopper(Layer, visible) || p.VisibleOnTechnicalLayer(Layer, visible)) ||
            Graphics.Any(item => item is PcbGraphicLine line && visible(line.Layer) ||
                item is PcbGraphicCircle circle && visible(circle.Layer) ||
                item is PcbGraphicPath path && visible(path.Layer)) ||
            Texts.Any(text => visible(text.Layer));

        public string               LibId     { get; set; } = "";
        public string               Reference { get; set; } = "U?";
        public string               Value     { get; set; } = "";
        public string Datasheet { get; set; } = "";
        public string Description { get; set; } = "";
        public string ComponentType { get; set; } = "";
        public bool BoardOnly { get; set; }
        public bool ExcludePosition { get; set; }
        public bool ExcludeBom { get; set; }
        public bool DoNotPopulate { get; set; }
        public float? Clearance { get; set; }
        public PcbPoint             At        { get; set; }
        public float                Angle     { get; set; }
        public PcbLayer             Layer     { get; set; } = PcbLayer.FCu;
        public float? MaskMargin { get; set; }
        public float? PasteMargin { get; set; }
        public float? PasteRatio { get; set; }
        public List<PcbPad>         Pads      { get; set; } = new();
        public List<PcbItem>        Graphics  { get; set; } = new();
        public List<PcbText>        Texts     { get; set; } = new();

        internal void EnsureFields()
        {
            if (!Texts.Any(text => text.FootprintField == "reference"))
                Texts.Add(new PcbText { FootprintField = "reference", Text = Reference, Layer = ReferenceLayer,
                    At = At + new PcbPoint(0, -2), Angle = Angle, KeepUpright = true, Mirrored = Layer == PcbLayer.BCu });
            if (!Texts.Any(text => text.FootprintField == "value"))
                Texts.Add(new PcbText { FootprintField = "value", Text = Value,
                    Layer = Layer == PcbLayer.BCu ? PcbLayer.BFab : PcbLayer.FFab,
                    At = At + new PcbPoint(0, 2), Angle = Angle, KeepUpright = true, Mirrored = Layer == PcbLayer.BCu });
        }

        internal string TextValue(PcbText text) => text.FootprintField switch
        {
            "reference" => Reference, "value" => Value, _ => text.Text
        };

        internal PcbPoint TextPosition(PcbText text) => LocalPosition(text.At - At);

        private PcbPoint LocalPosition(PcbPoint offset)
        {
            var (sin, cos) = MathF.SinCos(-Angle * MathF.PI / 180f);
            return new(At.X + offset.X * cos - offset.Y * sin, At.Y + offset.X * sin + offset.Y * cos);
        }

        public PcbPoint PadPosition(PcbPad pad)
        {
            float radians = -Angle * MathF.PI / 180f;
            float cosine = MathF.Cos(radians), sine = MathF.Sin(radians);
            return new PcbPoint(At.X + pad.At.X * cosine - pad.At.Y * sine,
                At.Y + pad.At.X * sine + pad.At.Y * cosine);
        }

        public void MoveTo(PcbPoint target)
        {
            var delta = target - At;
            At = target;
            foreach (var item in Graphics)
            {
                switch (item)
                {
                    case PcbGraphicLine line:
                        line.Start += delta;
                        line.End += delta;
                        break;
                    case PcbGraphicCircle circle:
                        circle.Center += delta;
                        break;
                }
            }
            foreach (var text in Texts) text.At += delta;
        }

        public override void Draw(System.Drawing.Graphics g, PcbViewTransform vt,
                                  Func<PcbLayer, bool> layerVisible)
        {
            DrawLayer(g, vt, layerVisible);
        }

        internal void DrawLayer(Graphics g, PcbViewTransform vt, Func<PcbLayer, bool> layerVisible,
            Func<PcbItem, bool>? showChild = null, PcbLayer? singleLayer = null)
        {
            if (!IsVisible(layerVisible)) return;
            var artwork = g.Save();
            if (Angle != 0)
            {
                var center = vt.ToScreen(At);
                g.TranslateTransform(center.X, center.Y);
                g.RotateTransform(-Angle);
                g.TranslateTransform(-center.X, -center.Y);
            }
            foreach (var graphic in Graphics.Where(item => showChild?.Invoke(item) != false)) graphic.Draw(g, vt, layerVisible);
            g.Restore(artwork);
            foreach (var text in Texts.Where(item => showChild?.Invoke(item) != false))
                text.DrawText(g, vt, layerVisible, TextValue(text), TextPosition(text));

            foreach (var pad in Pads)
            {
                if (showChild?.Invoke(pad) == false) continue;
                var copper = singleLayer == null ? (vt.CopperStack ?? PcbLayerInfo.CopperLayers)
                    .Where(layer => layerVisible(layer) && pad.HasCopper(layer, Layer))
                    .OrderBy(layer => layer == vt.ActiveLayer).ToArray() : null;
                var maskAndPaste = singleLayer == null ? PcbViewTransform.ApertureLayers
                    .Where(layer => layerVisible(layer) && pad.OnTechnicalLayer(layer, Layer)).ToArray() : null;
                bool drawCopper = singleLayer is { } cu && PcbLayerInfo.IsCopper(cu) && pad.HasCopper(cu, Layer);
                bool drawAperture = singleLayer is { } tech && PcbViewTransform.ApertureLayers.Contains(tech) &&
                    pad.OnTechnicalLayer(tech, Layer);
                if (!drawCopper && !drawAperture && copper is not { Length: > 0 } && maskAndPaste is not { Length: > 0 }) continue;

                var center = vt.ToScreen(PadPosition(pad));
                var state = pad.Angle == 0 ? null : g.Save();
                if (state != null)
                {
                    g.TranslateTransform(center.X, center.Y);
                    g.RotateTransform(-pad.Angle);
                }
                var local = new PcbViewTransform
                {
                    Scale = vt.Scale,
                    OffsetX = (state == null ? center.X : 0) - pad.At.X * vt.Scale,
                    OffsetY = (state == null ? center.Y : 0) - pad.At.Y * vt.Scale,
                    Palette = vt.Palette, ActiveLayer = vt.ActiveLayer, DimInactive = vt.DimInactive,
                    NetInk = vt.NetInk, ObjectOpacity = vt.ObjectOpacity,
                    IsNetHighlighted = vt.IsNetHighlighted, HighlightInk = vt.HighlightInk
                };
                if (drawCopper) pad.DrawLayer(g, local, singleLayer!.Value, pad.Size);
                if (drawAperture) DrawAperture(singleLayer!.Value);
                if (copper != null)
                    foreach (var layer in copper) pad.DrawLayer(g, local, layer, pad.Size);
                if (maskAndPaste != null)
                    foreach (var layer in maskAndPaste) DrawAperture(layer);
                if (state != null) g.Restore(state);

                void DrawAperture(PcbLayer layer)
                {
                    bool isMask = layer is PcbLayer.FMask or PcbLayer.BMask;
                    float margin = isMask ? pad.MaskMargin ?? MaskMargin ?? vt.MaskMargin
                        : pad.PasteMargin ?? PasteMargin ?? vt.PasteMargin;
                    float ratio = isMask ? 0 : pad.PasteRatio ?? PasteRatio ?? vt.PasteRatio;
                    var size = new SizeF(pad.Size.Width * (1 + 2 * ratio) + 2 * margin,
                        pad.Size.Height * (1 + 2 * ratio) + 2 * margin);
                    pad.DrawLayer(g, local, layer, size);
                }
            }

            // 레퍼런스 (텍스트 없을 때)
            if (showChild == null && !Texts.Any(text => text.FootprintField == "reference" || text.Text == Reference) && vt.Scale > 2f && layerVisible(ReferenceLayer))
            {
                var sc = vt.ToScreen(At);
                using var font = new Font("Consolas", Math.Clamp(vt.Scale * 0.8f, 6f, 200f), GraphicsUnit.Pixel);
                using var br   = new SolidBrush(vt.ColorFor(ReferenceLayer));
                var state = g.Save();
                g.TranslateTransform(sc.X, sc.Y);
                if (ReferenceLayer == PcbLayer.BSilkS) g.ScaleTransform(-1, 1);
                g.DrawString(Reference, font, br, 2, -10);
                g.Restore(state);
            }
        }

        public override bool HitTest(PcbPoint pt, float tol)
        {
            foreach (var pad in Pads)
                if (PadPosition(pad).DistanceTo(pt) <= Math.Max(pad.Size.Width, pad.Size.Height) / 2 + tol) return true;
            return BoundingBox.Contains(pt.X, pt.Y);
        }

        public override RectangleF BoundingBox
        {
            get
            {
                if (Pads.Count == 0 && Graphics.Count == 0) return new RectangleF(At.X - 2, At.Y - 2, 4, 4);
                float minX = float.MaxValue, minY = float.MaxValue;
                float maxX = float.MinValue, maxY = float.MinValue;
                foreach (var pad in Pads)
                {
                    var at = PadPosition(pad);
                    float radians = pad.Angle * MathF.PI / 180f;
                    float cosine = Math.Abs(MathF.Cos(radians)), sine = Math.Abs(MathF.Sin(radians));
                    float width = pad.Size.Width * cosine + pad.Size.Height * sine;
                    float height = pad.Size.Width * sine + pad.Size.Height * cosine;
                    var b = new RectangleF(at.X - width / 2, at.Y - height / 2, width, height);
                    if (b.Left   < minX) minX = b.Left;
                    if (b.Top    < minY) minY = b.Top;
                    if (b.Right  > maxX) maxX = b.Right;
                    if (b.Bottom > maxY) maxY = b.Bottom;
                }
                if (Graphics.Count > 0)
                {
                    using var transform = new System.Drawing.Drawing2D.Matrix();
                    transform.RotateAt(-Angle, new PointF(At.X, At.Y));
                    foreach (var graphic in Graphics)
                    {
                        var bounds = graphic.BoundingBox;
                        PointF[] corners = [new(bounds.Left, bounds.Top), new(bounds.Right, bounds.Top),
                            new(bounds.Left, bounds.Bottom), new(bounds.Right, bounds.Bottom)];
                        transform.TransformPoints(corners);
                        foreach (var corner in corners)
                        {
                            minX = Math.Min(minX, corner.X);
                            minY = Math.Min(minY, corner.Y);
                            maxX = Math.Max(maxX, corner.X);
                            maxY = Math.Max(maxY, corner.Y);
                        }
                    }
                }
                return new RectangleF(minX, minY, maxX - minX, maxY - minY);
            }
        }
    }

    // ── 존 (구리 채움)
    internal sealed record CopperZoneSettings(
        string Name = "", string PadConnection = "", float ThermalGap = 0.2f, float ThermalWidth = 0.3f,
        string Smoothing = "", float Radius = 0, int IslandMode = 0, float IslandArea = 10,
        string OutlineHatch = "edge", float OutlinePitch = 0.508f, bool Hatched = false,
        float HatchWidth = 0.5f, float HatchGap = 0.5f, float HatchAngle = 0,
        int HatchSmoothing = 0, float HatchSmoothingValue = 0, float HatchMinHoleArea = 0.3f);

    public class PcbZone : PcbItem
    {
        public PcbZone() => Uuid = Guid.NewGuid().ToString("D");

        internal string? NativeDefinition { get; init; }
        internal PcbLayer[] ZoneLayers { get; set; } = [];
        internal CopperZoneSettings Settings { get; set; } = new();
        internal bool IsRuleArea { get; init; }
        internal bool IsCopperZone => !IsRuleArea && PcbLayerInfo.IsCopper(Layer);
        internal bool NeedsRefill { get; set; }
        internal void InvalidateFill()
        {
            Fills.Clear();
            Filled = false;
            NeedsRefill = true;
        }
        internal List<PcbZoneFill> Fills { get; } = new();
        public bool TracksProhibited { get; init; }
        internal bool ViasProhibited { get; init; }
        internal bool IsOnLayer(PcbLayer layer) => layer == Layer || ZoneLayers.Contains(layer);
        public string         Net       { get; set; } = "GND";
        public PcbLayer       Layer     { get; set; } = PcbLayer.FCu;
        public List<PcbPoint> Polygon   { get; set; } = new();
        public float          Clearance { get; set; } = 0.2f;
        public float          MinWidth  { get; set; } = 0.25f;
        public bool           Filled    { get; set; }

        public override void Draw(System.Drawing.Graphics g, PcbViewTransform vt,
                                  Func<PcbLayer, bool> layerVisible)
        {
            var points = ScreenContour(Polygon, vt);
            if (points.Length < 3) return;
            IEnumerable<PcbLayer> layers = ZoneLayers.Length == 0 ? [Layer] : ZoneLayers;
            foreach (var layer in layers.Where(layerVisible))
            {
                var col = vt.ColorFor(layer, this, Net);
                using var brush = new SolidBrush(Color.FromArgb(col.A * vt.ZoneFillOpacity / 100, col));
                using var pen = new Pen(Selected ? Color.FromArgb(col.A, Color.Yellow) : col);
                var fills = Fills.Where(fill => fill.Layer == layer && fill.Points.Length >= 3).ToArray();
                if (Filled && (vt.ZoneOutline || vt.ZoneFillOpacity > 0))
                {
                    if (fills.Length == 0 && NativeDefinition == null && !vt.ZoneOutline)
                        g.FillPolygon(brush, points);
                    foreach (var fill in fills)
                    {
                        var boundary = ScreenContour(fill.Points, vt);
                        if (boundary.Length < 3) continue;
                        if (vt.ZoneOutline) g.DrawPolygon(pen, boundary);
                        else g.FillPolygon(brush, boundary);
                    }
                }
                DrawOutlineHatch(g, points, pen, vt.Scale);
                g.DrawPolygon(pen, points);
            }
        }

        private void DrawOutlineHatch(Graphics graphics, PointF[] points, Pen pen, float scale)
        {
            if (Settings.OutlineHatch == "none") return;
            var clip = graphics.VisibleClipBounds;
            float low = Math.Max(points.Min(point => point.X - point.Y), clip.Left - clip.Bottom);
            float high = Math.Min(points.Max(point => point.X - point.Y), clip.Right - clip.Top);
            float step = Math.Max(4f, Settings.OutlinePitch * scale * MathF.Sqrt(2));
            if (!float.IsFinite(low) || !float.IsFinite(high) || !float.IsFinite(step) || high <= low) return;
            using var hatch = new Pen(Color.FromArgb(pen.Color.A * 3 / 4, pen.Color));
            for (float diagonal = MathF.Ceiling(low / step) * step; diagonal <= high;)
            {
                var crossings = new List<PointF>();
                for (int i = 0; i < points.Length; i++)
                {
                    var a = points[i];
                    var b = points[(i + 1) % points.Length];
                    float start = a.X - a.Y, end = b.X - b.Y;
                    if ((start > diagonal) == (end > diagonal)) continue;
                    float t = (diagonal - start) / (end - start);
                    crossings.Add(new(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t));
                }
                crossings.Sort((a, b) => a.X.CompareTo(b.X));
                for (int i = 0; i + 1 < crossings.Count; i += 2)
                {
                    var a = crossings[i];
                    var b = crossings[i + 1];
                    float length = b.X - a.X;
                    if (Settings.OutlineHatch == "full" || length <= step)
                        graphics.DrawLine(hatch, a, b);
                    else
                    {
                        float tick = step * 0.5f;
                        graphics.DrawLine(hatch, a, new PointF(a.X + tick, a.Y + tick));
                        graphics.DrawLine(hatch, new PointF(b.X - tick, b.Y - tick), b);
                    }
                }
                float next = diagonal + step;
                if (next == diagonal) break;
                diagonal = next;
            }
        }

        internal bool ContainsFill(PcbPoint point, Func<PcbLayer, bool> visible)
        {
            if (!Filled || NeedsRefill) return false;
            foreach (var fill in Fills.Where(fill => visible(fill.Layer)))
            {
                bool inside = false;
                for (int i = 0; i < fill.Points.Length; i++)
                {
                    var a = fill.Points[i];
                    var b = fill.Points[(i + 1) % fill.Points.Length];
                    if ((a.Y > point.Y) != (b.Y > point.Y) &&
                        point.X < a.X + (point.Y - a.Y) * (b.X - a.X) / (b.Y - a.Y)) inside = !inside;
                }
                if (inside) return true;
            }
            return false;
        }

        private static PointF[] ScreenContour(IEnumerable<PcbPoint> vertices, PcbViewTransform view)
        {
            var points = new List<PointF>();
            foreach (var vertex in vertices)
            {
                var point = view.ToScreen(vertex);
                if (!float.IsFinite(point.X) || !float.IsFinite(point.Y)) return [];
                if (points.Count == 0 || points[^1] != point) points.Add(point);
            }
            if (points.Count > 1 && points[0] == points[^1]) points.RemoveAt(points.Count - 1);
            return points.Distinct().Take(3).Count() == 3 ? points.ToArray() : [];
        }

        public override bool HitTest(PcbPoint pt, float tol)
        {
            if (Polygon.Count < 3) return false;
            for (int i = 0; i < Polygon.Count; i++)
            {
                var a = Polygon[i];
                var b = Polygon[(i + 1) % Polygon.Count];
                float dx = b.X - a.X, dy = b.Y - a.Y;
                float len2 = dx * dx + dy * dy;
                if (len2 < 1e-6f) continue;
                float t = Math.Clamp(((pt.X - a.X) * dx + (pt.Y - a.Y) * dy) / len2, 0, 1);
                float cx = a.X + t * dx, cy = a.Y + t * dy;
                if (new PcbPoint(cx, cy).DistanceTo(pt) <= tol) return true;
            }
            return false;
        }

        public override RectangleF BoundingBox
        {
            get
            {
                if (Polygon.Count == 0) return RectangleF.Empty;
                float minX = float.MaxValue, minY = float.MaxValue;
                float maxX = float.MinValue, maxY = float.MinValue;
                foreach (var p in Polygon)
                {
                    if (p.X < minX) minX = p.X;
                    if (p.X > maxX) maxX = p.X;
                    if (p.Y < minY) minY = p.Y;
                    if (p.Y > maxY) maxY = p.Y;
                }
                return new RectangleF(minX, minY, maxX - minX, maxY - minY);
            }
        }
    }

    // ══════════════════════════════════════════════════════════════
    // PCB 보드 문서
    // ══════════════════════════════════════════════════════════════
    internal sealed record PcbZoneFill(PcbLayer Layer, PcbPoint[] Points, string? Native = null);

    public class PcbBoard
    {
        public string Title    { get; set; } = "New PCB";
        public string Date     { get; set; } = DateTime.Today.ToString("yyyy-MM-dd");
        public string Revision { get; set; } = "1.0";
        public string Company  { get; set; } = "";

        public string Paper { get; set; } = "A4";
        public bool Portrait { get; set; }
        public SizeF? CustomPaperSize { get; set; }
        public SizeF PageSize => Schematic.SchSheet.ResolvePageSize(Paper, Portrait, CustomPaperSize);
        internal int InnerLayerCount { get; set; }
        internal float Thickness { get; set; } = 1.6f;
        internal string? ProjectSettings { get; set; }
        internal string? CustomDesignRules { get; set; }
        internal string? NativeSetup { get; set; }
        internal string? EmbeddedFiles { get; set; }
        internal Dictionary<PcbLayer, string> CopperLayerTypes { get; } = new();
        public float MaskMargin { get; set; }
        public float PasteMargin { get; set; }
        public float PasteRatio { get; set; }
        public bool FrontViasTented { get; set; } = true;
        public bool BackViasTented { get; set; } = true;

        public IReadOnlyList<PcbLayer> CopperStack() => CopperStack(includeConfigured: true);

        private static readonly Dictionary<string, int> InnerCopperByName = PcbLayerInfo.CopperLayers
            .Where(layer => layer is not (PcbLayer.FCu or PcbLayer.BCu))
            .ToDictionary(PcbLayerInfo.Name, layer => (int)layer, StringComparer.Ordinal);
        private static readonly IReadOnlyList<PcbLayer>[] CopperStacks = Enumerable.Range(0, 16)
            .Select(index => Array.AsReadOnly(new[] { PcbLayer.FCu }.Concat(PcbLayerInfo.CopperLayers.Skip(1).Take(index * 2))
                .Append(PcbLayer.BCu).ToArray())).ToArray();

        internal IReadOnlyList<PcbLayer> CopperStack(bool includeConfigured)
        {
            static int Required(PcbLayer layer) => IsInnerCopper(layer) ? (int)layer : 0;
            static bool IsInnerCopper(PcbLayer layer) => (uint)layer > 0 && (uint)layer < (uint)PcbLayer.BCu;
            int count = includeConfigured ? InnerLayerCount : 0;
            foreach (var track in Tracks) count = Math.Max(count, Required(track.Layer));
            foreach (var via in Vias) count = Math.Max(count, Math.Max(Required(via.LayerFrom), Required(via.LayerTo)));
            foreach (var zone in Zones)
            {
                count = Math.Max(count, Required(zone.Layer));
                foreach (var layer in zone.ZoneLayers) count = Math.Max(count, Required(layer));
            }
            foreach (var footprint in Footprints)
                foreach (var pad in footprint.Pads)
                    if (pad.Layers is { } layers)
                        foreach (var layer in layers)
                            count = Math.Max(count, InnerCopperByName.GetValueOrDefault(layer));
            return CopperStacks[(Math.Clamp(count, 0, 30) + 1) / 2];
        }

        // 설계 규칙
        internal Dictionary<PcbLayer, string> UserLayerNames { get; } = new();
        internal HashSet<string> DeclaredNets { get; } = new(StringComparer.Ordinal);
        internal PcbTrackRules TrackRules { get; } = new();
        public float DesignRuleTrackWidth   { get; set; } = 0.25f;
        public float DesignRuleMinClearance { get; set; } = 0.2f;
        public float DesignRuleViaDrill     { get; set; } = 0.4f;
        public float DesignRuleViaSize      { get; set; } = 0.8f;

        // 아이템 리스트
        public List<PcbTrack>         Tracks     { get; set; } = new();
        public List<PcbVia>           Vias       { get; set; } = new();
        public List<PcbGraphicLine>   GLines     { get; set; } = new();
        public List<PcbGraphicPath> GPaths { get; } = new();
        public List<PcbGraphicCircle> GCircles   { get; set; } = new();
        public List<PcbText>          Texts      { get; set; } = new();
        public List<PcbFootprint>     Footprints { get; set; } = new();
        public List<PcbZone>          Zones      { get; set; } = new();

        public IEnumerable<PcbItem> AllItems()
        {
            foreach (var i in GLines)     yield return i;
            foreach (var i in GCircles)   yield return i;
            foreach (var i in GPaths) yield return i;
            foreach (var i in Texts)      yield return i;
            foreach (var i in Zones)      yield return i;
            foreach (var i in Footprints) yield return i;
            foreach (var i in Tracks)     yield return i;
            foreach (var i in Vias)       yield return i;
        }

        public void Add(PcbItem item)
        {
            switch (item)
            {
                case PcbTrack t:         Tracks.Add(t);     break;
                case PcbVia v:           Vias.Add(v);       break;
                case PcbGraphicLine l:   GLines.Add(l);     break;
                case PcbGraphicCircle c: GCircles.Add(c);   break;
                case PcbGraphicPath path: GPaths.Add(path); break;
                case PcbText t:          Texts.Add(t);      break;
                case PcbFootprint f:     f.EnsureFields(); Footprints.Add(f); break;
                case PcbZone z:          Zones.Add(z);      break;
            }
        }

        public void Remove(PcbItem item)
        {
            switch (item)
            {
                case PcbTrack t:         Tracks.Remove(t);     break;
                case PcbVia v:           Vias.Remove(v);       break;
                case PcbGraphicLine l:   GLines.Remove(l);     break;
                case PcbGraphicCircle c: GCircles.Remove(c);   break;
                case PcbGraphicPath path: GPaths.Remove(path); break;
                case PcbText t:          Texts.Remove(t);      break;
                case PcbFootprint f:     Footprints.Remove(f); break;
                case PcbZone z:          Zones.Remove(z);      break;
            }
        }
    }

    // ══════════════════════════════════════════════════════════════
    // 뷰 변환
    // ══════════════════════════════════════════════════════════════
    public class PcbViewTransform
    {
        internal static readonly PcbLayer[] ApertureLayers = [PcbLayer.FPaste, PcbLayer.BPaste, PcbLayer.FMask, PcbLayer.BMask];
        public PcbLayerAppearance? Palette { get; set; }
        public PcbLayer ActiveLayer { get; set; } = PcbLayer.FCu;
        public IReadOnlyList<PcbLayer>? CopperStack { get; set; }
        public float MaskMargin { get; set; }
        public float PasteMargin { get; set; }
        public float PasteRatio { get; set; }
        public bool FrontViasTented { get; set; } = true;
        public bool BackViasTented { get; set; } = true;

        internal bool DimInactive { get; set; }

        public Color ColorFor(PcbLayer layer)
        {
            var color = LayerColor(layer, null);
            return HighlightInk?.Invoke(null, color) ?? color;
        }

        private Color LayerColor(PcbLayer layer, string? net)
        {
            var color = Palette?.Paint(layer) ?? PcbLayerInfo.Get(layer);
            return DimInactive && layer != ActiveLayer && IsNetHighlighted?.Invoke(net) != true ? Color.FromArgb(color.A * 35 / 100, color) : color;
        }

        internal Func<string, Color?>? NetInk { get; set; }
        internal Func<string, string>? ResolveText { get; set; }
        internal Func<string?, bool>? IsNetHighlighted { get; set; }
        internal Func<string?, Color, Color>? HighlightInk { get; set; }
        internal Func<PcbItem, int>? ObjectOpacity { get; set; }
        internal Func<Color, float, Pen>? TrackStroke { get; set; }
        internal int ZoneFillOpacity { get; set; } = 31;

        internal Color ColorFor(PcbLayer layer, PcbItem item, string? net = null)
        {
            var baseColor = LayerColor(layer, net);
            var overrideColor = net != null && PcbLayerInfo.IsCopper(layer) ? NetInk?.Invoke(net) : null;
            int alpha = baseColor.A * (ObjectOpacity?.Invoke(item) ?? 100) / 100;
            var result = Color.FromArgb(alpha, overrideColor ?? baseColor);
            return HighlightInk?.Invoke(net, result) ?? result;
        }

        public float Scale   { get; set; } = 8f;   // px/mm
        public float OffsetX { get; set; } = 40f;
        public float OffsetY { get; set; } = 40f;

        internal bool TrackOutline { get; set; }
        internal bool ZoneOutline { get; set; }
        internal bool FlipBoard { get; set; }
        internal bool MirrorX { get; set; }
        internal bool MirrorY { get; set; }
        internal int QuarterTurns { get; set; }

        internal PcbPoint Orient(PcbPoint point)
        {
            var (x, y) = point;
            if (FlipBoard) x = -x;
            (x, y) = QuarterTurns switch { 1 => (-y, x), 2 => (-x, -y), 3 => (y, -x), _ => (x, y) };
            return new(MirrorX ? -x : x, MirrorY ? -y : y);
        }

        public PointF ToScreen(PcbPoint world)
        {
            var point = Orient(world);
            return new(point.X * Scale + OffsetX, point.Y * Scale + OffsetY);
        }

        public PcbPoint ToWorld(PointF screen)
        {
            float x = (screen.X - OffsetX) / Scale, y = (screen.Y - OffsetY) / Scale;
            var right = Orient(new(1, 0));
            var down = Orient(new(0, 1));
            return new(x * right.X + y * right.Y, x * down.X + y * down.Y);
        }

        internal System.Drawing.Drawing2D.Matrix OrientationMatrix()
        {
            var x = Orient(new(1, 0));
            var y = Orient(new(0, 1));
            return new(x.X, x.Y, y.X, y.Y, OffsetX, OffsetY);
        }

        internal PcbViewTransform Unoriented() => new()
        {
            Scale = Scale, OffsetX = 0, OffsetY = 0, Palette = Palette, ActiveLayer = ActiveLayer,
            CopperStack = CopperStack, MaskMargin = MaskMargin, PasteMargin = PasteMargin, PasteRatio = PasteRatio,
            FrontViasTented = FrontViasTented, BackViasTented = BackViasTented,
            TrackOutline = TrackOutline, ZoneOutline = ZoneOutline
        };

        public RectangleF RectToScreen(RectangleF rect)
        {
            var a = ToScreen(new(rect.Left, rect.Top));
            var b = ToScreen(new(rect.Right, rect.Bottom));
            return RectangleF.FromLTRB(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Max(a.X, b.X), Math.Max(a.Y, b.Y));
        }

        internal RectangleF RectToWorld(RectangleF rect)
        {
            var a = ToWorld(new(rect.Left, rect.Top));
            var b = ToWorld(new(rect.Right, rect.Bottom));
            return RectangleF.FromLTRB(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Max(a.X, b.X), Math.Max(a.Y, b.Y));
        }
    }
}
