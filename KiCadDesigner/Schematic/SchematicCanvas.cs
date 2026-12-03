using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using KiCadDesigner.Schematic;
using KiCadDesigner.PCB;

namespace KiCadDesigner.Controls
{
    public enum SchTool
    {
        Select, Wire, Bus, Label, GlobalLabel, PowerSymbol,
        Component, Junction, NoConnect, HierarchicalLabel, BusEntry, Text, GraphicLine, GraphicRectangle, Delete,
        GraphicCircle, GraphicArc, GraphicBezier
    }

    public partial class SchematicCanvas : BufferedCanvasControl
    {
        // ── 데이터
        public SchSheet Sheet { get; private set; } = new();
        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        internal Func<SchComponent, string, PcbFootprint?>? LookupSymbolFootprint { get; set; }
        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        internal Action<SchComponent, bool>? EditSymbolGraphics { get; set; }

        // ── 뷰 변환
        private SchViewTransform _vt = new() { Scale = 6f, OffsetX = 40f, OffsetY = 40f };

        // ── 도구
        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public SchTool CurrentTool
        {
            get => _tool;
            set
            {
                if (_tool == value) return;
                _tool = value;
                ToolChanged?.Invoke(this, EventArgs.Empty);
            }
        }
        private SchTool _tool = SchTool.Select;
        internal event EventHandler? ToolChanged;

        // ── 그리드 (KiCad 기본 50mil = 1.27mm)
        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public float GridMm  { get; set; } = 1.27f;
        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public bool  ShowGrid { get; set; } = true;
        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public float SnapMm { get; set; } = 1.27f;
        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public bool SnapEnabled { get; set; } = true;

        internal CanvasGrid GridSettings => new(GridMm, SnapMm, ShowGrid, SnapEnabled);
        internal void ApplyGrid(CanvasGrid grid)
        {
            (GridMm, SnapMm, ShowGrid, SnapEnabled) = (grid.Grid, grid.Snap, grid.Visible, grid.SnapEnabled);
            Invalidate();
        }

        // ── 와이어 드로잉 상태
        private bool     _drawing;
        private readonly List<SchPoint> _graphicPoints = new();
        private SchPoint _drawStart;
        private SchPoint _drawCursor;

        // ── 선택
        private readonly CanvasSelection _roi = new();
        private bool _fitOnResize;
        private ConnectedSymbolDrag? _symbolDrag;
        private const string WireClipboardFormat = "GreenEnco.SchematicWires.v1";
        private sealed record ClipboardWire(float X1, float Y1, float X2, float Y2, bool Bus, bool Entry,
            float Width, StrokeType Style, int? Color);
        private ClipboardWire[]? _pasteWires;
        private SchPoint _pasteOffset;
        private SchPoint? _snapMarker;

        private Point _moveStart;
        private bool _keyboardDrag;
        private ConnectedLabelDrag? _globalLabelDrag;
        private SchLabel? _movingLabel;
        private SchPoint _labelOrigin;
        private SchDrawing? _movingDrawing;
        private SchPoint[]? _drawingOrigins;
        private float _pendingAngle;
        private bool _verticalFirst;
        private ConnectedWireDrag? _wireDrag;
        private ConnectedSelectionDrag? _selectionDrag;
        private SchField? _referenceDrag;
        private SchPoint? _referenceBefore;
        private SchPoint _referenceOrigin;

        private bool IsMoving => _selectionDrag != null || _globalLabelDrag != null || _wireDrag != null || _symbolDrag != null || _movingLabel != null || _movingDrawing != null || _referenceDrag != null;

        private readonly List<SchItem> _selected = new();

        // ── 팬
        private bool   _panning;
        private PointF _panStart;
        private float  _panOX, _panOY;

        // ── 컴포넌트 배치 상태
        private SchSymbolDef? _pendingSymbol;
        private string? _placementFootprint;
        private IReadOnlyList<SchSymbolDef>? _placementUnits;
        private int _placementUnitIndex;
        private string? _placementReference;
        private bool _repeatPlacement;
        private SchPoint      _pendingPos;

        // ── 이벤트
        private readonly HashSet<SchFilter> _hiddenItems = new();
        private readonly HashSet<SchFilter> _lockedItems = new();
        internal event EventHandler? SelectionChanged;
        internal SchComponent? SelectedSymbol => _selected.Count == 1 ? _selected[0] as SchComponent : null;

        internal void NotifySymbolsChanged()
        {
            RecordEdit();
            Invalidate();
        }

        internal void SetFilter(SchFilter filter, bool visibility, bool enabled)
        {
            var collection = visibility ? _hiddenItems : _lockedItems;
            if (enabled) collection.Remove(filter); else collection.Add(filter);
            foreach (var item in _selected.Where(item => !CanSelectItem(item)).ToArray())
            {
                item.Selected = false;
                _selected.Remove(item);
            }
            SelectionChanged?.Invoke(this, EventArgs.Empty);
            Invalidate();
        }

        private static SchFilter Category(SchItem item) => item switch
        {
            SchComponent => SchFilter.Symbols,
            SchWire wire => wire.IsBus || wire.IsBusEntry ? SchFilter.Buses : SchFilter.Wires,
            SchLabel => SchFilter.Labels,
            SchDrawing drawing => drawing.Text == null ? SchFilter.Graphics : SchFilter.Text,
            _ => SchFilter.Other
        };
        private bool CanSelectItem(SchItem item) =>
            !_hiddenItems.Contains(Category(item)) && !_lockedItems.Contains(Category(item));

        public event EventHandler<SchPoint>? CursorMoved;
        public event EventHandler<string>?   StatusChanged;
        public event EventHandler?           SchematicChanged;

        // ── 페이지 크기 (mm, A4 가로)
        private float PageW => Sheet.PageSize.Width;
        private float PageH => Sheet.PageSize.Height;

        public SchematicCanvas()
        {
            SetStyle(ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint |
                     ControlStyles.AllPaintingInWmPaint, true);
            BackColor   = Color.FromArgb(252, 252, 240);
            MinimumSize = new Size(400, 300);

            MouseWheel       += OnMouseWheel;
            MouseDown        += OnMouseDown;
            MouseMove        += OnMouseMove;
            MouseUp          += OnMouseUp;
            KeyDown          += OnKeyDown;
            MouseDoubleClick += OnMouseDoubleClick;
        }

        // ════════════════════════════════════════════════
        // Public API
        // ════════════════════════════════════════════════
        public void NewSheet()
        {
            SetSheet(new SchSheet());
        }

        public void SetSheet(SchSheet sheet)
        {
            ResetEditing();
            Sheet = sheet;
            DocumentHistory.For(Sheet);
            ZoomFit();
        }

        public bool LoadFile(string path)
        {
            try
            {
                var loaded = SchFileIo.Load(path);
                SetSheet(loaded);
                return true;
            }
            catch { return false; }
        }

        public bool SaveFile(string path)
        {
            try { SchFileIo.Save(Sheet, path); return true; }
            catch { return false; }
        }

        public void StartPlaceSymbol(SchSymbolDef def, bool power = false, string? footprint = null, IReadOnlyList<SchSymbolDef>? units = null, bool repeat = true)
        {
            SetTool(power ? SchTool.PowerSymbol : SchTool.Component);
            _placementFootprint = footprint;
            _placementUnits = units is { Count: > 1 } ? units : null;
            _placementUnitIndex = 0;
            _placementReference = null;
            _repeatPlacement = repeat;
            _pendingSymbol = _placementUnits?[0] ?? def;
            _pendingAngle = 0;
            StatusChanged?.Invoke(this, $"배치: {def.Name}  |  클릭=배치, Esc=취소");
        }

        public void ZoomFit()
        {
            _fitOnResize = true;
            var boxes = Sheet.AllItems().Select(i => i.Bounds).ToArray();
            var bounds = boxes.Length == 0 ? new RectangleF(0, 0, PageW, PageH) : boxes.Aggregate(RectangleF.Union);
            (_vt.Scale, _vt.OffsetX, _vt.OffsetY) = CanvasSelection.Fit(ClientSize, bounds);
            Invalidate();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (_fitOnResize) ZoomFit();
        }

        public void DeleteSelected()
        {
            if (_selected.Count == 0) return;

            CancelSelectionBox();
            CancelMove();
            foreach (var item in _selected)
            {
                item.Selected = false;
                Sheet.Remove(item);
            }
            _selected.Clear();
            SelectionChanged?.Invoke(this, EventArgs.Empty);
            RecordEdit();
            Invalidate();
        }

        public void Undo() => ReplayMove(undo: true);
        public void Redo() => ReplayMove(undo: false);

        private void ReplayMove(bool undo)
        {
            CancelMove();
            CancelSelectionBox();
            _pasteWires = null;
            _pastedItems = null;
            _snapMarker = null;
            _drawing = false;
            ClearSelection();
            if (!DocumentHistory.For(Sheet).Restore(undo)) { Invalidate(); return; }
            SchematicChanged?.Invoke(this, EventArgs.Empty);
            Invalidate();
        }

        internal void RecordBackAnnotation() => RecordEdit();

        private void RecordEdit()
        {
            if (DocumentHistory.For(Sheet).Record()) SchematicChanged?.Invoke(this, EventArgs.Empty);
            Invalidate();
        }

        private void ResetEditing()
        {
            SetTool(SchTool.Select);
            ClearSelection();

        }

        public void SetTool(SchTool tool)
        {
            _menuZoomArea = false;
            _graphicPoints.Clear();
            CancelSelectionBox();
            CancelMove();
            _drawing = false;
            _pendingSymbol = null;
            _pasteWires = null;
            _pastedItems = null;
            _snapMarker = null;
            CurrentTool = tool;
            Invalidate();
        }

        public int ItemCount => new List<SchItem>(Sheet.AllItems()).Count;

        private readonly CanvasFrame<(float Scale, float X, float Y)> _sheetFrame = new();
        protected override bool IsCanvasNavigating => _sheetFrame.IsNavigating;
        private bool _invalidatingToolOverlay;
        private List<(SchPoint At, bool IsBus)>? _openWireEnds;

        protected override void OnInvalidated(InvalidateEventArgs e)
        {
            if (!_invalidatingToolOverlay)
            {
                _sheetFrame.Invalidate();
                _openWireEnds = null;
            }
            base.OnInvalidated(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) _sheetFrame.Dispose();
            base.Dispose(disposing);
        }

        protected override void OnPaintBackground(PaintEventArgs pevent) { }

        private void InvalidateToolOverlay()
        {
            _invalidatingToolOverlay = true;
            try { Invalidate(); }
            finally { _invalidatingToolOverlay = false; }
        }

        // ════════════════════════════════════════════════
        // Paint
        // ════════════════════════════════════════════════
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode     = DesignerSettings.Smoothing;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

            if (Width <= 0 || Height <= 0) return;
            var camera = (_vt.Scale, _vt.OffsetX, _vt.OffsetY);
            _sheetFrame.Draw(g, ClientSize, camera, camera, (target, size, margin, resolution) =>
            {
                _vt.Scale = camera.Scale * resolution;
                _vt.OffsetX = camera.OffsetX * resolution + margin.X;
                _vt.OffsetY = camera.OffsetY * resolution + margin.Y;
                try { RenderSheetScene(target, size); }
                finally { (_vt.Scale, _vt.OffsetX, _vt.OffsetY) = camera; }
            }, this, CanvasColors.Get("Schematic", Theme.BgCanvas));
            if (_sheetFrame.IsNavigating) return;
            if (DrawingGpuOverlay)
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;

            // 와이어 미리보기
            if (_drawing && (CurrentTool == SchTool.Wire || CurrentTool == SchTool.Bus))
                DrawWirePreview(g);

            // 컴포넌트 배치 미리보기
            if (_drawing && CurrentTool is SchTool.BusEntry or SchTool.GraphicLine or SchTool.GraphicRectangle)
            {
                using var pen = new Pen(Theme.AccentPrimary, 1.5f) { DashStyle = DashStyle.Dash };
                var from = _vt.ToScreen(_drawStart);
                var to = _vt.ToScreen(_drawCursor);
                if (CurrentTool == SchTool.GraphicRectangle)
                {
                    var bounds = CanvasSelection.Area(from, to);
                    g.DrawRectangle(pen, bounds.X, bounds.Y, bounds.Width, bounds.Height);
                }
                else g.DrawLine(pen, from, to);
            }
            if (_drawing && _graphicPoints.Count > 0 && GraphicTool(CurrentTool) is { } shape)
            {
                using var pen = new Pen(Theme.AccentPrimary, 1.5f) { DashStyle = DashStyle.Dash };
                var points = SchDrawing.Outline(shape.Kind, [.. _graphicPoints, _drawCursor]);
                g.DrawLines(pen, points.Select(_vt.ToScreen).ToArray());
            }
            if ((CurrentTool is SchTool.Component or SchTool.PowerSymbol) && _pendingSymbol != null)
                DrawComponentPreview(g);

            DrawWireVertices(g);
            if (_pasteWires != null)
                foreach (var segment in PastedSegments()) segment.Draw(g, _vt);
            DrawSelectionPaste(g);
            DrawCrossProbe(g);
            if (_snapMarker is { } marker) DrawVertex(g, marker, Theme.AccentPrimary, 13);

            DrawTitleBlock(g);
            DrawCoordOverlay(g);
            _roi.Draw(g);
        }

        private void RenderSheetScene(Graphics g, Size renderSize)
        {
            g.Clear(CanvasColors.Get("Schematic", Theme.BgCanvas));
            var pageRect = _vt.RectToScreen(new RectangleF(0, 0, PageW, PageH));
            using var paper = new SolidBrush(CanvasColors.Get("Schematic", CanvasColors.Paper));
            g.FillRectangle(paper, pageRect);
            g.DrawRectangle(Pens.LightGray, pageRect.X, pageRect.Y, pageRect.Width, pageRect.Height);
            if (ShowGrid && _vt.Scale > 2f) DrawGrid(g, renderSize);

            _vt.ShowFields = !_hiddenItems.Contains(SchFilter.Fields);
            _vt.ShowPins = !_hiddenItems.Contains(SchFilter.Pins);
            _vt.HighlightedSymbols = _crossItems;
            var a = _vt.ToWorld(new PointF(-20, -20));
            var b = _vt.ToWorld(new PointF(renderSize.Width + 20, renderSize.Height + 20));
            bool focusing = _selected.Count + _crossItems.Count + _crossPins.Count > 0 || _vt.SelectedField != null;
            var focused = focusing ? new List<SchItem>() : null;
            foreach (var item in Sheet.AllItems())
            {
                if (_hiddenItems.Contains(Category(item))) continue;
                if (item is SchWire wire)
                {
                    var bounds = wire.Bounds;
                    if (wire.Stroke.Width > 0) bounds.Inflate(wire.Stroke.Width / 2, wire.Stroke.Width / 2);
                    if (bounds.Right < a.X || bounds.Left > b.X || bounds.Bottom < a.Y || bounds.Top > b.Y) continue;
                }
                if (focused != null && (item.Selected || _crossItems.Contains(item) ||
                    item is SchComponent symbol && (_vt.SelectedField is { } field && symbol.Fields.Values.Any(value => ReferenceEquals(value, field)) ||
                        _crossPins.Count != 0 && symbol.PinPositions().Any(_crossPins.Contains))))
                    focused.Add(item);
                else item.Draw(g, _vt);
            }
            if (focused != null)
            {
                using var shade = new SolidBrush(Color.FromArgb(42, Color.Black));
                g.FillRectangle(shade, new Rectangle(Point.Empty, renderSize));
            }
            _selectionDrag?.Draw(g, _vt);
            _wireDrag?.Draw(g, _vt);
            _globalLabelDrag?.Draw(g, _vt);
            _symbolDrag?.Draw(g, _vt);
            if (focused != null)
                foreach (var item in focused) item.Draw(g, _vt);
        }

        private void DrawGrid(Graphics g, Size renderSize)
        {
            float step = GridMm * _vt.Scale;
            if (step < 4f) return;
            float x0 = _vt.OffsetX % step;
            float y0 = _vt.OffsetY % step;
            using var pen = new Pen(Color.FromArgb(55, 180, 180, 160));
            for (float x = x0; x < renderSize.Width;  x += step) g.DrawLine(pen, x, 0, x, renderSize.Height);
            for (float y = y0; y < renderSize.Height; y += step)  g.DrawLine(pen, 0, y, renderSize.Width, y);
        }

        private void DrawWirePreview(Graphics g)
        {
            var p1  = _vt.ToScreen(_drawStart);
            var p2  = _vt.ToScreen(_drawCursor);
            var mid = _vt.ToScreen(WireBend(_drawCursor));

            var col = CurrentTool == SchTool.Bus
                    ? Color.FromArgb(0, 100, 220)
                    : Color.FromArgb(50, 160, 50);
            float w = CurrentTool == SchTool.Bus ? 3f : 1.5f;
            using var pen = new Pen(col, w) { DashStyle = DashStyle.Dash };
            g.DrawLine(pen, p1, mid);
            g.DrawLine(pen, mid, p2);
        }

        private void DrawComponentPreview(Graphics g)
        {
            if (_pendingSymbol == null) return;
            var sc = _vt.ToScreen(_pendingPos);

            g.TranslateTransform(sc.X, sc.Y);
            g.ScaleTransform(_vt.Scale, _vt.Scale);
            g.RotateTransform(-_pendingAngle);
            SchComponent.DrawSymbolDef(g, _pendingSymbol);
            g.ResetTransform();
        }

        private void DrawTitleBlock(Graphics g)
        {
            var br  = new RectangleF(PageW - 60f, PageH - 20f, 60f, 20f);
            var scr = _vt.RectToScreen(br);
            if (scr.Width < 20) return;

            using var pen  = new Pen(Color.Gray, 0.5f);
            g.DrawRectangle(pen, scr.X, scr.Y, scr.Width, scr.Height);

            float sz = Math.Clamp(_vt.Scale * 1.0f, 5f, 72f);
            using var font = new Font("Consolas", sz, GraphicsUnit.Pixel);
            using var tb   = new SolidBrush(Color.Gray);
            g.DrawString($"{Sheet.Title}  Rev:{Sheet.Revision}", font, tb,
                new PointF(scr.X + 2, scr.Y + 2));
            g.DrawString($"{Sheet.Date}  {Sheet.Company}", font, tb,
                new PointF(scr.X + 2, scr.Y + sz + 4));
        }

        private void DrawCoordOverlay(Graphics g)
        {
            string txt = $"Grid:{GridMm}mm  Snap:{(SnapEnabled ? $"{SnapMm}mm" : "Off")}  Zoom:{_vt.Scale * 100 / 6:F0}%  Items:{ItemCount}";
            var font = Theme.FontSmall;   // static 공유 Font — 절대 using으로 dispose 금지
            using var br = new SolidBrush(Color.FromArgb(140, 100, 100, 80));
            g.DrawString(txt, font, br, 4, Height - 18);
        }

        // ════════════════════════════════════════════════
        // Mouse & Key
        // ════════════════════════════════════════════════
        private void OnMouseWheel(object? s, MouseEventArgs e)
        {
            _fitOnResize = false;
            float factor = DesignerSettings.ZoomFactor(e.Delta);
            float scale = Math.Clamp(_vt.Scale * factor, 0.5f, 60f);
            factor = scale / _vt.Scale;
            float mx = e.X, my = e.Y;
            _vt.OffsetX = mx - (mx - _vt.OffsetX) * factor;
            _vt.OffsetY = my - (my - _vt.OffsetY) * factor;
            _vt.Scale = scale;
            _sheetFrame.Navigating(Invalidate, dragging: _panning);
            InvalidateToolOverlay();
        }

        private void OnMouseDown(object? s, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left) _sheetFrame.FinishNavigation();
            Focus();
            var worldPt = SnapToGrid(_vt.ToWorld(e.Location));

            if (_pastedItems is { } pasted && e.Button is MouseButtons.Left or MouseButtons.Right)
            {
                if (e.Button == MouseButtons.Left)
                {
                    UpdateSelectionPaste(e.Location);
                    CommitPastedItems(pasted, _pastedOffset);
                }
                else
                {
                    _pastedItems = null;
                    Invalidate();
                }
                return;
            }

            if (e.Button == MouseButtons.Middle ||
               (e.Button == MouseButtons.Right && CurrentTool == SchTool.Select))
            {
                _fitOnResize = false;
                _panning  = true;
                _panStart = e.Location;
                _panOX    = _vt.OffsetX;
                _panOY    = _vt.OffsetY;
                Capture   = true;
                return;
            }

            if (e.Button == MouseButtons.Right)
            {
                if (_pasteWires != null) { _pasteWires = null; _snapMarker = null; Invalidate(); }
                else if (_drawing) { _drawing = false; _graphicPoints.Clear(); Invalidate(); }
                else { CurrentTool = SchTool.Select; _pendingSymbol = null; Invalidate(); }
                return;
            }

            if (e.Button != MouseButtons.Left) return;
            ClearProbeDisplay();
            if (_menuZoomArea)
            {
                BeginSelectionBox(e.Location);
                return;
            }
            if (_pasteWires != null)
            {
                UpdatePastePreview(e.Location);
                var segments = PastedSegments().ToArray();
                _pasteWires = null;
                _snapMarker = null;
                ClearSelection();
                Sheet.Wires.AddRange(segments);
                foreach (var segment in segments) { segment.Selected = true; _selected.Add(segment); }
                NotifySymbolsChanged();
                return;
            }
            if (_keyboardDrag)
            {
                OnMouseUp(s, e);
                return;
            }

            if (GraphicTool(CurrentTool) is { } graphic)
            {
                PlaceGraphicPoint(worldPt, graphic.Kind, graphic.Points);
                return;
            }

            switch (CurrentTool)
            {
                case SchTool.Delete:
                    ClearSelection();
                    SelectAt(_vt.ToWorld(e.Location), toggle: false);
                    DeleteSelected();
                    Invalidate();
                    break;
                case SchTool.Select:
                    bool forceBox = (ModifierKeys & Keys.Shift) != 0;
                    bool toggle = (ModifierKeys & Keys.Control) != 0;
                    if (!forceBox && !toggle && _selected.Count <= 1)
                    {
                        var world = _vt.ToWorld(e.Location);
                        bool onSelectedGlobalLabel = _selected.OfType<SchLabel>().Any(label =>
                            label.Kind == LabelKind.Global && label.HitTest(world, 2f / _vt.Scale));
                        if (!onSelectedGlobalLabel && StartFieldDrag(e.Location)) break;
                    }
                    var hit = forceBox ? null : SelectAt(_vt.ToWorld(e.Location), toggle);
                    CaptureProbePin(hit, e.Location);
                    if (forceBox || hit == null) BeginSelectionBox(e.Location);
                    if (toggle) break;
                    if (hit is { Selected: true } && _selected.Count > 1)
                    {
                        _selectionDrag = new ConnectedSelectionDrag(Sheet, _selected);
                        _moveStart = e.Location;
                        Capture = true;
                    }
                    else if (hit is SchLabel { Selected: true } label)
                    {
                        BeginLabelDrag(label);
                        _moveStart = e.Location;
                        Capture = true;
                    }
                    else if (hit is SchDrawing { Selected: true } drawing)
                    {
                        _movingDrawing = drawing;
                        _drawingOrigins = drawing.Points.ToArray();
                        _moveStart = e.Location;
                        Capture = true;
                    }
                    else if (hit is SchWire { Selected: true } wire)
                    {
                        _wireDrag = new ConnectedWireDrag(Sheet, _selected.OfType<SchWire>()
                            .Where(item => item.IsBus == wire.IsBus && item.IsBusEntry == wire.IsBusEntry));
                        _moveStart = e.Location;
                        Capture = true;
                    }
                    else if (hit is SchComponent { Selected: true })
                    {
                        _symbolDrag = new ConnectedSymbolDrag(Sheet, _selected.OfType<SchComponent>());
                        _moveStart = e.Location;
                        Capture = true;
                    }
                    break;

                case SchTool.Wire:
                case SchTool.Bus:
                    worldPt = DrawPoint(e.Location);
                    if (!_drawing)
                    {
                        _drawing    = true;
                        _drawStart  = worldPt;
                        _drawCursor = worldPt;
                    }
                    else
                    {
                        // 직각 꺾임: 가로 → 세로
                        var mid = WireBend(worldPt);
                        CommitWire(_drawStart, mid);
                        CommitWire(mid, worldPt);
                        RecordEdit();
                        _drawStart = _drawCursor = worldPt;
                    }
                    break;

                case SchTool.Junction:
                    Sheet.Junctions.Add(new SchJunction { At = worldPt });
                    RecordEdit();
                    Invalidate();
                    break;

                case SchTool.NoConnect:
                    Sheet.NoConnects.Add(new SchNoConnect { At = worldPt });
                    RecordEdit();
                    Invalidate();
                    break;

                case SchTool.Label:
                    AskAndAddLabel(AnchorAt(e.Location, true), LabelKind.Local);
                    break;

                case SchTool.GlobalLabel:
                    AskAndAddLabel(AnchorAt(e.Location, true), LabelKind.Global);
                    break;

                case SchTool.HierarchicalLabel:
                    AskAndAddLabel(AnchorAt(e.Location, true), LabelKind.Hierarchical);
                    break;

                case SchTool.BusEntry:
                case SchTool.GraphicLine:
                case SchTool.GraphicRectangle:
                    if (!_drawing)
                    {
                        _drawStart = _drawCursor = worldPt;
                        _drawing = true;
                    }
                    else
                    {
                        _drawing = false;
                        if (_drawStart.DistanceTo(worldPt) <= 0.001f) break;
                        if (CurrentTool == SchTool.BusEntry)
                            Sheet.Wires.Add(new SchWire { Start = _drawStart, End = worldPt, IsBusEntry = true });
                        else
                        {
                            Sheet.Drawings.Add(CurrentTool == SchTool.GraphicRectangle
                                ? SchFileIo.CreateGraphicDrawing(SchGraphicKind.Rectangle, [_drawStart, worldPt])
                                : SchFileIo.CreateDrawing([_drawStart, worldPt]));
                        }
                        NotifySymbolsChanged();
                    }
                    Invalidate();
                    break;

                case SchTool.Text:
                    using (var text = new InputDialog("회로도 텍스트"))
                    {
                        if (text.ShowDialog(this) == DialogResult.OK && !string.IsNullOrWhiteSpace(text.InputText))
                        {
                            Sheet.Drawings.Add(SchFileIo.CreateDrawing([worldPt], text.InputText));
                            NotifySymbolsChanged();
                        }
                    }
                    break;

                case SchTool.PowerSymbol:
                case SchTool.Component:
                    if (_pendingSymbol != null)
                        PlaceComponent(_pendingSymbol, worldPt);
                    break;
            }
        }

        private static (SchGraphicKind Kind, int Points)? GraphicTool(SchTool tool) => tool switch
        {
            SchTool.GraphicCircle => (SchGraphicKind.Circle, 2),
            SchTool.GraphicArc => (SchGraphicKind.Arc, 3),
            SchTool.GraphicBezier => (SchGraphicKind.Bezier, 4),
            _ => null
        };

        private void PlaceGraphicPoint(SchPoint point, SchGraphicKind kind, int required)
        {
            if (_graphicPoints.Count != 0 && _graphicPoints[^1].DistanceTo(point) <= .001f) return;
            _graphicPoints.Add(point);
            _drawCursor = point;
            _drawing = _graphicPoints.Count < required;
            if (_drawing)
            {
                StatusChanged?.Invoke(this, $"그래픽 점 {_graphicPoints.Count}/{required} · 다음 점을 클릭하세요.");
                Invalidate();
                return;
            }
            var points = _graphicPoints.ToArray();
            _graphicPoints.Clear();
            if (kind == SchGraphicKind.Arc && SchDrawing.Outline(kind, points).Length == points.Length)
            {
                StatusChanged?.Invoke(this, "원호의 세 점이 직선 위에 있습니다.");
                Invalidate();
                return;
            }
            Sheet.Drawings.Add(SchFileIo.CreateGraphicDrawing(kind, points));
            RecordEdit();
        }

        private void OnMouseMove(object? s, MouseEventArgs e)
        {
            if (_panning)
            {
                _vt.OffsetX = _panOX + (e.X - _panStart.X);
                _vt.OffsetY = _panOY + (e.Y - _panStart.Y);
                _sheetFrame.Navigating(Invalidate, dragging: true);
                InvalidateToolOverlay();
                return;
            }

            if (_sheetFrame.IsNavigating) return;
            if (_roi.Active)
            {
                _roi.Update(e.Location);
                InvalidateToolOverlay();
                return;
            }
            if (_pasteWires != null)
            {
                UpdatePastePreview(e.Location);
                InvalidateToolOverlay();
                return;
            }
            if (_pastedItems != null)
            {
                UpdateSelectionPaste(e.Location);
                InvalidateToolOverlay();
                return;
            }
            if (CurrentTool is SchTool.Wire or SchTool.Bus)
            {
                _snapMarker = NearestAnchor(_vt.ToWorld(e.Location), CurrentTool == SchTool.Bus);
                InvalidateToolOverlay();
            }
            var worldPt = SnapToGrid(_vt.ToWorld(e.Location));
            CursorMoved?.Invoke(this, worldPt);
            if (IsMoving)
            {
                var start = _vt.ToWorld(_moveStart);
                var end = _vt.ToWorld(e.Location);
                var offset = new SchPoint(end.X - start.X, end.Y - start.Y);
                var delta = SnapToGrid(offset);
                if (_selectionDrag != null)
                {
                    bool connected = _selectionDrag.Preview(delta);
                    StatusChanged?.Invoke(this, connected ? "선택 항목 이동 · 배선 연결 유지" :
                        "이 위치로 배선을 연장하면 다른 연결과 겹칩니다.");
                }
                else if (_referenceDrag != null)
                    _referenceDrag.At = e.Location == _moveStart ? _referenceBefore :
                        new SchPoint(_referenceOrigin.X + offset.X, _referenceOrigin.Y + offset.Y);
                else if (_globalLabelDrag != null)
                {
                    bool connected = _globalLabelDrag.Preview(delta);
                    StatusChanged?.Invoke(this, connected ? "전역 라벨 이동 · 배선 연결 유지" :
                        "기존 연결과 겹치는 위치에는 이동할 수 없습니다.");
                }
                else if (_movingLabel != null)
                {
                    var target = e.Location == _moveStart ? _labelOrigin :
                        new SchPoint(_labelOrigin.X + delta.X, _labelOrigin.Y + delta.Y);
                    PlaceLabel(target);
                }
                else if (_movingDrawing != null && _drawingOrigins != null)
                    _movingDrawing.Points = _drawingOrigins.Select(point => ConnectedWireDrag.Shift(point, delta)).ToArray();
                else if (_wireDrag != null)
                {
                    bool connected = _wireDrag.Preview(delta);
                    StatusChanged?.Invoke(this, connected ? "배선 이동 · 기존 연결 유지" :
                        "이 위치에서는 다른 배선과 겹칩니다.");
                }
                else if (_symbolDrag != null)
                {
                    bool connected = _symbolDrag.Preview(delta);
                    StatusChanged?.Invoke(this, connected ? "심볼 이동 · 배선 연결 유지" :
                        "이 위치로 배선을 연장하면 다른 연결과 겹칩니다.");
                }
                Invalidate();
                return;
            }

            if (_drawing || CurrentTool is SchTool.Component or SchTool.PowerSymbol)
            {
                _drawCursor = CurrentTool is SchTool.Wire or SchTool.Bus ? _snapMarker ?? worldPt : DrawPoint(e.Location);
                _pendingPos = worldPt;
                InvalidateToolOverlay();
            }
        }

        private void OnMouseUp(object? s, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left && _roi.Active)
            {
                FinishSelectionBox(e.Location);
                return;
            }

            if (e.Button == MouseButtons.Left && IsMoving)
            {
                OnMouseMove(s, e);

                _selectionDrag?.Commit();
                _selectionDrag = null;
                _globalLabelDrag?.Commit();
                _globalLabelDrag = null;
                _symbolDrag?.Commit();
                _wireDrag?.Commit();
                _wireDrag = null;
                _keyboardDrag = false;
                _symbolDrag = null;
                _movingLabel = null;
                _movingDrawing = null;
                _drawingOrigins = null;
                _referenceDrag = null;
                Capture = false;
                RecordEdit();
            }
            if (_panning && (e.Button == MouseButtons.Middle || e.Button == MouseButtons.Right))
            {
                _panning = false;
                Capture = false;
                _sheetFrame.FinishNavigation();
            }
        }

        private void ClearSelection()
        {
            _mousePin = null;
            ClearProbeDisplay();
            _vt.SelectedField = null;
            foreach (var item in _selected) item.Selected = false;
            _selected.Clear();
            SelectionChanged?.Invoke(this, EventArgs.Empty);
        }

        public void SelectAllItems()
        {
            ClearSelection();
            foreach (var item in Sheet.AllItems().Where(CanSelectItem))
            {
                item.Selected = true;
                _selected.Add(item);
            }
            Invalidate();
        }

        private void BeginSelectionBox(Point start)
        {
            _roi.Begin(start, (ModifierKeys & Keys.Control) != 0);
            Capture = true;
        }

        private void CancelSelectionBox()
        {
            if (!_roi.Active) return;
            _roi.EndDrag();
            Capture = false;
            Invalidate();
        }

        private void FinishSelectionBox(Point end)
        {
            _roi.Update(end);
            if (_menuZoomArea)
            {
                if (_roi.Dragged)
                {
                    var a = _vt.ToWorld(_roi.Start);
                    var b = _vt.ToWorld(end);
                    FitMenuBounds(CanvasSelection.Area(new(a.X, a.Y), new(b.X, b.Y)));
                }
                _menuZoomArea = false;
                CancelSelectionBox();
                return;
            }
            if (!_roi.Additive) ClearSelection();
            if (_roi.Dragged)
            {
                var a = _vt.ToWorld(_roi.Start);
                var b = _vt.ToWorld(end);
                var area = CanvasSelection.Area(new(a.X, a.Y), new(b.X, b.Y));
                foreach (var item in Sheet.AllItems().Where(CanSelectItem))
                {
                    bool matches = !_roi.Crossing ? area.Contains(item.Bounds) : item is SchWire line
                        ? CanvasSelection.CrossesSegment(area, new(line.Start.X, line.Start.Y), new(line.End.X, line.End.Y))
                        : CanvasSelection.Intersects(area, item.Bounds);
                    if (!matches || _selected.Contains(item)) continue;
                    item.Selected = true;
                    _selected.Add(item);
                }
            }
            CancelSelectionBox();
            SelectionChanged?.Invoke(this, EventArgs.Empty);
            StatusChanged?.Invoke(this, $"{_selected.Count}개 선택 · Delete로 삭제");
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            if (!Capture && _panning)
            {
                _panning = false;
                _sheetFrame.FinishNavigation();
            }
            if (!Capture)
            {
                CancelSelectionBox();
                CancelMove();
            }
        }

        private bool StartFieldDrag(Point screen)
        {
            if (_hiddenItems.Contains(SchFilter.Fields) || _lockedItems.Contains(SchFilter.Fields)) return false;
            using var graphics = CreateGraphics();
            foreach (var component in Sheet.Components.Where(CanSelectItem).Reverse().OrderByDescending(item => item.Selected))
            {
                if (component.HitField(graphics, _vt, screen) is not { } field) continue;
                ClearSelection();
                _vt.SelectedField = field;
                _referenceDrag = field;
                _referenceBefore = field.At;
                _referenceOrigin = component.FieldPosition(field);
                _moveStart = screen;
                Capture = true;
                StatusChanged?.Invoke(this, $"{field.Name} · 드래그로 텍스트 이동");
                Invalidate();
                return true;
            }
            return false;
        }

        private void BeginLabelDrag(SchLabel label)
        {
            if (label.Kind == LabelKind.Global)
                _globalLabelDrag = new ConnectedLabelDrag(Sheet, label);
            else
            {
                _movingLabel = label;
                _labelOrigin = label.At;
            }
        }

        private void PlaceLabel(SchPoint target)
        {
            var label = _movingLabel!;
            var delta = new SchPoint(target.X - label.At.X, target.Y - label.At.Y);
            label.At = target;
            foreach (var field in label.Fields.Values)
                if (field.At is { } point) field.At = ConnectedWireDrag.Shift(point, delta);
        }

        private void CancelMove()
        {
            if (!IsMoving) return;
            _selectionDrag?.Cancel();
            _selectionDrag = null;
            _symbolDrag?.Cancel();
            _wireDrag?.Cancel();
            _globalLabelDrag?.Cancel();
            _globalLabelDrag = null;
            _wireDrag = null;
            if (_movingLabel != null) PlaceLabel(_labelOrigin);
            if (_movingDrawing != null && _drawingOrigins != null) _movingDrawing.Points = _drawingOrigins.ToArray();
            if (_referenceDrag != null) _referenceDrag.At = _referenceBefore;
            _keyboardDrag = false;
            _symbolDrag = null;
            _movingLabel = null;
            _movingDrawing = null;
            _drawingOrigins = null;
            _referenceDrag = null;
            Capture = false;
            Invalidate();
        }

        private void OnMouseDoubleClick(object? s, MouseEventArgs e)
        {
            if (CurrentTool == SchTool.Select && e.Button == MouseButtons.Left)
            {
                CancelMove();
                CancelSelectionBox();
                var location = _vt.ToWorld(e.Location);
                var text = Sheet.Drawings.LastOrDefault(item => item.Text != null && CanSelectItem(item) &&
                    item.HitTest(location, 3f / _vt.Scale));
                if (text != null)
                {
                    if (TextEditor.Edit(this, text)) NotifySymbolsChanged();
                    return;
                }
                var label = _selected.OfType<SchLabel>().FirstOrDefault(item => item.HitTest(location, 3f / _vt.Scale));
                label ??= Sheet.Labels.LastOrDefault(item => CanSelectItem(item) &&
                    item.HitTest(location, 3f / _vt.Scale) && !Sheet.Components.Any(component =>
                        CanSelectItem(component) && component.HitTest(location, 0)));
                if (label != null)
                {
                    if (LabelEditor.Edit(this, label, Sheet.Labels.Where(item => item.Kind == label.Kind).Select(item => item.Text)))
                        NotifySymbolsChanged();
                    return;
                }
                if (!_hiddenItems.Contains(SchFilter.Fields) && !_lockedItems.Contains(SchFilter.Fields))
                {
                    using var graphics = CreateGraphics();
                    foreach (var owner in Sheet.Components.Where(CanSelectItem).Reverse())
                    {
                        if (owner.HitField(graphics, _vt, e.Location) is not { } entry) continue;
                        if (SymbolEditors.EditField(this, owner, entry) is { } edited &&
                            AcceptReference(owner, edited.Name == "Reference" ? edited.Value : owner.Reference))
                        {
                            if (edited.Name == "Reference") SyncReference(owner, edited.Value);
                            owner.Fields[edited.Name] = edited;
                            NotifySymbolsChanged();
                            SelectionChanged?.Invoke(this, EventArgs.Empty);
                        }
                        return;
                    }
                }
                var component = SelectedSymbol is { } selected && selected.HitTest(location, 3f / _vt.Scale)
                    ? selected : Sheet.Components.LastOrDefault(item => CanSelectItem(item) && item.HitTest(location, 3f / _vt.Scale));
                var wire = _selected.OfType<SchWire>().LastOrDefault(item => item.HitTest(location, 4f / _vt.Scale));
                wire ??= component == null ? Sheet.Wires.LastOrDefault(item =>
                    CanSelectItem(item) && item.HitTest(location, 4f / _vt.Scale)) : null;
                if (wire != null)
                {
                    var targets = _selected.Contains(wire) ? _selected.OfType<SchWire>().ToArray() : [wire];
                    var junctions = Sheet.Junctions.Where(junction => targets.Any(item =>
                        ConnectedLabelDrag.On(item.Start, item.End, junction.At))).ToArray();
                    if (WireEditor.Edit(this, wire.Stroke, junctions.Length > 0) is { } edit)
                    {
                        foreach (var item in targets) item.Stroke = edit.Stroke;
                        if (edit.JunctionDiameter is { } diameter)
                            foreach (var junction in junctions) junction.Diameter = diameter;
                        NotifySymbolsChanged();
                    }
                    return;
                }
                if (component == null || SymbolEditors.EditSymbol(this, component,
                    id => LookupSymbolFootprint?.Invoke(component, id), EditSymbolGraphics == null ? null : library => BeginInvoke(() => EditSymbolGraphics?.Invoke(component, library)), Sheet) is not { } draft ||
                    !AcceptReference(component, draft.Reference)) return;
                SyncReference(component, draft.Reference);
                if (draft.LibId == component.LibId && draft.Def?.KiCadDefinition != component.Def?.KiCadDefinition)
                    foreach (var other in Sheet.Components.Where(item => item != component && item.LibId == draft.LibId))
                        other.Def = SchFileIo.ResolveSymbolVariant(draft.Def, other.Unit, other.BodyStyle) ?? other.Def;
                component.LibId = draft.LibId;
                component.Def = draft.Def;
                component.Unit = draft.Unit;
                component.BodyStyle = draft.BodyStyle;
                component.At = draft.At;
                component.Angle = draft.Angle;
                component.MirrorX = draft.MirrorX;
                component.MirrorY = draft.MirrorY;
                component.InBom = draft.InBom;
                component.OnBoard = draft.OnBoard;
                component.DoNotPopulate = draft.DoNotPopulate;
                component.ExcludeSimulation = draft.ExcludeSimulation;
                component.ExcludePositionFiles = draft.ExcludePositionFiles;
                component.ShowPinNames = draft.ShowPinNames;
                component.ShowPinNumbers = draft.ShowPinNumbers;
                component.Fields.Clear();
                foreach (var item in draft.Fields) component.Fields.Add(item.Key, item.Value);
                component.PinFunctions.Clear();
                foreach (var (number, function) in draft.PinFunctions) component.PinFunctions[number] = function;
                component.ExtraProperties.Clear();
                component.ExtraProperties.AddRange(draft.ExtraProperties);
                NotifySymbolsChanged();
                SelectionChanged?.Invoke(this, EventArgs.Empty);
            }
            else if ((CurrentTool == SchTool.Wire || CurrentTool == SchTool.Bus) && _drawing)
            {
                _drawing = false;
                Invalidate();
            }
        }

        internal void InspectorChanged(string? property, object? previousValue)
        {
            if (property == "Reference" && SelectedSymbol is { } component && previousValue is string oldValue)
            {
                var next = component.Reference;
                component.Reference = oldValue;
                if (AcceptReference(component, next)) SyncReference(component, next);
            }
            NotifySymbolsChanged();
        }

        private bool AcceptReference(SchComponent owner, string reference)
        {
            if (!string.IsNullOrWhiteSpace(reference) && (reference == owner.Reference ||
                !Sheet.Components.Any(item => item != owner && string.Equals(item.Reference, reference, StringComparison.OrdinalIgnoreCase))))
                return true;
            MessageBox.Show(this, "비어 있거나 중복된 참조 번호입니다.", "심볼 속성");
            return false;
        }

        private void SyncReference(SchComponent owner, string reference)
        {
            string previous = owner.Reference;
            if (previous == reference) return;
            foreach (var unit in Sheet.Components.Where(item => item.Reference == previous && item.LibId == owner.LibId))
            {
                unit.Reference = reference;
                unit.Instances = SchFileIo.UpdateInstanceReference(unit.Instances, previous, reference);
            }
        }

        private void StartKeyboardDrag(Point cursor)
        {
            if (CurrentTool != SchTool.Select || IsMoving || _roi.Active || !ClientRectangle.Contains(cursor)) return;
            var hit = _selected.LastOrDefault(item => item is SchComponent or SchLabel or SchWire) ??
                SelectAt(_vt.ToWorld(cursor), toggle: false);
            if (_selected.Count > 1)
                _selectionDrag = new ConnectedSelectionDrag(Sheet, _selected);
            else if (hit is SchComponent)
                _symbolDrag = new ConnectedSymbolDrag(Sheet, _selected.OfType<SchComponent>());
            else if (hit is SchLabel label)
                BeginLabelDrag(label);
            else if (hit is SchWire wire)
                _wireDrag = new ConnectedWireDrag(Sheet, _selected.OfType<SchWire>()
                    .Where(item => item.IsBus == wire.IsBus && item.IsBusEntry == wire.IsBusEntry));
            else if (!StartFieldDrag(cursor)) return;
            _moveStart = cursor;
            _keyboardDrag = true;
            Capture = true;
            StatusChanged?.Invoke(this, "이동 · 클릭으로 적용 · Esc로 취소");
        }

        private void OnKeyDown(object? s, KeyEventArgs e)
        {
            switch (e.KeyCode)
            {
                case Keys.Escape:
                    CancelSelectionBox();
                    CancelMove();
                    SetTool(SchTool.Select);
                    ClearSelection();
                    StatusChanged?.Invoke(this, "선택 모드"); Invalidate();
                    break;
                case Keys.Delete:
                    DeleteFromMenu();
                    break;
                case Keys.Space:
                    RotateSelectionOrRoute();
                    e.SuppressKeyPress = true;
                    break;
                case Keys.F:
                    ZoomFit();
                    break;
                case Keys.G when e.Control:
                    ShowGrid = !ShowGrid; Invalidate();
                    break;
                case Keys.G:
                    StartKeyboardDrag(PointToClient(Cursor.Position));
                    break;
                case Keys.W when !e.Control:
                    SetTool(SchTool.Wire);
                    StatusChanged?.Invoke(this, "와이어 그리기  |  클릭=시작, 더블클릭=끝, Esc=취소");
                    break;
                case Keys.B when !e.Control:
                    SetTool(SchTool.Bus);
                    StatusChanged?.Invoke(this, "버스 그리기  |  Esc=취소");
                    break;
                case Keys.J:
                    CurrentTool = SchTool.Junction;
                    break;
                case Keys.L when e.Control:
                    SetTool(SchTool.GlobalLabel);
                    e.SuppressKeyPress = true;
                    break;
                case Keys.L when !e.Alt:
                    CurrentTool = SchTool.Label;
                    break;
                case Keys.H when e.Modifiers == Keys.None:
                    SetTool(SchTool.HierarchicalLabel);
                    break;
                case Keys.Z when e.Modifiers == Keys.None:
                    SetTool(SchTool.BusEntry);
                    break;
                case Keys.T when e.Modifiers == Keys.None:
                    SetTool(SchTool.Text);
                    break;
                case Keys.Q:
                    CurrentTool = SchTool.NoConnect;
                    break;
            }
        }

        // ════════════════════════════════════════════════
        // Actions
        // ════════════════════════════════════════════════
        private SchPoint WireBend(SchPoint endpoint) => _verticalFirst
            ? new SchPoint(_drawStart.X, endpoint.Y) : new SchPoint(endpoint.X, _drawStart.Y);

        internal void RotateSelectionOrRoute() => RotateSelectionOrRoute(clockwise: false);

        internal void RotateSelectionOrRoute(bool clockwise)
        {
            float offset = clockwise ? 180 : 0;
            float direction = clockwise ? -1 : 1;
            if (IsMoving) CancelMove();
            if (_drawing && CurrentTool is SchTool.Wire or SchTool.Bus)
            {
                _verticalFirst = !_verticalFirst;
                StatusChanged?.Invoke(this, _verticalFirst ? "90° 꺾임 · 세로 먼저" : "90° 꺾임 · 가로 먼저");
            }
            else if (_pasteWires != null)
            {
                _pasteWires = _pasteWires.Select(wire => wire with
                {
                    X1 = direction * wire.Y1, Y1 = -direction * wire.X1,
                    X2 = direction * wire.Y2, Y2 = -direction * wire.X2
                }).ToArray();
                UpdatePastePreview(PointToClient(Cursor.Position));
            }
            else if (_pendingSymbol != null)
                _pendingAngle = CanvasRotation.Angle(_pendingAngle + offset);
            else if (_vt.SelectedField is { } field)
            {
                field.Angle = CanvasRotation.Angle(field.Angle + offset);
                RecordEdit();
            }
            else if (_selected.Count > 0)
            {
                var bounds = _selected.Select(item => item.Bounds).Aggregate(RectangleF.Union);
                var pivot = _selected.Count == 1 ? _selected[0] switch
                {
                    SchComponent component => component.At, SchLabel label => label.At,
                    SchDrawing { Text: not null, Points.Length: > 0 } drawing => drawing.Points[0],
                    _ => new SchPoint(bounds.Left + bounds.Width / 2, bounds.Top + bounds.Height / 2)
                } : new SchPoint(bounds.Left + bounds.Width / 2, bounds.Top + bounds.Height / 2);
                foreach (var item in _selected)
                    for (int i = 0; i < (clockwise ? 3 : 1); i++) CanvasRotation.Rotate(item, pivot);
                RecordEdit();
            }
            Invalidate();
        }

        internal void MirrorSelectedSymbols(bool horizontal)
        {
            if (IsMoving) CancelMove();
            var symbols = SelectedSymbols;
            if (symbols.Count == 0) return;
            float pivot = horizontal ? (symbols.Min(item => item.At.X) + symbols.Max(item => item.At.X)) / 2 :
                (symbols.Min(item => item.At.Y) + symbols.Max(item => item.At.Y)) / 2;
            SchPoint Reflect(SchPoint point) => horizontal ? new(2 * pivot - point.X, point.Y) : new(point.X, 2 * pivot - point.Y);
            foreach (var symbol in symbols)
            {
                symbol.At = Reflect(symbol.At);
                if (horizontal) symbol.MirrorY = !symbol.MirrorY;
                else symbol.MirrorX = !symbol.MirrorX;
                foreach (var field in symbol.Fields.Values)
                    if (field.At is { } position) field.At = Reflect(position);
            }
            RecordEdit();
            Invalidate();
        }

        private void CommitWire(SchPoint a, SchPoint b)
        {
            if (Math.Abs(a.X - b.X) < 0.01f && Math.Abs(a.Y - b.Y) < 0.01f) return;
            Sheet.Wires.Add(new SchWire
            {
                Start = a, End = b,
                IsBus = CurrentTool == SchTool.Bus
            });

        }

        private void PlaceComponent(SchSymbolDef def, SchPoint at)
        {
            var prefix = string.IsNullOrEmpty(def.ReferencePrefix) ? GuessRefPrefix(def) : def.ReferencePrefix;
            int number = 1;
            while (Sheet.Components.Any(c => c.Reference == $"{prefix}{number}"))
                number++;
            var reference = _placementReference ?? $"{prefix}{number}";
            if (def.UnitCount > 1 && _placementUnits == null)
            {
                var existing = Sheet.Components.LastOrDefault(c => c.LibId == def.LibId &&
                    !Sheet.Components.Any(other => other.Reference == c.Reference && other.Unit == def.Unit));
                using var dialog = new InputDialog($"유닛 {def.Unit}의 부품 참조 번호", existing?.Reference ?? reference);
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                reference = dialog.InputText.Trim();
                if (reference.Length == 0 || Sheet.Components.Any(c =>
                        c.Reference == reference && (c.LibId != def.LibId || c.Unit == def.Unit)))
                {
                    MessageBox.Show(this, "사용할 수 없는 부품 참조 번호입니다.", "심볼 배치");
                    return;
                }
            }
            var comp = new SchComponent
            {
                LibId = def.LibId,
                At = at,
                Def = def,
                Unit = def.Unit,
                Reference = reference,
                Value = string.IsNullOrEmpty(def.DefaultValue) ? def.Name : def.DefaultValue,
                Footprint = _placementFootprint ?? def.Footprint,
                Datasheet = def.Datasheet,
                InBom = def.InBom,
                OnBoard = def.OnBoard
            };
            Sheet.Components.Add(comp);
            RecordEdit();
            if (_placementUnits != null)
            {
                _placementReference = reference;
                if (++_placementUnitIndex < _placementUnits.Count)
                {
                    _pendingSymbol = _placementUnits[_placementUnitIndex];
                    Invalidate();
                    return;
                }
                _placementUnitIndex = 0;
                _placementReference = null;
                _pendingSymbol = _placementUnits[0];
            }
            if (!_repeatPlacement) SetTool(SchTool.Select);
            Invalidate();
        }

        private static string GuessRefPrefix(SchSymbolDef def)
        {
            // KiCad 관례
            return def.LibId switch
            {
                var s when s.StartsWith("Device:R")     => "R",
                var s when s.StartsWith("Device:C")     => "C",
                var s when s.StartsWith("Device:L")     => "L",
                var s when s.StartsWith("Device:D") ||
                           s.StartsWith("Device:LED")   => "D",
                var s when s.StartsWith("Device:Q")     => "Q",
                var s when s.StartsWith("Device:SW")    => "SW",
                var s when s.StartsWith("Device:Crystal") => "Y",
                var s when s.StartsWith("Connector:")   => "J",
                var s when s.StartsWith("Power:")       => "#PWR",
                _                                       => "U"
            };
        }

        private SchItem? SelectAt(SchPoint pt, bool toggle)
        {
            float tolerance = 4f / _vt.Scale;
            var hit = (!toggle && _selected.Count > 1
                ? _selected.LastOrDefault(item => CanSelectItem(item) && item.HitTest(pt, tolerance)) : null) ??
                _selected.LastOrDefault(item => item is SchLabel or SchDrawing && CanSelectItem(item) && item.HitTest(pt, tolerance)) ??
                Sheet.Labels.LastOrDefault(item => item.Kind == LabelKind.Global &&
                CanSelectItem(item) && item.HitTest(pt, tolerance)) ??
                Sheet.Components.LastOrDefault(item => CanSelectItem(item) && item.HitTest(pt, tolerance)) ??
                Sheet.AllItems().LastOrDefault(item => CanSelectItem(item) && item.HitTest(pt, tolerance));
            if (hit == null) return null;
            if (toggle && _selected.Remove(hit))
                hit.Selected = false;
            else if (!_selected.Contains(hit))
            {
                if (!toggle) ClearSelection();
                hit.Selected = true;
                _selected.Add(hit);
            }
            SelectionChanged?.Invoke(this, EventArgs.Empty);
            StatusChanged?.Invoke(this, hit is SchComponent component
                ? $"{component.Reference} · 드래그로 이동 · Ctrl+클릭으로 다중 선택"
                : "선택 모드");
            Invalidate();
            return hit;
        }

        private void AskAndAddLabel(SchPoint at, LabelKind kind)
        {
            var label = new SchLabel { Text = "", At = at, Kind = kind, Shape = LabelShape.Passive };
            if (!LabelEditor.Edit(this, label, Sheet.Labels.Where(item => item.Kind == kind).Select(item => item.Text)))
                return;
            Sheet.Labels.Add(label);
            NotifySymbolsChanged();
        }

        internal void CopyWires()
        {
            var wires = _selected.OfType<SchWire>().ToArray();
            if (wires.Length == 0) return;
            var origin = wires[0].Start;
            var payload = wires.Select(w => new ClipboardWire(w.Start.X - origin.X, w.Start.Y - origin.Y,
                w.End.X - origin.X, w.End.Y - origin.Y, w.IsBus, w.IsBusEntry, w.Stroke.Width,
                w.Stroke.Type, w.Stroke.Color.IsEmpty ? null : w.Stroke.Color.ToArgb())).ToArray();
            try
            {
                Clipboard.SetData(WireClipboardFormat, System.Text.Json.JsonSerializer.Serialize(payload));
                StatusChanged?.Invoke(this, $"배선 {wires.Length}개 복사");
            }
            catch (System.Runtime.InteropServices.ExternalException)
            { StatusChanged?.Invoke(this, "클립보드를 사용할 수 없습니다."); }
        }

        internal void BeginPasteWires()
        {
            try
            {
                if (!Clipboard.TryGetData<string>(WireClipboardFormat, out var source) || source == null) return;
                var items = System.Text.Json.JsonSerializer.Deserialize<ClipboardWire[]>(source);
                if (items == null || items.Length == 0 || items.Any(item => !float.IsFinite(item.X1) ||
                    !float.IsFinite(item.Y1) || !float.IsFinite(item.X2) || !float.IsFinite(item.Y2) || !float.IsFinite(item.Width))) return;
                SetTool(SchTool.Select);
                _pasteWires = items;
                var mouse = PointToClient(Cursor.Position);
                UpdatePastePreview(ClientRectangle.Contains(mouse) ? mouse : new Point(Width / 2, Height / 2));
                StatusChanged?.Invoke(this, "배선 붙여넣기 · 클릭으로 배치 · Esc 취소");
                Invalidate();
            }
            catch (Exception error) when (error is System.Runtime.InteropServices.ExternalException or System.Text.Json.JsonException)
            { StatusChanged?.Invoke(this, "복사한 배선을 읽을 수 없습니다."); }
        }

        private IEnumerable<SchWire> PastedSegments() => (_pasteWires ?? []).Select(item => new SchWire
        {
            Start = new SchPoint(item.X1 + _pasteOffset.X, item.Y1 + _pasteOffset.Y),
            End = new SchPoint(item.X2 + _pasteOffset.X, item.Y2 + _pasteOffset.Y),
            IsBus = item.Bus, IsBusEntry = item.Entry,
            Stroke = new SchStroke(item.Width, item.Style, item.Color is { } argb ? Color.FromArgb(argb) : Color.Empty)
        });

        private void UpdatePastePreview(Point screen)
        {
            var raw = _vt.ToWorld(screen);
            _pasteOffset = SnapToGrid(raw);
            _snapMarker = null;
            float best = 9f / _vt.Scale;
            var wireTargets = SnapTargets(false).ToArray();
            var busTargets = SnapTargets(true).ToArray();
            foreach (var item in _pasteWires ?? [])
            {
                foreach (var relative in new[] { new SchPoint(item.X1, item.Y1), new SchPoint(item.X2, item.Y2) })
                {
                    var candidate = ConnectedWireDrag.Shift(relative, raw);
                    foreach (var target in item.Bus ? busTargets : wireTargets)
                    {
                        float distance = target.DistanceTo(candidate);
                        if (distance >= best) continue;
                        best = distance;
                        _pasteOffset = new SchPoint(target.X - relative.X, target.Y - relative.Y);
                        _snapMarker = target;
                    }
                }
            }
        }

        private void DrawWireVertices(Graphics graphics)
        {
            _openWireEnds ??= OpenWireEnds();
            var visible = ClientRectangle;
            visible.Inflate(5, 5);
            using var wire = new Pen(Color.ForestGreen, 1.5f);
            using var bus = new Pen(Color.CornflowerBlue, 1.5f);
            foreach (var endpoint in _openWireEnds)
            {
                var screen = _vt.ToScreen(endpoint.At);
                if (visible.Contains(Point.Round(screen)))
                    graphics.DrawRectangle(endpoint.IsBus ? bus : wire, screen.X - 4.5f, screen.Y - 4.5f, 9, 9);
            }
        }

        private List<(SchPoint At, bool IsBus)> OpenWireEnds()
        {
            var visible = Sheet.Wires.Where(wire => !_hiddenItems.Contains(Category(wire)));
            var nodes = Sheet.Components.Where(item => !_hiddenItems.Contains(Category(item)))
                .SelectMany(component => component.PinPositions()).Concat(Sheet.Junctions.Select(j => j.At))
                .Select(ConnectedWireDrag.Key).ToHashSet();
            var endpoints = visible.Where(wire => !wire.IsBusEntry)
                .SelectMany(wire => new[] { (At: wire.Start, wire.IsBus), (At: wire.End, wire.IsBus) })
                .GroupBy(item => (ConnectedWireDrag.Key(item.At), item.IsBus));
            return endpoints.Where(group => group.Count() == 1 && (group.Key.IsBus || !nodes.Contains(group.Key.Item1)))
                .Select(group => group.First()).ToList();
        }

        private void DrawVertex(Graphics graphics, SchPoint point, Color color, int size)
        {
            var screen = _vt.ToScreen(point);
            using var pen = new Pen(color, size >= 12 ? 2f : 1.5f);
            graphics.DrawRectangle(pen, screen.X - size / 2f, screen.Y - size / 2f, size, size);
        }

        private IEnumerable<SchPoint> SnapTargets(bool bus)
        {
            var wires = Sheet.Wires.Where(wire => !_hiddenItems.Contains(Category(wire)));
            foreach (var wire in wires)
            {
                if (!wire.IsBusEntry && wire.IsBus != bus) continue;
                if (wire.IsBusEntry) yield return bus ? wire.Start : wire.End;
                else { yield return wire.Start; yield return wire.End; }
            }
            if (bus) yield break;
            foreach (var component in Sheet.Components.Where(item => !_hiddenItems.Contains(Category(item))))
                foreach (var pin in component.PinPositions()) yield return pin;
            foreach (var label in Sheet.Labels.Where(item => !_hiddenItems.Contains(Category(item)))) yield return label.At;
            foreach (var junction in Sheet.Junctions) yield return junction.At;
        }

        private SchPoint? NearestAnchor(SchPoint point, bool bus)
        {
            float radius = 9f / _vt.Scale;
            SchPoint? nearest = null;
            foreach (var target in SnapTargets(bus))
            {
                var distance = target.DistanceTo(point);
                if (distance >= radius) continue;
                radius = distance;
                nearest = target;
            }
            return nearest;
        }

        private SchPoint DrawPoint(Point location) =>
            CurrentTool is SchTool.Wire or SchTool.Bus
                ? NearestAnchor(_vt.ToWorld(location), CurrentTool == SchTool.Bus) ?? SnapToGrid(_vt.ToWorld(location))
                : SnapToGrid(_vt.ToWorld(location));

        private SchPoint AnchorAt(Point location, bool allowWireInterior)
        {
            var raw = _vt.ToWorld(location);
            var grid = SnapToGrid(raw);
            float tolerance = 8f / _vt.Scale;
            if (NearestAnchor(raw, false) is { } point) return point;
            if (!allowWireInterior) return grid;
            var wires = Sheet.Wires.Where(wire => !wire.IsBus && !wire.IsBusEntry && !_hiddenItems.Contains(Category(wire)));

            foreach (var wire in wires)
            {
                if (!wire.HitTest(raw, tolerance)) continue;
                var a = wire.Start;
                var b = wire.End;
                // Keep orthogonal label anchors on the wire and retain the drawing grid along it.
                if (a.X == b.X && grid.Y > Math.Min(a.Y, b.Y) && grid.Y < Math.Max(a.Y, b.Y))
                    return new SchPoint(a.X, grid.Y);
                if (a.Y == b.Y && grid.X > Math.Min(a.X, b.X) && grid.X < Math.Max(a.X, b.X))
                    return new SchPoint(grid.X, a.Y);
            }
            return grid;
        }

        private SchPoint SnapToGrid(SchPoint w)
        {
            if (!SnapEnabled || !float.IsFinite(SnapMm) || SnapMm <= 0) return w;
            float g = SnapMm;
            return new SchPoint(MathF.Round(w.X / g) * g, MathF.Round(w.Y / g) * g);
        }

        // ── 초기 샘플 로드
        public void LoadSample()
        {
            ResetEditing();
            Sheet = new SchSheet { Title = "Sample Schematic", Company = "GREEN-ENCO" };

            void AddComp(string libId, string ref_, string val, float x, float y)
            {
                Sheet.Components.Add(new SchComponent
                {
                    LibId = libId, Reference = ref_, Value = val,
                    At    = new SchPoint(x, y),
                    Def   = SchSymbolLibrary.Get(libId)
                });
            }

            AddComp("Device:R",           "R1", "10kΩ",          50f, 60f);
            AddComp("Device:C_Polarized", "C1", "100uF",          80f, 60f);
            AddComp("Device:LED",         "D1", "LED_Red",        120f, 60f);
            AddComp("MCU:STM32F103C8Tx",  "U1", "STM32F103C8Tx", 150f, 105f);
            AddComp("Connector:Conn_01x04","J1","Conn_01x04",     220f, 60f);
            AddComp("Power:VCC",        "#PWR01","VCC",            50f, 50f);
            AddComp("Power:GND",        "#PWR02","GND",            80f, 75f);

            Sheet.Wires.Add(new SchWire { Start = new SchPoint(45,  60), End = new SchPoint(50,  60) });
            Sheet.Wires.Add(new SchWire { Start = new SchPoint(55,  60), End = new SchPoint(80,  60) });
            Sheet.Wires.Add(new SchWire { Start = new SchPoint(80,  62), End = new SchPoint(80,  70) });

            Sheet.Labels.Add(new SchLabel { Text = "UART_TX", At = new SchPoint(165f, 95f) });
            Sheet.Labels.Add(new SchLabel { Text = "UART_RX", At = new SchPoint(165f, 97f) });
            Sheet.Junctions.Add(new SchJunction { At = new SchPoint(80f, 60f) });

            DocumentHistory.For(Sheet);
            Invalidate();
        }
    }
}


