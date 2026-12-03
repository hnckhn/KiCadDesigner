using System.Drawing.Drawing2D;
using KiCadDesigner.PCB;

namespace KiCadDesigner.Controls;

internal sealed class PcbRoutingToolbar : ToolStrip
{
    private readonly PcbCanvas _canvas;
    private readonly Action _chooseFootprint;
    private readonly Action _showLibrary;
    private readonly ToolStripDropDownButton _layer;
    private readonly ToolStripButton _liveDrc;
    private readonly CheckBox _removeRouteLoops;
    private readonly ToolStripDropDownButton _track;
    private readonly ToolStripDropDownButton _pad;
    private readonly ToolStripDropDownButton _via;
    private readonly ToolStripDropDownButton _footprint;

    private static readonly (RouteCorner Mode, string Name)[] Corners =
    [
        (RouteCorner.Straight45, "45° 직선"), (RouteCorner.Rounded45, "45° 둥글게"),
        (RouteCorner.Straight90, "90° 직각"), (RouteCorner.Rounded90, "90° 둥글게"),
        (RouteCorner.Free, "자유 각도")
    ];
    private static readonly (string Kind, string Name)[] ViaKinds =
        [("", "관통"), ("blind", "블라인드 / 매립"), ("micro", "마이크로")];
    private static readonly (PadType Type, string Name)[] PadTypes =
        [(PadType.SMD, "표면 실장"), (PadType.Thru, "도금 관통"), (PadType.NPTH, "비도금 홀")];
    private static readonly (PadShape Shape, string Name)[] PadShapes =
        [(PadShape.Rect, "사각"), (PadShape.Round, "원형"), (PadShape.Oval, "타원"),
         (PadShape.RoundedRect, "둥근 사각"), (PadShape.Custom, "사용자 정의")];

    internal PcbRoutingToolbar(PcbCanvas canvas, Action chooseFootprint, Action showLibrary)
    {
        _canvas = canvas;
        _chooseFootprint = chooseFootprint;
        _showLibrary = showLibrary;
        Dock = DockStyle.Top;
        GripStyle = ToolStripGripStyle.Hidden;
        LayoutStyle = ToolStripLayoutStyle.HorizontalStackWithOverflow;
        BackColor = Theme.BgSecondary;
        AutoSize = true;
        AccessibleName = "PCB 배선 및 부품 설정";
        _layer = Button("레이어", "layer", LayerMenu);
        var drcIcon = PcbCanvas.RouteIcon("done");
        _liveDrc = new ToolStripButton("실시간 DRC", drcIcon)
        {
            CheckOnClick = true, Checked = canvas.RealTimeRouteDrc, ForeColor = Theme.TextPrimary,
            AccessibleName = "실시간 DRC", Overflow = ToolStripItemOverflow.Never
        };
        _liveDrc.Disposed += (_, _) => drcIcon.Dispose();
        _liveDrc.Click += (_, _) => { canvas.SetRealTimeRouteDrc(_liveDrc.Checked); canvas.Focus(); };
        Items.Add(_liveDrc);
        _removeRouteLoops = new CheckBox
        {
            Text = "중복 배선 제거", AutoSize = true, Checked = canvas.RemoveRouteLoops,
            ForeColor = Theme.TextPrimary, BackColor = Color.Transparent
        };
        _removeRouteLoops.Click += (_, _) => { canvas.SetRemoveRouteLoops(_removeRouteLoops.Checked); canvas.Focus(); };
        Items.Add(new ToolStripControlHost(_removeRouteLoops)
        {
            AccessibleName = "중복 배선 제거", Overflow = ToolStripItemOverflow.Never,
            ToolTipText = "새 배선을 확정할 때 같은 넷의 기존 우회 배선을 제거합니다."
        });
        _track = Button("배선", "line", TrackMenu);
        _pad = Button("패드", "circle", PadMenu);
        _via = Button("비아", "via", ViaMenu);
        _footprint = Button("풋프린트 관리자", "footprint", FootprintMenu);
        SizeItems();
        DpiChangedAfterParent += (_, _) => SizeItems();
        canvas.SelectionChanged += RefreshLabels;
        canvas.RouteLayerChanged += LayerChanged;
        canvas.StatusChanged += StatusChanged;
        canvas.BoardOpened += RefreshLabels;
        canvas.RoutingToolbarChanged += RefreshLabels;
        RefreshLabels(this, EventArgs.Empty);
    }

    private void SizeItems()
    {
        int Scale(int pixels) => (int)Math.Round(pixels * DeviceDpi / 96f);
        SuspendLayout();
        try
        {
            foreach (ToolStripItem item in Items)
                item.Padding = new Padding(Scale(3), Scale(5), Scale(3), Scale(5));
            Padding = new Padding(Scale(3), Scale(2), Scale(3), Scale(2));
            MinimumSize = new Size(0, Math.Max(Scale(36), Font.Height + Scale(16)));
        }
        finally { ResumeLayout(true); }
    }

    private ToolStripDropDownButton Button(string label, string icon, Action<ToolStripItemCollection> build)
    {
        var image = PcbCanvas.PlacementIcon(icon);
        var button = new ToolStripDropDownButton(label, image) { ForeColor = Theme.TextPrimary, AccessibleName = label };
        button.DropDownItems.Add(new ToolStripMenuItem { Enabled = false });
        button.DropDownOpening += (_, _) =>
        {
            while (button.DropDownItems.Count != 0)
            {
                var item = button.DropDownItems[0];
                button.DropDownItems.RemoveAt(0);
                item.Dispose();
            }
            build(button.DropDownItems);
        };
        button.Disposed += (_, _) => image.Dispose();
        Items.Add(button);
        return button;
    }

    private void LayerChanged(object? sender, PcbLayer layer) => RefreshLabels(sender, EventArgs.Empty);
    private void StatusChanged(object? sender, string status) => RefreshLabels(sender, EventArgs.Empty);

    private void RefreshLabels(object? sender, EventArgs args)
    {
        var layer = _canvas.ActiveLayer;
        string destination = _canvas.PendingRoutingLayer is { } next ? $" → {PcbLayerInfo.Name(next)}" : "";
        SetLabel(_layer, $"{PcbLayerInfo.Name(layer)}{destination}");
        _liveDrc.Checked = _canvas.RealTimeRouteDrc;
        _removeRouteLoops.Checked = _canvas.RemoveRouteLoops;
        SetLabel(_liveDrc, _liveDrc.Checked ? "DRC 켜짐" : "DRC 꺼짐");
        _liveDrc.ToolTipText = _liveDrc.Checked
            ? "실시간 DRC 켜짐 · 클릭하면 배선 및 비아 간격 검사 해제"
            : "실시간 DRC 꺼짐 · 클릭하면 배선 및 비아 간격 검사 적용";
        SetLabel(_track, $"배선 {_canvas.TrackWidth:0.0000} mm · {Corners.Single(row => row.Mode == _canvas.RoutingCorner).Name}");
        var via = _canvas.ToolbarViaSize;
        SetLabel(_via, $"비아 {ViaKinds.Single(row => row.Kind == _canvas.RoutingViaKind).Name} · Ø{via.Size:0.####} / {via.Drill:0.####} mm");
        SetLabel(_pad, _canvas.ToolbarPad is { } pad ? $"패드 {pad.Number} · {PadShapes.Single(row => row.Shape == pad.Shape).Name}" : "패드 선택 없음");
        SetLabel(_footprint, _canvas.ToolbarFootprint is { } footprint ? $"풋프린트 {footprint.Reference}" : "풋프린트 관리자");
    }

    private static void SetLabel(ToolStripItem item, string text)
    {
        if (item.Text != text) item.Text = text;
    }

    private ToolStripMenuItem MenuItem(ToolStripItemCollection items, string label, Image? icon, Action? action,
        bool selected = false, bool enabled = true)
    {
        var entry = new ToolStripMenuItem(label, icon) { Checked = selected, Enabled = enabled, ImageScaling = ToolStripItemImageScaling.None };
        if (icon != null) entry.Disposed += (_, _) => icon.Dispose();
        if (action != null) entry.Click += (_, _) => action();
        items.Add(entry);
        return entry;
    }

    private ToolStripItemCollection Group(ToolStripItemCollection items, string title) =>
        MenuItem(items, title, null, null).DropDownItems;

    private void LayerMenu(ToolStripItemCollection items)
    {
        void AddLayer(ToolStripItemCollection target, PcbLayer layer)
        {
            string name = PcbLayerInfo.Name(layer);
            string description = LayerDescription(layer);
            string alias = _canvas.Board.UserLayerNames.GetValueOrDefault(layer) ?? "";
            string label = $"{name}  ·  {(alias.Length > 0 ? alias + " · " : "")}{description}";
            var color = _canvas.LayerAppearance.BaseColor(layer);
            MenuItem(target, label, Preview(g =>
            {
                using var ink = new SolidBrush(color);
                g.FillRectangle(ink, 5, 3, 30, 14);
                g.DrawRectangle(Pens.Gray, 5, 3, 30, 14);
            }), () => _canvas.ChooseToolbarLayer(layer),
                _canvas.ActiveLayer == layer || _canvas.PendingRoutingLayer == layer,
                _canvas.CanChooseToolbarLayer(layer)).ToolTipText = _canvas.IsLayerVisible(layer) ? "표시 중" : "숨김";
        }

        foreach (var layer in _canvas.Board.CopperStack()) AddLayer(items, layer);
        items.Add(new ToolStripSeparator());
        var pair = _canvas.CurrentRoutingLayerPair;
        MenuItem(items, $"레이어 쌍 설정…  {PcbLayerInfo.Name(pair.First)} / {PcbLayerInfo.Name(pair.Second)}",
            PcbCanvas.PlacementIcon("layer"), _canvas.EditRouteLayerPair);
        MenuItem(items, "레이어 쌍 프리셋 순환  (Ctrl+Shift+V)",
            PcbCanvas.PlacementIcon("redo"), _canvas.CycleRouteLayerPairPreset);
        var technical = Group(items, "실크 · 마스크 · 기타 레이어");
        foreach (var layer in Enum.GetValues<PcbLayer>().Distinct().Where(layer => !PcbLayerInfo.IsCopper(layer)))
            AddLayer(technical, layer);
    }

    private void TrackMenu(ToolStripItemCollection items)
    {
        var widths = Group(items, "배선 폭");
        MenuItem(widths, "넷 클래스 / 기존 배선 폭", Stroke(_canvas.TrackWidth), () => _canvas.ToolbarChangeWidth(null),
            _canvas.UseNetTrackWidth);
        var presets = PcbBoardSettings.PresetTrackWidths(_canvas.Board);
        if (presets.Length == 0) presets = [.15f, .2f, .25f, .3f, .5f, .75f, 1f];
        foreach (float width in presets)
            MenuItem(widths, $"{width:0.####} mm ({width / .0254f:0.00} mils)", Stroke(width),
                () => _canvas.ToolbarChangeWidth(width), !_canvas.UseNetTrackWidth && Math.Abs(_canvas.TrackWidth - width) < .00005f,
                enabled: _canvas.CanRouteTrackWidth(width));
        MenuItem(widths, "배선 폭 프리셋 관리…", PcbCanvas.PlacementIcon("settings"), _canvas.ChooseTrackWidths);
        MenuItem(widths, "치수 직접 입력…", PcbCanvas.PlacementIcon("settings"), _canvas.RouteSizes);
        var corners = Group(items, "배선 모서리 형태");
        foreach (var corner in Corners)
            MenuItem(corners, corner.Name, CornerPreview(corner.Mode), () => _canvas.ToolbarChangeCorner(corner.Mode),
                _canvas.RoutingCorner == corner.Mode);
    }

    private void ViaMenu(ToolStripItemCollection items)
    {
        var kinds = Group(items, "비아 종류");
        var current = _canvas.ToolbarViaSize;
        foreach (var via in ViaKinds)
            MenuItem(kinds, via.Name, ViaPreview(current.Size, current.Drill, via.Kind),
                () => _canvas.ToolbarChangeViaKind(via.Kind), _canvas.RoutingViaKind == via.Kind);
        var sizes = Group(items, "비아 직경 / 드릴");
        MenuItem(sizes, "넷 클래스 비아 크기", ViaPreview(current.Size, current.Drill, _canvas.RoutingViaKind),
            () => _canvas.ToolbarChangeViaSize(null), _canvas.SelectedRoutingViaSize == null);
        foreach (var preset in PcbBoardSettings.PresetVias(_canvas.Board))
            MenuItem(sizes, $"Ø {preset.Size:0.###} / {preset.Drill:0.###} mm", ViaPreview(preset.Size, preset.Drill, _canvas.RoutingViaKind),
                () => _canvas.ToolbarChangeViaSize(preset), _canvas.SelectedRoutingViaSize == preset,
                enabled: _canvas.CanRouteViaSize(preset));
        MenuItem(items, "비아 프리셋 관리…  (Shift+V)", PcbCanvas.PlacementIcon("settings"), _canvas.ChooseViaSizes);
    }

    private void PadMenu(ToolStripItemCollection items)
    {
        var pad = _canvas.ToolbarPad;
        var types = Group(items, "패드 종류");
        foreach (var entry in PadTypes)
            MenuItem(types, entry.Name, PadPreview(pad?.Shape ?? PadShape.Round, entry.Type),
                () => _canvas.ToolbarEditPad(type: entry.Type), pad?.Type == entry.Type, pad != null);
        var shapes = Group(items, "패드 형태");
        foreach (var entry in PadShapes)
            MenuItem(shapes, entry.Name, PadPreview(entry.Shape, pad?.Type ?? PadType.SMD),
                () => _canvas.ToolbarEditPad(shape: entry.Shape), pad?.Shape == entry.Shape,
                pad != null && (entry.Shape != PadShape.Custom || pad.Shape == PadShape.Custom));
        MenuItem(items, "패드 속성…", PcbCanvas.PlacementIcon("settings"), () => _canvas.ToolbarEditPad(), enabled: pad != null);
    }

    private void FootprintMenu(ToolStripItemCollection items)
    {
        MenuItem(items, "풋프린트 선택 및 배치…", PcbCanvas.PlacementIcon("footprint"), _chooseFootprint);
        MenuItem(items, "라이브러리 관리자 열기", PcbCanvas.PlacementIcon("file"), _showLibrary);
        MenuItem(items, "선택 풋프린트 속성…", PcbCanvas.PlacementIcon("settings"), _canvas.ToolbarEditFootprint,
            enabled: _canvas.ToolbarFootprint != null);
    }

    private static Bitmap Preview(Action<Graphics> paint)
    {
        var image = new Bitmap(40, 20);
        using var graphics = Graphics.FromImage(image);
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        paint(graphics);
        return image;
    }

    private static Bitmap Stroke(float width) => Preview(g =>
    {
        using var pen = new Pen(Color.DeepSkyBlue, Math.Clamp(width * 11, 1.3f, 14)) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        g.DrawLine(pen, 6, 10, 34, 10);
    });

    private static Bitmap CornerPreview(RouteCorner corner) => Preview(g =>
    {
        using var pen = new Pen(Color.DeepSkyBlue, 2);
        switch (corner)
        {
            case RouteCorner.Straight45: g.DrawLines(pen, [new(4, 16), new(17, 16), new(28, 5), new(36, 5)]); break;
            case RouteCorner.Rounded45: g.DrawBezier(pen, new Point(4, 16), new Point(21, 16), new Point(24, 5), new Point(36, 5)); break;
            case RouteCorner.Straight90: g.DrawLines(pen, [new(4, 16), new(23, 16), new(23, 4), new(36, 4)]); break;
            case RouteCorner.Rounded90: g.DrawLine(pen, 4, 16, 17, 16); g.DrawArc(pen, 11, 4, 12, 12, 0, 90); g.DrawLine(pen, 23, 4, 36, 4); break;
            default: g.DrawLine(pen, 4, 16, 36, 4); break;
        }
    });

    private static Bitmap ViaPreview(float size, float drill, string kind) => Preview(g =>
    {
        using var copper = new SolidBrush(kind == "micro" ? Color.SkyBlue : kind == "blind" ? Color.IndianRed : Color.Goldenrod);
        using var hole = new SolidBrush(Color.FromArgb(31, 40, 49));
        float diameter = kind == "micro" ? 13 : 17;
        float bore = diameter * Math.Clamp(drill / Math.Max(size, .001f), .08f, .95f);
        g.FillEllipse(copper, 20 - diameter / 2, 10 - diameter / 2, diameter, diameter);
        g.FillEllipse(hole, 20 - bore / 2, 10 - bore / 2, bore, bore);
    });

    private static Bitmap PadPreview(PadShape shape, PadType type) => Preview(g =>
    {
        var pad = new PcbPad { Shape = shape, RoundRectRatio = .35f };
        var box = shape == PadShape.Round ? new RectangleF(12, 2, 16, 16) : new RectangleF(7, 3, 26, 14);
        using var path = pad.CreateOutline(box);
        using var copper = new SolidBrush(type == PadType.NPTH ? Color.SlateGray : Color.Goldenrod);
        g.FillPath(copper, path);
        if (type != PadType.SMD) g.FillEllipse(Brushes.Black, 16, 6, 8, 8);
    });

    private static string LayerDescription(PcbLayer layer) => layer switch
    {
        PcbLayer.FCu => "앞면 구리", PcbLayer.BCu => "뒷면 구리",
        PcbLayer.FSilkS => "앞면 실크", PcbLayer.BSilkS => "뒷면 실크",
        PcbLayer.FMask => "앞면 솔더 마스크", PcbLayer.BMask => "뒷면 솔더 마스크",
        PcbLayer.FPaste => "앞면 솔더 페이스트", PcbLayer.BPaste => "뒷면 솔더 페이스트",
        PcbLayer.EdgeCuts => "기판 외곽선", PcbLayer.FFab or PcbLayer.BFab => "제작 도면",
        PcbLayer.FCrtYd or PcbLayer.BCrtYd => "부품 배치 경계",
        _ when PcbLayerInfo.IsCopper(layer) => "내부 구리",
        _ => "기술 / 사용자 레이어"
    };

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _canvas.SelectionChanged -= RefreshLabels;
            _canvas.RouteLayerChanged -= LayerChanged;
            _canvas.StatusChanged -= StatusChanged;
            _canvas.BoardOpened -= RefreshLabels;
            _canvas.RoutingToolbarChanged -= RefreshLabels;
        }
        base.Dispose(disposing);
    }
}
