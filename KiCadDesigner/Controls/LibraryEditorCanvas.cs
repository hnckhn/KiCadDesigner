using System.Drawing.Drawing2D;
using KiCadDesigner.PCB;
using Node = KiCadDesigner.PCB.PcbFileIo.SNode;

namespace KiCadDesigner.Controls;

internal sealed partial class LibraryEditor
{
    private sealed class EditorCanvas(LibraryEditor editor) : Control
    {
        private const float BaseScale = 32;
        private float _scale = BaseScale;
        internal float ZoomRatio => _scale / BaseScale;
        private PointF _pan;
        private Point? _mouseDown;
        private PointF _cursor;
        private bool _panning, _dragging;
        private Point _lastMouse;
        private float Step => editor._gridSize.SelectedItem is float spacing ? spacing : 1.27f;
        internal Point Center => new(Width / 2, Height / 2);
        private float YSign => editor._footprint ? 1 : -1;
        private float XSign => editor._bottomLibraryView ? -1 : 1;
        private PointF Origin => new(Center.X + _pan.X, Center.Y + _pan.Y);
        private PointF ToScreen(PointF p) => new(Origin.X + p.X * _scale * XSign, Origin.Y + p.Y * _scale * YSign);
        private PointF ToWorld(PointF p) => new((p.X - Origin.X) / _scale * XSign, (p.Y - Origin.Y) / _scale * YSign);
        private PointF Snap(PointF p) => new(MathF.Round(p.X / Step) * Step, MathF.Round(p.Y / Step) * Step);

        protected override void OnHandleCreated(EventArgs e)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            TabStop = true;
            base.OnHandleCreated(e);
        }

        private IEnumerable<Node> VisibleItems() => editor.EditableObjects().Where(node =>
        {
            if (!editor._footprint)
                return editor._visibleCategories[Category(node)] && (node.Name != "property" || editor.IsSymbolFieldShown(node));
            var layers = node.Child("layers")?.Atoms ?? [node.Child("layer")?.StrAt(0) ?? ""];
            return editor.FootprintObjectShown(node) && layers.Any(editor.IsLibraryLayerVisible);
        });

        internal void Fit()
        {
            RectangleF? bounds = null;
            foreach (var node in VisibleItems())
            {
                using var path = Shape(node);
                if (path.PointCount == 0) continue;
                var box = path.GetBounds();
                bounds = bounds is { } previous ? RectangleF.Union(previous, box) : box;
            }
            if (bounds is { } rect && ClientSize.Width > 30 && ClientSize.Height > 30)
            {
                _scale = Math.Clamp(Math.Min((Width - 30) / Math.Max(rect.Width, 2),
                    (Height - 30) / Math.Max(rect.Height, 2)), 1, 150);
                _pan = new(-(rect.Left + rect.Width / 2) * _scale * XSign,
                    -(rect.Top + rect.Height / 2) * YSign * _scale);
            }
            else { _pan = PointF.Empty; _scale = BaseScale; }
            editor.RefreshFootprintZoom();
            Invalidate();
        }

        internal void Zoom(float factor, Point cursor)
        {
            PointF world = ToWorld(cursor);
            _scale = Math.Clamp(_scale * factor, 1, 650);
            PointF mapped = ToScreen(world);
            _pan = new(_pan.X + cursor.X - mapped.X, _pan.Y + cursor.Y - mapped.Y);
            editor.RefreshFootprintZoom();
            Invalidate();
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            Zoom(MathF.Pow(1.2f, e.Delta / 120f), e.Location);
            base.OnMouseWheel(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (!editor._properties.EndEdit()) return;
            Focus();
            _lastMouse = e.Location;
            if (e.Button == MouseButtons.Middle || (e.Button == MouseButtons.Right && editor._tool == "select"))
            {
                _panning = true;
                Capture = true;
                Cursor = Cursors.SizeAll;
                return;
            }
            if (e.Button == MouseButtons.Right)
            {
                editor.SetTool("select");
                return;
            }
            if (e.Button != MouseButtons.Left) return;
            if (editor._tool != "select")
            {
                editor.Run(() => editor.Place(Snap(ToWorld(e.Location))));
                return;
            }
            editor.Select(HitTest(e.Location) ?? editor._item);
            _mouseDown = e.Location;
            Capture = true;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (_panning)
                _pan = new(_pan.X + e.X - _lastMouse.X, _pan.Y + e.Y - _lastMouse.Y);
            if (_mouseDown is { } start && Distance(start, e.Location) >= 4) _dragging = true;
            _cursor = Snap(ToWorld(e.Location));
            editor._status.Text = $"  X {N(_cursor.X)} mm   Y {N(_cursor.Y)} mm      그리드 {N(Step)} mm";
            _lastMouse = e.Location;
            Invalidate();
            base.OnMouseMove(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left && _dragging && _mouseDown is { } start)
            {
                PointF a = Snap(ToWorld(start)), b = Snap(ToWorld(e.Location));
                editor.MoveSelection(new(b.X - a.X, b.Y - a.Y));
            }
            ResetGesture();
            Capture = false;
            Invalidate();
            base.OnMouseUp(e);
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            if (!Capture) ResetGesture();
            base.OnMouseCaptureChanged(e);
        }

        private void ResetGesture()
        {
            _mouseDown = null;
            _panning = _dragging = false;
            Cursor = editor._tool == "select" ? Cursors.Default : Cursors.Cross;
        }

        private Node? HitTest(Point position)
        {
            using var matrix = ViewMatrix();
            using var pen = new Pen(Color.Black, 10);
            foreach (var node in VisibleItems().Where(editor.PassesFilter).OrderBy(node => node.Name is "pad" or "pin" ? 0 : 1))
            {
                using var path = Shape(node);
                if (path.PointCount == 0) continue;
                path.Transform(matrix);
                if (path.IsOutlineVisible(position, pen) ||
                    (node.Name is "pad" or "text" or "property" or "fp_text" && path.IsVisible(position)))
                    return node;
            }
            return null;
        }

        private Matrix ViewMatrix() => new(XSign * _scale, 0, 0, YSign * _scale, Origin.X, Origin.Y);

        internal void MirrorHorizontally()
        {
            _pan.X = -_pan.X;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(editor._footprint ? Color.FromArgb(15, 27, 41) : Color.FromArgb(243, 242, 237));
            var origin = Origin;
            Color axes = editor._footprint ? Color.FromArgb(75, 102, 120) : Color.FromArgb(174, 187, 197);
            using var axisPen = new Pen(editor._footprint ? axes : Color.FromArgb(62, 74, 145));
            g.DrawLine(axisPen, 0, origin.Y, Width, origin.Y);
            g.DrawLine(axisPen, origin.X, 0, origin.X, Height);
            if (editor._grid)
            {
                float step = Step * _scale;
                while (step < 11) step *= 2;
                using var dots = new SolidBrush(axes);
                for (float x = (origin.X % step + step) % step; x < Width; x += step)
                    for (float y = (origin.Y % step + step) % step; y < Height; y += step)
                        g.FillRectangle(dots, x, y, 1, 1);
            }
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var matrix = ViewMatrix();
            var items = VisibleItems();
            if (!editor._footprint)
                items = items.OrderBy(node => node.Name switch { "pin" => 1, "text" or "property" => 2, _ => 0 });
            foreach (var node in items) DrawItem(g, matrix, node);
            if (!editor._footprint && editor._visibleCategories[1] && editor._item is { } symbol)
            {
                int y = 8;
                void DrawMetadata(string value)
                {
                    TextRenderer.DrawText(g, value, Theme.FontNormal, new Rectangle(12, y, Math.Max(0, Width - 24), 24),
                        SymbolLabelColor, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                    y += 24;
                }
                if (editor._symbolNameVisibility?.Checked == true) DrawMetadata(symbol.StrAt(0));
                foreach (var field in symbol.Children.Where(node => IsLibraryMetadata(node) && editor.IsSymbolFieldShown(node)))
                    if (field.StrAt(1).Length > 0) DrawMetadata(field.StrAt(0) + "  " + field.StrAt(1));
            }
            if (editor._start is { } start)
            {
                using var preview = new Pen(Color.DeepSkyBlue, 1.5f) { DashStyle = DashStyle.Dash };
                var a = ToScreen(start);
                var b = ToScreen(_cursor);
                switch (editor._tool)
                {
                    case "arc" when editor._mid is { } mid:
                        using (var arc = new GraphicsPath())
                        {
                            AddArc(arc, a, ToScreen(mid), b);
                            if (arc.PointCount > 0) g.DrawPath(preview, arc);
                        }
                        break;
                    case "rect": g.DrawRectangle(preview, BoxBetween(a, b)); break;
                    case "circle":
                        float radius = Distance(a, b);
                        g.DrawEllipse(preview, a.X - radius, a.Y - radius, 2 * radius, 2 * radius);
                        break;
                    default: g.DrawLine(preview, a, b); break;
                }
            }
            base.OnPaint(e);
        }

        private void DrawItem(Graphics g, Matrix matrix, Node node)
        {
            using var path = Shape(node);
            if (path.PointCount == 0) return;
            bool selected = node == editor._selected;
            path.Transform(matrix);
            PointF offset = default;
            if (selected && _dragging && _mouseDown is { } down)
            {
                var start = ToScreen(Snap(ToWorld(down)));
                var end = ToScreen(_cursor);
                offset = new(end.X - start.X, end.Y - start.Y);
                using var transform = new Matrix(1, 0, 0, 1, offset.X, offset.Y);
                path.Transform(transform);
            }
            Color ink = ItemColor(node);
            if (ink.A == 0) return;
            bool isText = node.Name is "property" or "fp_text" or "text";
            if (isText)
            {
                PointF at = ToScreen(PointOf(node.Child("at")));
                at = new(at.X + offset.X, at.Y + offset.Y);
                if (editor._footprint)
                    DrawLabel(g, LabelText(node), at, Math.Clamp(TextHeight(node) * _scale, 2, 350), ink,
                        (node.Child("at")?.F(2) ?? 0) * XSign);
                else
                {
                    var justify = node.Child("effects")?.Child("justify")?.Atoms ?? [];
                    DrawSymbolText(g, LabelText(node), at, TextHeight(node), ink, node.Child("at")?.F(2) ?? 0,
                        justify.Contains("left") ? StringAlignment.Near : justify.Contains("right") ? StringAlignment.Far : StringAlignment.Center,
                        justify.Contains("top") ? StringAlignment.Near : justify.Contains("bottom") ? StringAlignment.Far : StringAlignment.Center,
                        TextWidth(node));
                }
            }
            else
            {
                bool filled = node.Name == "pad" || (node.Child("fill") is { } fill &&
                    (fill.StrAt(0) is "yes" or "solid" || fill.Child("type")?.StrAt(0) is "background" or "outline"));
                if (filled)
                {
                    bool bodyFill = !editor._footprint && node.Child("fill")?.Child("type")?.StrAt(0) == "background";
                    using var brush = new SolidBrush(editor._footprint ? Color.FromArgb(ink.A * (node.Name == "pad" ? 195 : 49) / 255, ink)
                        : bodyFill ? Color.FromArgb(255, 255, 194) : ink);
                    g.FillPath(brush, path);
                }
                float width = node.Child("stroke")?.Child("width")?.F(0) ?? node.Child("width")?.F(0) ?? 0.13f;
                using var pen = new Pen(ink, Math.Clamp(width * _scale, 1, 80)) { LineJoin = LineJoin.Round };
                g.DrawPath(pen, path);
                if (node.Name is "pin" or "pad")
                {
                    var at = ToScreen(PointOf(node.Child("at")));
                    at = new(at.X + offset.X, at.Y + offset.Y);
                    if (node.Name == "pad" && node.Child("drill") is { } drill)
                    {
                        int index = drill.StrAt(0) == "oval" ? 1 : 0;
                        float w = drill.F(index) * _scale;
                        float h = index == 1 ? drill.F(2) * _scale : w;
                        if (w > 0 && h > 0)
                        {
                            var state = g.Save();
                            var shift = PointOf(drill.Child("offset"));
                            g.TranslateTransform(at.X, at.Y);
                            g.ScaleTransform(XSign, 1);
                            g.RotateTransform(-(node.Child("at")?.F(2) ?? 0));
                            using var hole = new SolidBrush(Color.FromArgb(15, 27, 41));
                            g.FillEllipse(hole, -w / 2 + shift.X * _scale, -h / 2 + shift.Y * _scale, w, h);
                            g.Restore(state);
                        }
                    }
                    if (node.Name == "pin") DrawSymbolPinLabels(g, node, at, offset, ink);
                    else DrawLabel(g, node.StrAt(0), at, Math.Clamp(_scale * 0.45f, 9, 28), Color.FromArgb(ink.A, Color.White), 0);
                }
            }
            if (selected)
            {
                using var highlight = new Pen(editor._footprint ? Color.Aqua : Color.DodgerBlue, 2);
                g.DrawPath(highlight, path);
            }
        }

        private Color ItemColor(Node node)
        {
            if (!editor._footprint)
            {
                if (IsHidden(node)) return Color.FromArgb(177, 177, 177);
                return node.Name is "text" or "property" ? SymbolLabelColor : Color.FromArgb(132, 0, 0);
            }
            return editor.FootprintInk(node);
        }

        private static Color SymbolLabelColor => Color.FromArgb(0, 91, 96);

        private static bool IsHidden(Node node) =>
            node.RawAtoms.Contains("hide") || node.Child("effects")?.RawAtoms.Contains("hide") == true ||
            (node.Child("hide") ?? node.Child("effects")?.Child("hide")) is { } flag && flag.StrAt(0) != "no";

        private void DrawSymbolPinLabels(Graphics g, Node pin, PointF at, PointF drag, Color ink)
        {
            var body = ToScreen(PinEnd(pin));
            body = new(body.X + drag.X, body.Y + drag.Y);
            float angle = (pin.Child("at")?.F(2) ?? 0) * MathF.PI / 180;
            float dx = MathF.Cos(angle), dy = -MathF.Sin(angle);
            bool vertical = Math.Abs(dy) > Math.Abs(dx);
            float rotation = vertical ? 90 : 0;
            float ring = Math.Max(1, _scale * 0.4f);
            using var marker = new Pen(ink, Math.Max(0.6f, _scale * 0.055f));
            if (pin.StrAt(0) == "no_connect")
            {
                g.DrawLine(marker, at.X - ring, at.Y - ring, at.X + ring, at.Y + ring);
                g.DrawLine(marker, at.X - ring, at.Y + ring, at.X + ring, at.Y - ring);
            }
            else g.DrawEllipse(marker, at.X - ring, at.Y - ring, 2 * ring, 2 * ring);
            var nameSettings = editor._item?.Child("pin_names");
            var numberSettings = editor._item?.Child("pin_numbers");
            float inside = nameSettings?.Child("offset")?.F(0) ?? 0.762f;
            var center = new PointF((at.X + body.X) / 2, (at.Y + body.Y) / 2);
            float margin = 0.21f * _scale;
            PointF Across(float distance) => vertical ? new(center.X - distance, center.Y) : new(center.X, center.Y - distance);
            if ((numberSettings == null || !IsHidden(numberSettings)) && pin.Child("number") is { } number)
            {
                bool below = inside <= 0 && (nameSettings == null || !IsHidden(nameSettings));
                DrawSymbolText(g, number.StrAt(0), Across(below ? -margin : margin), TextHeight(number), ink, rotation,
                    StringAlignment.Center, below ? StringAlignment.Near : StringAlignment.Far, TextWidth(number));
            }
            if ((nameSettings != null && IsHidden(nameSettings)) || pin.Child("name") is not { } name ||
                name.StrAt(0) == "~") return;
            if (inside <= 0)
            {
                DrawSymbolText(g, name.StrAt(0), Across(margin), TextHeight(name), SymbolLabelColor, rotation,
                    StringAlignment.Center, StringAlignment.Far, TextWidth(name));
                return;
            }
            var anchor = new PointF(body.X + dx * inside * _scale, body.Y + dy * inside * _scale);
            DrawSymbolText(g, name.StrAt(0), anchor, TextHeight(name), SymbolLabelColor, rotation,
                (vertical ? dy < 0 : dx > 0) ? StringAlignment.Near : StringAlignment.Far, StringAlignment.Center,
                TextWidth(name));
        }

        private void DrawSymbolText(Graphics g, string value, PointF anchor, float heightMm, Color color,
            float angle, StringAlignment horizontal, StringAlignment vertical, float widthMm)
        {
            float height = heightMm * _scale;
            if (height < 2 || widthMm <= 0 || string.IsNullOrEmpty(value)) return;
            using var family = new FontFamily("Segoe UI Light");
            using var format = (StringFormat)StringFormat.GenericTypographic.Clone();
            // Font em size is larger than its capital height. The KiCad size specifies the latter.
            float em = height * 1.43f;
            using var font = new Font(family, em, GraphicsUnit.Pixel);
            using var brush = new SolidBrush(color);
            var parts = System.Text.RegularExpressions.Regex.Split(value, @"([_~\^]\{[^{}]*\})");
            float Advance(string part) => part.Length == 0 ? 0 : g.MeasureString(part, font, PointF.Empty, format).Width;
            bool Markup(string part) => part.Length >= 3 && part[1] == '{' && part[^1] == '}';
            float width = parts.Sum(part => Advance(Markup(part) ? part[2..^1] : part) *
                (Markup(part) && part[0] != '~' ? 0.72f : 1f));
            float x = horizontal == StringAlignment.Near ? 0 : horizontal == StringAlignment.Far ? -width : -width / 2;
            float y = vertical == StringAlignment.Near ? 0 : vertical == StringAlignment.Far ? -height : -height / 2;
            using var cap = new GraphicsPath();
            cap.AddString("H", family, (int)FontStyle.Regular, em, PointF.Empty, format);
            float capTop = cap.GetBounds().Top;
            var state = g.Save();
            g.TranslateTransform(anchor.X, anchor.Y);
            g.RotateTransform(-angle);
            g.ScaleTransform(widthMm / heightMm, 1);
            foreach (var part in parts)
            {
                bool markup = Markup(part);
                string text = markup ? part[2..^1] : part;
                if (text.Length == 0) continue;
                float scale = markup && part[0] != '~' ? 0.72f : 1f;
                float shift = markup ? part[0] == '_' ? height * 0.4f : part[0] == '^' ? -height * 0.24f : 0 : 0;
                float advance = Advance(text) * scale;
                using var shape = new GraphicsPath();
                shape.AddString(text, family, (int)FontStyle.Regular, em * scale, new PointF(x, y - capTop * scale + shift), format);
                g.FillPath(brush, shape);
                if (markup && part[0] == '~')
                {
                    using var overbar = new Pen(color, Math.Max(0.6f, height * 0.07f));
                    g.DrawLine(overbar, x, y - height * 0.14f, x + advance, y - height * 0.14f);
                }
                x += advance;
            }
            g.Restore(state);
        }

        private void DrawLabel(Graphics g, string text, PointF at, float size, Color color, float angle)
        {
            if (text.Length == 0 || size < 3) return;
            using var font = new Font(SystemFonts.MessageBoxFont!.FontFamily, size, GraphicsUnit.Pixel);
            using var brush = new SolidBrush(color);
            using var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            var state = g.Save();
            g.TranslateTransform(at.X, at.Y);
            g.RotateTransform(-angle);
            g.DrawString(text, font, brush, PointF.Empty, format);
            g.Restore(state);
        }

        private static string LabelText(Node node) => node.StrAt(node.Name == "text" ? 0 : 1);
        private static bool IsLibraryMetadata(Node node) =>
            node.Name == "property" && node.StrAt(0) is "ki_keywords" or "ki_fp_filters";
        private static Node? TextSize(Node node) => node.Child("effects")?.Child("font")?.Child("size");
        private static float TextHeight(Node node) => TextSize(node)?.F(1) ?? 1.27f;
        private static float TextWidth(Node node) => TextSize(node)?.F(0) ?? 1.27f;
        private static PointF PointOf(Node? node) => node == null ? default : new(node.F(0), node.F(1));
        private static RectangleF BoxBetween(PointF a, PointF b) => RectangleF.FromLTRB(Math.Min(a.X, b.X),
            Math.Min(a.Y, b.Y), Math.Max(a.X, b.X), Math.Max(a.Y, b.Y));
        private static PointF PinEnd(Node node)
        {
            var at = node.Child("at");
            PointF start = PointOf(at);
            float angle = (at?.F(2) ?? 0) * MathF.PI / 180;
            float length = node.Child("length")?.F(0) ?? 0;
            return new(start.X + length * MathF.Cos(angle), start.Y + length * MathF.Sin(angle));
        }

        private GraphicsPath Shape(Node node)
        {
            var path = new GraphicsPath();
            var start = PointOf(node.Child("start"));
            var end = PointOf(node.Child("end"));
            var at = PointOf(node.Child("at"));
            float rotation = node.Child("at")?.F(2) ?? 0;
            switch (node.Name)
            {
                case "pin":
                    path.AddLine(at, PinEnd(node));
                    break;
                case "fp_line":
                    path.AddLine(start, end);
                    break;
                case "fp_rect": case "rectangle":
                    path.AddRectangle(BoxBetween(start, end));
                    break;
                case "fp_circle": case "circle":
                    var center = PointOf(node.Child("center"));
                    float radius = node.Child("radius")?.F(0) ?? Distance(center, end);
                    if (radius > 0) path.AddEllipse(center.X - radius, center.Y - radius, radius * 2, radius * 2);
                    break;
                case "arc": case "fp_arc":
                    if (node.Child("mid") is { } mid) AddArc(path, start, PointOf(mid), end);
                    break;
                case "fp_poly": case "polyline": case "bezier": case "fp_curve":
                    var points = node.Child("pts")?.Children.Where(child => child.Name == "xy").Select(PointOf).ToArray() ?? [];
                    if (points.Length == 4 && node.Name is "bezier" or "fp_curve") path.AddBeziers(points);
                    else if (points.Length > 2 && node.Name == "fp_poly") path.AddPolygon(points);
                    else if (points.Length > 1) path.AddLines(points);
                    break;
                case "pad":
                    PointF size = PointOf(node.Child("size"));
                    if (size.X <= 0 || size.Y <= 0) break;
                    var pad = new RectangleF(at.X - size.X / 2, at.Y - size.Y / 2, size.X, size.Y);
                    string shape = node.StrAt(2);
                    if (shape == "circle") path.AddEllipse(pad);
                    else if (shape is "oval" or "roundrect")
                    {
                        float ratio = shape == "oval" ? 0.5f : Math.Clamp(node.Child("roundrect_rratio")?.F(0) ?? 0.25f, 0, 0.5f);
                        float diameter = Math.Min(pad.Width, pad.Height) * 2 * ratio;
                        if (diameter <= 0) path.AddRectangle(pad);
                        else
                        {
                            path.AddArc(pad.Left, pad.Top, diameter, diameter, 180, 90);
                            path.AddArc(pad.Right - diameter, pad.Top, diameter, diameter, 270, 90);
                            path.AddArc(pad.Right - diameter, pad.Bottom - diameter, diameter, diameter, 0, 90);
                            path.AddArc(pad.Left, pad.Bottom - diameter, diameter, diameter, 90, 90);
                            path.CloseFigure();
                        }
                    }
                    else path.AddRectangle(pad);
                    RotatePath(path, at, rotation);
                    break;
                case "fp_text": case "property": case "text":
                    if ((!editor._footprint && IsLibraryMetadata(node)) || node.Child("at") == null || LabelText(node).Length == 0 ||
                        (IsHidden(node) && (editor._footprint || node.Name != "property" ||
                        !editor._fieldVisibility.ContainsKey(node.StrAt(0))))) break;
                    float height = TextHeight(node);
                    if (height <= 0 || TextWidth(node) <= 0) break;
                    float width = Math.Max(0.4f, LabelText(node).Length * TextWidth(node) * (editor._footprint ? 0.57f : 0.72f));
                    var justification = editor._footprint ? new List<string>() : node.Child("effects")?.Child("justify")?.Atoms ?? [];
                    float left = justification.Contains("left") ? 0 : justification.Contains("right") ? -width : -width / 2;
                    float top = justification.Contains("top") ? 0 : justification.Contains("bottom") ? -height : -height / 2;
                    path.AddRectangle(new RectangleF(at.X + left, at.Y + (YSign < 0 ? -(top + height) : top), width, height));
                    RotatePath(path, at, rotation);
                    break;
            }
            return path;
        }

        private void RotatePath(GraphicsPath path, PointF at, float angle)
        {
            if (angle == 0 || path.PointCount == 0) return;
            using var rotation = new Matrix();
            rotation.RotateAt(editor._footprint ? -angle : angle, at);
            path.Transform(rotation);
        }

        private static void AddArc(GraphicsPath path, PointF a, PointF b, PointF c)
        {
            float bx = b.X - a.X, by = b.Y - a.Y, cx = c.X - a.X, cy = c.Y - a.Y;
            float cross = 2 * (bx * cy - by * cx);
            if (Math.Abs(cross) < 0.00001f) { path.AddLines([a, b, c]); return; }
            float bb = bx * bx + by * by, cc = cx * cx + cy * cy;
            var center = new PointF(a.X + (bb * cy - cc * by) / cross, a.Y + (bx * cc - cx * bb) / cross);
            float radius = Distance(a, center);
            float Angle(PointF p) => MathF.Atan2(p.Y - center.Y, p.X - center.X) * (180 / MathF.PI);
            float start = Angle(a);
            float sweep = (Angle(c) - start + 360) % 360;
            if ((Angle(b) - start + 360) % 360 > sweep) sweep -= 360;
            if (radius > 0 && float.IsFinite(radius)) path.AddArc(center.X - radius, center.Y - radius,
                2 * radius, 2 * radius, start, sweep);
        }
    }
}
