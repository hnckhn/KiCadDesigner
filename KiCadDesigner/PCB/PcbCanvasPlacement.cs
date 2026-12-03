using KiCadDesigner.PCB;

namespace KiCadDesigner.Controls;

public partial class PcbCanvas
{
    private readonly List<PcbPoint> _placementPoints = [];
    private string? _placementSetup;
    private PcbPoint _gridPlacementOrigin;
    private PcbPoint GridPlacementOrigin
    {
        get
        {
            if (_placementSetup != Board.NativeSetup)
            {
                _placementSetup = Board.NativeSetup;
                _gridPlacementOrigin = PcbFileIo.ReadPlacementOrigin(_placementSetup, "grid_origin");
            }
            return _gridPlacementOrigin;
        }
    }

    internal void ChangePlacementOrigin(bool grid, PcbPoint point)
    {
        string key = grid ? "grid_origin" : "aux_axis_origin";
        if (PcbFileIo.ReadPlacementOrigin(Board.NativeSetup, key) == point) return;
        Board.NativeSetup = PcbFileIo.SetPlacementOrigin(Board.NativeSetup, key, point);
        RecordEdit();
        Invalidate();
    }

    internal void BeginPlacement(PcbTool tool)
    {
        SetTool(tool);
        if ((tool is PcbTool.Zone or PcbTool.RuleArea) && !Board.CopperStack().Contains(ActiveLayer))
            SetRoutingLayer(PcbLayer.FCu);
        Focus();
        StatusChanged?.Invoke(this, tool switch
        {
            PcbTool.GraphicArc => "원호 · 중심, 시작점, 끝점 순서로 클릭",
            PcbTool.GraphicBezier => "베지어 · 시작점, 제어점 2개, 끝점 순서로 클릭",
            PcbTool.GraphicPolygon or PcbTool.Zone or PcbTool.RuleArea => "꼭짓점을 클릭하고 마지막 점에서 더블 클릭",
            PcbTool.GraphicRectangle => "사각형 · 마주 보는 두 모서리를 클릭",
            PcbTool.GridOrigin or PcbTool.DrillOrigin => "원점 위치를 클릭하세요.",
            _ => "캔버스를 클릭해 배치하세요."
        });
    }

    private void AppendPlacementPoint(PcbPoint point)
    {
        if (_placementPoints.Count > 0 && _placementPoints[^1] == point) return;
        _placementPoints.Add(point);
        _drawCursor = point;
        if (CurrentTool == PcbTool.GraphicRectangle && _placementPoints.Count == 2)
            FinishPlacementPath("gr_rect", _placementPoints);
        if (CurrentTool == PcbTool.GraphicArc && _placementPoints.Count == 3)
            FinishPlacementPath("gr_arc", ArcAnchors(_placementPoints[0], _placementPoints[1], point));
        if (CurrentTool == PcbTool.GraphicBezier && _placementPoints.Count == 4)
            FinishPlacementPath("gr_curve", _placementPoints);
        Invalidate();
    }

    private static PcbPoint[] ArcAnchors(PcbPoint center, PcbPoint start, PcbPoint end)
    {
        float radius = center.DistanceTo(start);
        if (radius <= .001f || center.DistanceTo(end) <= .001f) return [];
        float a = MathF.Atan2(start.Y - center.Y, start.X - center.X);
        float b = MathF.Atan2(end.Y - center.Y, end.X - center.X);
        float sweep = MathF.IEEERemainder(b - a, MathF.Tau);
        if (Math.Abs(sweep) < .001f) return [];
        PcbPoint At(float angle) => center + new PcbPoint(radius * MathF.Cos(angle), radius * MathF.Sin(angle));
        return [start, At(a + sweep / 2), At(a + sweep)];
    }

    private void FinishPlacementPath(string kind, IReadOnlyList<PcbPoint> points)
    {
        if ((kind == "gr_poly" && points.Distinct().Count() < 3) || points.Count < 2 ||
            kind == "gr_rect" && (points[0].X == points[1].X || points[0].Y == points[1].Y))
        {
            if (kind != "gr_poly" && _placementPoints.Count > 1)
                _placementPoints.RemoveAt(_placementPoints.Count - 1);
            return;
        }
        Board.Add(PcbFileIo.CreateGraphicPath(kind, ActiveLayer, PcbBoardSettings.GraphicWidth(Board, ActiveLayer), points));
        _placementPoints.Clear();
        RecordEdit();
        Invalidate();
    }

    private void FinishPlacementZone()
    {
        if (_zonePolygon.Distinct().Count() < 3) return;
        bool ruleArea = CurrentTool == PcbTool.RuleArea;
        string net = "";
        if (!ruleArea)
        {
            using var dialog = new ThemedDialog { Text = "채움 영역의 넷", ClientSize = new(320, 100),
                StartPosition = FormStartPosition.CenterParent, ShowInTaskbar = false,
                FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false };
            var nets = new ComboBox { Left = 12, Top = 10, Width = 295, DropDownStyle = ComboBoxStyle.DropDownList };
            nets.Items.Add("(넷 없음)");
            nets.Items.AddRange(PcbRatsnest.Names(Board).OrderBy(name => name).Cast<object>().ToArray());
            nets.SelectedIndex = 0;
            var ok = new Button { Text = "확인", Left = 144, Top = 57, DialogResult = DialogResult.OK };
            var cancel = new Button { Text = "취소", Left = 226, Top = 57, DialogResult = DialogResult.Cancel };
            dialog.Controls.AddRange([nets, ok, cancel]);
            dialog.AcceptButton = ok;
            dialog.CancelButton = cancel;
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            if (nets.SelectedIndex > 0) net = (string)nets.SelectedItem!;
        }
        Board.Add(new PcbZone { Polygon = new(_zonePolygon), Layer = ActiveLayer, Net = net,
            IsRuleArea = ruleArea, TracksProhibited = ruleArea, ViasProhibited = ruleArea, NeedsRefill = !ruleArea });
        _zonePolygon.Clear();
        RecordEdit();
        Invalidate();
    }

    private void DrawPlacementPreview(Graphics graphics)
    {
        if (_placementPoints.Count == 0) return;
        var start = _placementPoints[0];
        using var pen = new Pen(_vt.ColorFor(ActiveLayer), 1.5f);
        if (CurrentTool == PcbTool.GraphicRectangle)
        {
            var a = _vt.ToScreen(start);
            var b = _vt.ToScreen(_drawCursor);
            var c = _vt.ToScreen(new PcbPoint(start.X, _drawCursor.Y));
            var d = _vt.ToScreen(new PcbPoint(_drawCursor.X, start.Y));
            graphics.DrawPolygon(pen, [a, c, b, d]);
        }
        else if (CurrentTool == PcbTool.GraphicArc && _placementPoints.Count == 2 &&
            ArcAnchors(start, _placementPoints[1], _drawCursor) is { Length: 3 } arc)
        {
            var shape = PcbFileIo.CreateGraphicPath("gr_arc", ActiveLayer, .15f, arc);
            graphics.DrawLines(pen, shape.Vertices.Select(_vt.ToScreen).ToArray());
        }
        else if (CurrentTool == PcbTool.GraphicBezier && _placementPoints.Count == 3)
            graphics.DrawBezier(pen, _vt.ToScreen(start), _vt.ToScreen(_placementPoints[1]),
                _vt.ToScreen(_placementPoints[2]), _vt.ToScreen(_drawCursor));
        else graphics.DrawLines(pen, _placementPoints.Append(_drawCursor).Select(_vt.ToScreen).ToArray());
    }
    internal static Bitmap PlacementIcon(string key)
    {
        if (key is "via" or "grid" or "undo" or "settings" or "cancel" or "layer" or "zoom") return RouteIcon(key);
        var bitmap = new Bitmap(20, 20);
        using var g = Graphics.FromImage(bitmap);
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        using var ink = new Pen(Color.FromArgb(74, 122, 151), 1.6f);
        using var fill = new SolidBrush(Color.FromArgb(100, 74, 155, 185));
        switch (key)
        {
            case "zoomIn": case "zoomOut":
                g.DrawEllipse(ink, 2, 2, 12, 12);
                g.DrawLine(ink, 13, 13, 18, 18);
                g.DrawLine(ink, 5, 8, 11, 8);
                if (key == "zoomIn") g.DrawLine(ink, 8, 5, 8, 11);
                break;
            case "save":
                g.DrawRectangle(ink, 3, 2, 14, 16);
                g.DrawRectangle(ink, 6, 2, 8, 5);
                g.FillRectangle(fill, 6, 11, 8, 7);
                break;
            case "copy": case "file": case "paste":
                if (key == "copy") g.DrawRectangle(ink, 2, 2, 10, 13);
                g.FillRectangle(fill, 6, 5, 11, 13); g.DrawRectangle(ink, 6, 5, 11, 13);
                g.DrawLine(ink, 8, 10, 15, 10); g.DrawLine(ink, 8, 13, 15, 13);
                break;
            case "cut":
                g.DrawEllipse(ink, 2, 10, 6, 6); g.DrawEllipse(ink, 2, 3, 6, 6);
                g.DrawLine(ink, 7, 7, 17, 15); g.DrawLine(ink, 7, 12, 17, 4);
                break;
            case "delete":
                g.DrawLine(ink, 3, 5, 17, 5); g.DrawRectangle(ink, 5, 6, 10, 11);
                g.DrawLine(ink, 8, 9, 8, 14); g.DrawLine(ink, 12, 9, 12, 14);
                break;
            case "print":
                g.DrawRectangle(ink, 3, 7, 14, 8); g.DrawRectangle(ink, 6, 2, 8, 5);
                g.FillRectangle(fill, 6, 11, 8, 7); g.DrawRectangle(ink, 6, 11, 8, 7);
                break;
            case "redo":
                g.DrawArc(ink, 3, 3, 14, 14, 20, 285); g.DrawLines(ink, [new(12, 2), new(17, 5), new(16, 10)]);
                break;
            case "cursor":
                g.DrawPolygon(ink, [new(4, 2), new(5, 16), new(9, 11), new(14, 10)]);
                break;
            case "3d":
                g.DrawPolygon(ink, [new(3, 7), new(10, 3), new(17, 7), new(17, 14), new(10, 18), new(3, 14)]);
                g.DrawLine(ink, 10, 11, 10, 18); g.DrawLines(ink, [new(3, 7), new(10, 11), new(17, 7)]);
                break;
            case "schematic":
            case "sync":
                g.DrawLines(ink, [new(3, 15), new(3, 6), new(10, 6), new(10, 13), new(16, 13)]);
                g.FillEllipse(fill, 0, 12, 6, 6); g.FillEllipse(fill, 7, 3, 6, 6);
                if (key == "sync") g.DrawLines(ink, [new(13, 9), new(17, 13), new(13, 17)]);
                else g.DrawEllipse(ink, 14, 11, 4, 4);
                break;
            case "project":
                Point[] folder = [new(2, 16), new(2, 5), new(8, 5), new(10, 7), new(18, 7), new(17, 16)];
                g.FillPolygon(fill, folder); g.DrawPolygon(ink, folder);
                g.DrawLine(ink, 5, 11, 14, 11);
                break;
            case "calculator":
                g.DrawRectangle(ink, 4, 2, 12, 16); g.FillRectangle(fill, 6, 4, 8, 4);
                foreach (var y in new[] { 10, 14 })
                    foreach (var x in new[] { 6, 10, 13 }) g.DrawLine(ink, x, y, x + 1, y);
                break;
            case "annotate":
            case "console":
                g.FillRectangle(fill, 2, 4, 16, 12); g.DrawRectangle(ink, 2, 4, 16, 12);
                g.DrawLines(ink, [new(5, 7), new(8, 10), new(5, 13)]);
                g.DrawLine(ink, 10, 13, 15, 13);
                if (key == "annotate") g.DrawLine(ink, 10, 8, 15, 8);
                break;
            case "plugin":
                g.DrawRectangle(ink, 5, 6, 10, 8); g.FillRectangle(fill, 5, 6, 10, 8);
                g.DrawLine(ink, 8, 2, 8, 6); g.DrawLine(ink, 12, 2, 12, 6);
                g.DrawLine(ink, 10, 14, 10, 18);
                break;
            case "line": g.DrawLine(ink, 3, 17, 17, 3); break;
            case "arc": g.DrawArc(ink, 3, 3, 28, 28, 180, 90); break;
            case "circle": g.FillEllipse(fill, 3, 3, 14, 14); g.DrawEllipse(ink, 3, 3, 14, 14); break;
            case "polygon": case "zone": case "rule":
                Point[] corners = [new(3, 4), new(16, 3), new(13, 10), new(17, 16), new(4, 17)];
                if (key != "polygon") g.FillPolygon(fill, corners);
                g.DrawPolygon(ink, corners);
                if (key == "rule") for (int x = 6; x <= 12; x += 3) g.DrawLine(ink, x, 15, x + 3, 5);
                break;
            case "curve": g.DrawBezier(ink, new Point(2, 16), new Point(9, 16), new Point(9, 4), new Point(18, 4)); break;
            case "text": g.DrawLine(ink, 4, 4, 16, 4); g.DrawLine(ink, 10, 4, 10, 17); break;
            case "origin": case "dimension":
                g.DrawLine(ink, 3, 10, 17, 10); g.DrawLine(ink, 10, 3, 10, 17); g.DrawEllipse(ink, 7, 7, 6, 6); break;
            case "barcode":
                for (int x = 3; x <= 17; x += 3) g.DrawLine(ink, x, 3, x, 17);
                break;
            default:
                g.FillRectangle(fill, 3, 4, 14, 12); g.DrawRectangle(ink, 3, 4, 14, 12);
                if (key is "table" or "footprint" or "textBox" or "image")
                {
                    g.DrawLine(ink, 3, 8, 17, 8); g.DrawLine(ink, 3, 12, 17, 12);
                    if (key is "table" or "footprint") g.DrawLine(ink, 10, 4, 10, 16);
                }
                break;
        }
        return bitmap;
    }
}
