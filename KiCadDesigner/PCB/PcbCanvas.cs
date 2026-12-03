using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using KiCadDesigner.PCB;

namespace KiCadDesigner.Controls
{
    public enum PcbTool { Select, Track, Via, Text, Outline, GraphicLine, GraphicCircle, Zone, Footprint, GraphicArc, GraphicRectangle, GraphicPolygon, GraphicBezier, RuleArea, DrillOrigin, GridOrigin, Delete }

    public partial class PcbCanvas : BufferedCanvasControl
    {
        // ── 데이터
        public PcbBoard Board { get; private set; } = new();

        // ── 뷰
        private PcbViewTransform _vt = new() { Scale = 8f, OffsetX = 60f, OffsetY = 60f };

        // ── 도구
        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public PcbTool CurrentTool   { get; set; } = PcbTool.Select;
        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public PcbLayer ActiveLayer  { get; set; } = PcbLayer.FCu;
        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public float    TrackWidth   { get; set; } = 0.25f;
        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public float    GridMm       { get; set; } = 0.25f;
        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public bool     ShowGrid     { get; set; } = true;
        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public float SnapMm { get; set; } = 0.25f;
        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public bool SnapEnabled { get; set; } = true;


        internal CanvasGrid GridSettings => new(GridMm, SnapMm, ShowGrid, SnapEnabled);
        internal void ApplyGrid(CanvasGrid grid)
        {
            (GridMm, SnapMm, ShowGrid, SnapEnabled) = (grid.Grid, grid.Snap, grid.Visible, grid.SnapEnabled);
            AppearanceChanged?.Invoke(this, EventArgs.Empty);
            Invalidate();
        }

        // ── 레이어 가시성
        private readonly HashSet<PcbLayer> _visibleLayers = Enum.GetValues<PcbLayer>().Where(PcbLayerInfo.VisibleByDefault).ToHashSet();

        private PcbLayerDisplay _layerDisplay;

        internal bool IsLayerChecked(PcbLayer layer) => _visibleLayers.Contains(layer);
        public bool IsLayerVisible(PcbLayer layer) =>
            IsLayerChecked(layer) && (_layerDisplay != PcbLayerDisplay.ActiveOnly || layer == ActiveLayer);

        internal void SetLayerDisplay(PcbLayerDisplay mode)
        {
            _layerDisplay = mode;
            RefreshSelectionForLayers();
        }

        public void SetLayerVisibility(PcbLayer layer, bool visible)
        {
            if (visible) _visibleLayers.Add(layer);
            else _visibleLayers.Remove(layer);
            RefreshSelectionForLayers();
        }

        internal void SetVisibleLayers(IEnumerable<PcbLayer> layers)
        {
            _visibleLayers.Clear();
            _visibleLayers.UnionWith(layers);
            RefreshSelectionForLayers();
        }

        internal void RefreshSelectionForLayers()
        {
            foreach (var item in _selected.Where(item => !CanPick(item)).ToArray())
            {
                item.Selected = false;
                _selected.Remove(item);
            }
            _routeTarget = null;
            NotifySelection();
        }

        private bool IsItemVisible(PcbItem item) => item switch
        {
            PcbTrack track => IsLayerVisible(track.Layer),
            PcbVia via => via.IsVisible(IsLayerVisible, Board.FrontViasTented, Board.BackViasTented),
            PcbFootprint footprint => footprint.IsVisible(IsLayerVisible),
            PcbGraphicLine line => IsLayerVisible(line.Layer),
            PcbGraphicCircle circle => IsLayerVisible(circle.Layer),
            PcbGraphicPath path => IsLayerVisible(path.Layer),
            PcbText text => IsLayerVisible(text.Layer),
            PcbZone zone => _visibleLayers.Any(zone.IsOnLayer),
            _ => true
        };

        // ── 트랙 그리기 상태
        private bool      _drawing;
        private PcbPoint  _drawStart;
        private PcbPoint  _drawCursor;

        // ── 존 그리기
        private List<PcbPoint> _zonePolygon = new();

        // ── 선택
        private List<PcbItem> _selected = new();

        // ── 팬
        private PcbText? _movingField;
        private PcbFootprint? _movingFieldOwner;
        private PcbPoint _fieldStart;

        private bool   _panning;
        private MouseButtons _panButton;
        private PointF _panStart;
        private float  _panOX, _panOY;

        // ── 풋프린트 배치
        private PcbFootprint? _pendingFp;

        // ── 이벤트
        private readonly CanvasSelection _roi = new();
        private string? _shiftClickNet;
        private bool _fitOnResize;
        private PcbFootprint? _movingFootprint;
        private PcbPad? _footprintClickedPad;
        private PcbTrackDrag? _trackDrag;
        private PcbPoint _footprintOrigin;
        private Point _moveStart;
        private string _routeNet = "";
        private RoutingTarget? _routeTarget;
        private readonly List<PcbTrack> _routeSegments = new();
        private sealed record RoutingTarget(PcbPoint At, string Net, string Name, bool Compatible);

        public event EventHandler<PcbPoint>? CursorMoved;
        public event EventHandler<string>?   StatusChanged;
        public event EventHandler?           BoardChanged;

        // ── 보드 경계 (예: 100×80mm)
        private RectangleF PageBounds => new(0, 0, Board.PageSize.Width, Board.PageSize.Height);
        public PcbLayerAppearance LayerAppearance { get; } = new();

        public PcbCanvas()
        {
            SetStyle(ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint |
                     ControlStyles.AllPaintingInWmPaint, true);
            BackColor   = Color.FromArgb(30, 30, 30);
            MinimumSize = new Size(400, 300);

            MouseWheel      += OnMouseWheel;
            MouseDown       += OnMouseDown;
            MouseMove       += OnMouseMove;
            MouseUp         += OnMouseUp;
            KeyDown         += OnKeyDown;
            MouseDoubleClick += OnMouseDoubleClick;
        }

        // ════════════════════════════════════════════════
        // Public API
        // ════════════════════════════════════════════════
        public void NewBoard() => SetBoard(new PcbBoard());

        public void SetBoard(PcbBoard board)
        {
            ResetInteraction();
            Board = board;
            _routingObjects = null;
            RestoreRoutingSizes();
            _routeLayerPair = PcbBoardSettings.ActiveLayerPair(Board);
            _manualRoutePair = null;
            ClearNetHighlight();
            _ratsnest = null;
            foreach (var footprint in Board.Footprints) footprint.EnsureFields();
            DocumentHistory.For(Board);
            BoardOpened?.Invoke(this, EventArgs.Empty);
            ZoomFit();
        }

        public void NotifyBoardUpdated()
        {
            ResetInteraction();
            RecordEdit();
            ZoomFit();
        }

        internal int ReplaceBomFootprints(IReadOnlyList<PcbFootprint> parts, PcbFootprint template) =>
            ReplaceFootprints(parts.Distinct().Select(part => (part, template)));

        internal int ReplaceFootprints(IEnumerable<(PcbFootprint Part, PcbFootprint Template)> parts)
        {
            var replacements = parts.Select(entry => (Index: Board.Footprints.IndexOf(entry.Part), entry.Part, entry.Template))
                .Where(entry => entry.Index >= 0)
                .Select(entry => (entry.Index, Part: PcbFileIo.ReplacementFootprint(entry.Part, entry.Template))).ToArray();
            if (replacements.Length == 0) return 0;
            ResetInteraction();
            foreach (var (index, part) in replacements) Board.Footprints[index] = part;
            RecordEdit();
            NotifySelection();
            return replacements.Length;
        }

        public void SetTool(PcbTool tool)
        {
            _zoomArea = false;
            CancelSelectionBox();
            CancelFootprintMove();
            CancelTrackMove();
            EndRoute();
            _zonePolygon.Clear();
            _placementPoints.Clear();
            _pendingFp = null;
            CurrentTool = tool;
            Invalidate();
        }

        private void ResetInteraction()
        {
            SetTool(PcbTool.Select);
            ClearSelection();
        }
        public bool LoadFile(string path) { try { var loaded = PcbFileIo.Load(path); SetBoard(loaded); return true; } catch { return false; } }
        public bool SaveFile(string path)
        {
            try
            {
                PcbFileIo.Save(Board, path);
                PcbBoardSettings.WriteCompanions(Board, path);
                return true;
            }
            catch { return false; }
        }
        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public void StartPlaceFootprint(PcbFootprint fp)
        {
            SetTool(PcbTool.Footprint);
            _pendingFp = fp;
            Invalidate();
        }

        public void ZoomFit()
        {
            _fitOnResize = true;
            var boxes = Board.AllItems().Select(i => i.BoundingBox).Where(box =>
                float.IsFinite(box.Left) && float.IsFinite(box.Top) && float.IsFinite(box.Right) && float.IsFinite(box.Bottom))
                .ToArray();
            var bounds = boxes.Aggregate(PageBounds, RectangleF.Union);
            var a = _vt.Orient(new(bounds.Left, bounds.Top));
            var b = _vt.Orient(new(bounds.Right, bounds.Bottom));
            var oriented = RectangleF.FromLTRB(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y),
                Math.Max(a.X, b.X), Math.Max(a.Y, b.Y));
            (_vt.Scale, _vt.OffsetX, _vt.OffsetY) = CanvasSelection.Fit(ClientSize, oriented);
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
            CancelFootprintMove();
            CancelTrackMove();
            foreach (var item in _selected)
            {
                item.Selected = false;
                if (!item.Locked && OwnerOf(item) == null) Board.Remove(item);
            }
            _selected.Clear();
            RecordEdit();
            NotifySelection();
            Invalidate();
        }

        public void Undo() => RestoreEdit(true);
        public void Redo() => RestoreEdit(false);

        private void RestoreEdit(bool undo)
        {
            string? project = Board.ProjectSettings;
            var rules = (Board.DesignRuleMinClearance, Board.DesignRuleTrackWidth,
                Board.DesignRuleViaDrill, Board.DesignRuleViaSize);
            ResetInteraction();
            if (DocumentHistory.For(Board).Restore(undo))
            {
                _routingObjects = null;
                _ratsnest = null;
                if (project != Board.ProjectSettings)
                {
                    Board.TrackRules.ApplyProject(Board);
                    _routeLayerPair = PcbBoardSettings.ActiveLayerPair(Board);
                    RestoreRoutingSizes();
                    if (!System.Text.Json.Nodes.JsonNode.DeepEquals(PcbBoardSettings.RoutingSizes(project),
                            PcbBoardSettings.RoutingSizes(Board.ProjectSettings)))
                        RoutingSizeSettingsChanged?.Invoke(this, EventArgs.Empty);
                }
                else if (rules != (Board.DesignRuleMinClearance, Board.DesignRuleTrackWidth,
                    Board.DesignRuleViaDrill, Board.DesignRuleViaSize))
                    Board.TrackRules.ApplyProject(Board);
                RoutingToolbarChanged?.Invoke(this, EventArgs.Empty);
                BoardChanged?.Invoke(this, EventArgs.Empty);
            }
            Invalidate();
        }

        private void RecordEdit(bool preserveRouteClearance = false)
        {
            _routingObjects = null;
            if (!preserveRouteClearance) _routeClearance = null;
            if (DocumentHistory.For(Board).Record())
            {
                _ratsnest = null;
                BoardChanged?.Invoke(this, EventArgs.Empty);
            }
            Invalidate();
        }

        internal event EventHandler? ZoneRefillRequested;

        public void FillZones() => ZoneRefillRequested?.Invoke(this, EventArgs.Empty);

        internal void ApplyZoneFills(PcbBoard refilled)
        {
            var byId = refilled.Zones.ToDictionary(zone => zone.Uuid, StringComparer.OrdinalIgnoreCase);
            var updated = Board.Zones.Where(zone => zone.IsCopperZone).ToArray();
            if (updated.Any(zone => !byId.ContainsKey(zone.Uuid)))
                throw new InvalidDataException("KiCad의 채우기 결과를 원래 동판 영역과 연결할 수 없습니다.");
            foreach (var zone in updated)
            {
                var filled = byId[zone.Uuid];
                zone.Fills.Clear();
                zone.Fills.AddRange(filled.Fills);
                zone.Filled = filled.Filled;
                zone.NeedsRefill = false;
            }
            RecordEdit();
            NotifySelection();
        }

        // ════════════════════════════════════════════════
        // Paint
        // ════════════════════════════════════════════════
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = DesignerSettings.Smoothing;
            PaintBoardScene(g);
            PaintNetNames(g);
            if (_boardFrame.IsNavigating) return;

            // 트랙 프리뷰
            if (_drawing && CurrentTool == PcbTool.Track && IsLayerVisible(ActiveLayer))
                PaintRoute(g);

            // 존 폴리곤 프리뷰
            if ((CurrentTool is PcbTool.Zone or PcbTool.RuleArea) && _zonePolygon.Count > 0)
                DrawZonePreview(g);

            if (_drawing && CurrentTool == PcbTool.Outline)
            {
                var a = _vt.ToScreen(_drawStart);
                var b = _vt.ToScreen(_drawCursor);
                using var outlinePen = new Pen(PcbLayerInfo.Get(PcbLayer.EdgeCuts)) { DashStyle = DashStyle.Dash };
                g.DrawRectangle(outlinePen, Math.Min(a.X, b.X), Math.Min(a.Y, b.Y),
                    Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));
            }

            DrawPlacementPreview(g);
            DrawCrossProbe(g);
            DrawFootprintMoveConnections(g);
            // 레이어 표시
            DrawLayerOverlay(g);
            if (CurrentTool == PcbTool.Track && _routeTarget is { } target && RoutingViaMarker() == null)
            {
                var screen = _vt.ToScreen(target.At);
                using var marker = new Pen(target.Compatible ? Theme.StatusSuccess : Theme.StatusError, 2);
                g.DrawEllipse(marker, screen.X - 8, screen.Y - 8, 16, 16);
                g.DrawLine(marker, screen.X - 4, screen.Y, screen.X + 4, screen.Y);
                g.DrawLine(marker, screen.X, screen.Y - 4, screen.X, screen.Y + 4);
            }
            _roi.Draw(g);
        }

        private void DrawGrid(Graphics g, Size renderSize)
        {
            float step = GridMm * _vt.Scale;
            if (step < 4f) return;
            var origin = _vt.ToScreen(GridPlacementOrigin);
            float x0 = origin.X % step;
            float y0 = origin.Y % step;
            using var pen = new Pen(Color.FromArgb(75, CanvasColors.PageEdge));
            for (float x = x0; x < renderSize.Width;  x += step) g.DrawLine(pen, x, 0, x, renderSize.Height);
            for (float y = y0; y < renderSize.Height; y += step)  g.DrawLine(pen, 0, y, renderSize.Width, y);
        }

        private void DrawZonePreview(Graphics g)
        {
            if (_zonePolygon.Count == 0) return;
            var col = _vt.ColorFor(ActiveLayer);
            using var pen = new Pen(col, 1f) { DashStyle = DashStyle.Dash };
            for (int i = 1; i < _zonePolygon.Count; i++)
                g.DrawLine(pen, _vt.ToScreen(_zonePolygon[i - 1]), _vt.ToScreen(_zonePolygon[i]));
            // 커서→첫 점 미리보기
            g.DrawLine(pen, _vt.ToScreen(_zonePolygon[^1]), _vt.ToScreen(_drawCursor));
            // 닫기 미리보기
            if (_zonePolygon.Count > 2)
                g.DrawLine(pen, _vt.ToScreen(_drawCursor), _vt.ToScreen(_zonePolygon[0]));
        }

        private void DrawLayerOverlay(Graphics g)
        {
            string layerName = PcbLayerInfo.Name(ActiveLayer);
            var col = _vt.ColorFor(ActiveLayer);
            string txt = $"Layer: {layerName}  Grid: {GridMm}mm  Snap: {(SnapEnabled ? $"{SnapMm}mm" : "Off")}  Zoom: {_vt.Scale * 100 / 8:F0}%  {(BottomView ? "Bottom" : "Top")}  Tool: {CurrentTool}";
            var font = Theme.FontSmall;   // static shared — do NOT dispose
            using var br = new SolidBrush(Color.FromArgb(col.A * 180 / 255, col));
            g.DrawString(txt, font, br, 4, Height - 18);
        }

        // ════════════════════════════════════════════════
        // Mouse & Key
        // ════════════════════════════════════════════════
        private void OnMouseWheel(object? s, MouseEventArgs e)
        {
            _fitOnResize = false;
            float factor = DesignerSettings.ZoomFactor(e.Delta);
            float scale = Math.Clamp(_vt.Scale * factor, 0.5f, 100f);
            factor = scale / _vt.Scale;
            _vt.OffsetX = e.X - (e.X - _vt.OffsetX) * factor;
            _vt.OffsetY = e.Y - (e.Y - _vt.OffsetY) * factor;
            _vt.Scale = scale;
            _boardFrame.Navigating(RefreshAfterNavigation, dragging: _panning);
            InvalidateRouteOverlay();
        }

        private void RefreshAfterNavigation()
        {
            Invalidate();
            if (_drawing && CurrentTool == PcbTool.Track)
                UpdateRoutePreview(PointToClient(MousePosition));
        }

        private void OnMouseDown(object? s, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left) _boardFrame.FinishNavigation();
            Focus();
            var worldPt = SnapToGrid(_vt.ToWorld(e.Location));

            if (e.Button == MouseButtons.Middle || e.Button == MouseButtons.Right &&
                (CurrentTool == PcbTool.Select || CurrentTool == PcbTool.Track && _drawing))
            {
                _panButton = e.Button;
                _panning = false;
                _panStart = e.Location;
                _panOX = _vt.OffsetX;
                _panOY = _vt.OffsetY;
                Capture = true;
                return;
            }

            if (e.Button == MouseButtons.Right)
            {
                if (CurrentTool == PcbTool.Track && _drawing) return;
                if (_placementPoints.Count > 0) { _placementPoints.RemoveAt(_placementPoints.Count - 1); Invalidate(); }
                else if (_drawing) { _drawing = false; Invalidate(); }
                else if ((CurrentTool is PcbTool.Zone or PcbTool.RuleArea) && _zonePolygon.Count > 0) { _zonePolygon.Clear(); Invalidate(); }
                else { CurrentTool = PcbTool.Select; _pendingFp = null; Invalidate(); }
                return;
            }

            if (e.Button != MouseButtons.Left) return;
            ClearCrossProbe();

            switch (CurrentTool)
            {
                case PcbTool.Select:
                    _bomFootprintFocus = false;
                    ClearNetHighlight();
                    if (_zoomArea)
                    {
                        BeginSelectionBox(e.Location);
                        break;
                    }
                    bool forceBox = (ModifierKeys & Keys.Shift) != 0;
                    var hit = forceBox ? null : PickItem(_vt.ToWorld(e.Location), (ModifierKeys & Keys.Alt) != 0, preferField: true);
                    if (hit is PcbPad pad && ModifierKeys == Keys.None &&
                        OwnerOf(pad) is { Selected: true, Locked: false } selectedFootprint)
                    {
                        BeginFootprintMove(selectedFootprint, e.Location, pad);
                        break;
                    }
                    if (!forceBox) SelectItem(hit);
                    if (forceBox || hit == null)
                    {
                        BeginSelectionBox(e.Location);
                        _shiftClickNet = forceBox ? NetAtTrack(_vt.ToWorld(e.Location)) : null;
                    }
                    else if (hit is PcbText { Selected: true, Locked: false, FootprintField: "reference" or "value" } field &&
                        OwnerOf(field) is { Locked: false } owner && (ModifierKeys & Keys.Control) == 0)
                    {
                        _movingField = field;
                        _movingFieldOwner = owner;
                        _fieldStart = field.At;
                        _moveStart = e.Location;
                        Capture = true;
                    }
                    else if (hit is PcbTrack { Selected: true, Locked: false } track &&
                        (ModifierKeys & Keys.Control) == 0)
                    {
                        _trackDrag = new PcbTrackDrag(Board, track, _vt.ToWorld(e.Location), 7f / _vt.Scale);
                        _moveStart = e.Location;
                        Capture = true;
                    }
                    else if (hit is PcbFootprint { Selected: true, Locked: false } footprint)
                        BeginFootprintMove(footprint, e.Location);
                    break;

                case PcbTool.Delete:
                    var removable = PickItem(_vt.ToWorld(e.Location), false);
                    if (removable != null && !removable.Locked && OwnerOf(removable) == null)
                    {
                        Board.Remove(removable);
                        ClearSelection();
                        RecordEdit();
                    }
                    break;

                case PcbTool.Track:
                    if (!_drawing && ClickedRoutingTrack(e.Location) is { } clicked)
                    {
                        if (clicked.Layer != ActiveLayer) SetRoutingLayer(clicked.Layer);
                        StartRoute(e.Location, clicked.Target.At, clicked.Target);
                    }
                    else if (!PcbLayerInfo.IsCopper(ActiveLayer) || !IsLayerVisible(ActiveLayer))
                    {
                        StatusChanged?.Invoke(this, "트랙을 그릴 동박 레이어를 선택하세요.");
                    }
                    else if (!_drawing)
                    {
                        var target = RoutingEndpoint(e.Location);
                        StartRoute(e.Location, target?.At ?? worldPt, target);
                    }
                    else if (e.Clicks < 2) PlaceRoute(e.Location, finish: false);
                    break;

                case PcbTool.Via:
                    var viaPosition = RoutingEndpoint(e.Location);
                    var placedVia = NewToolbarVia(viaPosition?.At ?? worldPt, viaPosition?.Net ?? "");
                    if (placedVia == null) break;
                    Board.Add(placedVia);
                    RecordEdit();
                    Invalidate();
                    break;

                case PcbTool.RuleArea:
                case PcbTool.Zone:
                    if (_zonePolygon.Count == 0 || _zonePolygon[^1] != worldPt) _zonePolygon.Add(worldPt);
                    _drawCursor = worldPt;
                    Invalidate();
                    break;

                case PcbTool.GraphicArc:
                case PcbTool.GraphicRectangle:
                case PcbTool.GraphicPolygon:
                case PcbTool.GraphicBezier:
                    AppendPlacementPoint(worldPt);
                    break;
                case PcbTool.DrillOrigin:
                case PcbTool.GridOrigin:
                    ChangePlacementOrigin(CurrentTool == PcbTool.GridOrigin, _vt.ToWorld(e.Location));
                    SetTool(PcbTool.Select);
                    break;

                case PcbTool.Outline:
                    if (!_drawing)
                    {
                        _drawStart = _drawCursor = worldPt;
                        _drawing = true;
                        StatusChanged?.Invoke(this, "외곽선의 반대편 모서리를 클릭하세요.");
                    }
                    else if (_drawStart.X != worldPt.X && _drawStart.Y != worldPt.Y)
                    {
                        PcbPoint[] corners = [_drawStart, new(worldPt.X, _drawStart.Y),
                            worldPt, new(_drawStart.X, worldPt.Y)];
                        for (int i = 0; i < corners.Length; i++)
                            Board.Add(new PcbGraphicLine { Start = corners[i], End = corners[(i + 1) % corners.Length],
                                Width = 0.05f, Layer = PcbLayer.EdgeCuts });
                        _drawing = false;
                        RecordEdit();
                    }
                    Invalidate();
                    break;

                case PcbTool.Text:
                    using (var text = new InputDialog("PCB에 표시할 텍스트"))
                    {
                        if (text.ShowDialog(this) != DialogResult.OK || string.IsNullOrWhiteSpace(text.InputText)) break;
                        Board.Add(PcbBoardSettings.CreateText(Board, ActiveLayer, worldPt, text.InputText));
                        RecordEdit();
                        Invalidate();
                    }
                    break;

                case PcbTool.GraphicLine:
                    if (!_drawing) { _drawing = true; _drawStart = worldPt; }
                    else
                    {
                        if (_drawStart.DistanceTo(worldPt) > 0.001f)
                        {
                            Board.Add(new PcbGraphicLine { Start = _drawStart, End = worldPt, Layer = ActiveLayer,
                                Width = PcbBoardSettings.GraphicWidth(Board, ActiveLayer) });
                            RecordEdit();
                        }
                        _drawStart = worldPt;
                        Invalidate();
                    }
                    break;

                case PcbTool.GraphicCircle:
                    if (!_drawing) { _drawing = true; _drawStart = worldPt; }
                    else
                    {
                        float r = _drawStart.DistanceTo(worldPt);
                        if (r <= .001f) break;
                        Board.Add(new PcbGraphicCircle { Center = _drawStart, Radius = r, Layer = ActiveLayer, Width = PcbBoardSettings.GraphicWidth(Board, ActiveLayer) });
                        _drawing = false;
                        RecordEdit();
                        Invalidate();
                    }
                    break;

                case PcbTool.Footprint:
                    if (_pendingFp != null)
                    {
                        var fp = PcbFootprintLibrary.Clone(_pendingFp);
                        foreach (var newPad in fp.Pads) newPad.Net = "";
                        fp.MoveTo(worldPt);
                        string prefix = new string(fp.Reference.TakeWhile(char.IsLetter).ToArray());
                        if (prefix.Length == 0 || prefix == "REF") prefix = "U";
                        int index = 1;
                        while (Board.Footprints.Any(f => f.Reference == $"{prefix}{index}")) index++;
                        fp.Reference = $"{prefix}{index}";
                        Board.Add(fp);
                        RecordEdit();
                        Invalidate();
                    }
                    break;
            }
        }

        private void OnMouseDoubleClick(object? s, MouseEventArgs e)
        {
            if (CurrentTool == PcbTool.Select && e.Button == MouseButtons.Left)
            {
                CancelSelectionBox();
                CancelFootprintMove();
                CancelTrackMove();
                var hit = PickItem(_vt.ToWorld(e.Location), (ModifierKeys & Keys.Alt) != 0,
                    preferField: true, preferActiveLayer: true);
                if (hit == null) return;
                if (_selected.Count != 1 || _selected[0] != hit)
                {
                    ClearSelection();
                    hit.Selected = true;
                    _selected.Add(hit);
                    NotifySelection();
                }
                EditSelectedProperties();
            }
            else if (CurrentTool == PcbTool.Track && _drawing)
            {
                FinishRouteByDoubleClick(e.Location);
            }
            else if (e.Button == MouseButtons.Left && CurrentTool is PcbTool.Zone or PcbTool.RuleArea)
                FinishPlacementZone();
            else if (e.Button == MouseButtons.Left && CurrentTool == PcbTool.GraphicPolygon)
                FinishPlacementPath("gr_poly", _placementPoints);
        }

        private void OnMouseMove(object? s, MouseEventArgs e)
        {
            if (_panButton != MouseButtons.None)
            {
                float dx = e.X - _panStart.X, dy = e.Y - _panStart.Y;
                var threshold = SystemInformation.DragSize;
                if (!_panning && Math.Abs(dx) < Math.Max(1, threshold.Width / 2) &&
                    Math.Abs(dy) < Math.Max(1, threshold.Height / 2)) return;
                _panning = true;
                _fitOnResize = false;
                _vt.OffsetX = _panOX + dx;
                _vt.OffsetY = _panOY + dy;
                _boardFrame.Navigating(RefreshAfterNavigation, dragging: true);
                InvalidateRouteOverlay();
                return;
            }

            if (_boardFrame.IsNavigating) return;
            if (_roi.Active)
            {
                _roi.Update(e.Location);
                InvalidateRouteOverlay();
                return;
            }
            var worldPt = SnapToGrid(_vt.ToWorld(e.Location));
            if (_placementPoints.Count > 0 || _zonePolygon.Count > 0)
            {
                _drawCursor = worldPt;
                Invalidate();
            }
            CursorMoved?.Invoke(this, worldPt);
            if (_trackDrag != null)
            {
                var delta = SnapToGrid(_vt.ToWorld(e.Location) - _vt.ToWorld(_moveStart), relative: true);
                _trackDrag.Update(delta);
                StatusChanged?.Invoke(this, _trackDrag.Error ?? "배선 이동 · 연결 유지 · Esc 취소");
                Invalidate();
                return;
            }
            if (_movingField != null && _movingFieldOwner != null)
            {
                var delta = SnapToGrid(_vt.ToWorld(e.Location) - _vt.ToWorld(_moveStart), relative: true);
                _movingField.At = _fieldStart + RotatePoint(delta, _movingFieldOwner.Angle);
                Invalidate();
                return;
            }

            if (_movingFootprint != null)
            {
                if (_footprintClickedPad != null)
                {
                    var threshold = SystemInformation.DragSize;
                    if (Math.Abs(e.X - _moveStart.X) < Math.Max(1, threshold.Width / 2) &&
                        Math.Abs(e.Y - _moveStart.Y) < Math.Max(1, threshold.Height / 2)) return;
                    _footprintClickedPad = null;
                }
                var delta = SnapToGrid(_vt.ToWorld(e.Location) - _vt.ToWorld(_moveStart), relative: true);
                var next = _footprintOrigin + delta;
                if (next == _movingFootprint.At) return;
                if (_movingRatsnest == null)
                {
                    if (ObjectAppearance.Shown(PcbObjectKind.Ratsnest) && RatsnestMode != RatsnestMode.None && !Isolating)
                        _ratsnest ??= PcbRatsnest.Build(Board);
                    _movingRatsnest = new PcbRatsnest.FootprintMove(Board, _movingFootprint);
                }
                _movingFootprint.MoveTo(next);
                Invalidate();
                return;
            }
            if (_drawing && CurrentTool == PcbTool.Track)
            {
                QueueRoutePreview(e.Location);
                return;
            }
            _routeTarget = CurrentTool == PcbTool.Track ? RoutingEndpoint(e.Location) : null;
            _drawCursor = _routeTarget is { Compatible: true } target ? target.At : worldPt;
            if (_routeTarget is { } hint)
                StatusChanged?.Invoke(this, hint.Compatible
                    ? $"{hint.Name} · {(hint.Net.Length > 0 ? hint.Net : "넷 미지정")} · 클릭으로 연결"
                    : $"{hint.Name} · 다른 넷 ({hint.Net})");

            if (_drawing || CurrentTool is PcbTool.Track or PcbTool.Zone or PcbTool.Footprint)
                Invalidate();
        }

        private void OnMouseUp(object? s, MouseEventArgs e)
        {
            if (e.Button == _panButton && _panButton != MouseButtons.None)
            {
                OnMouseMove(s, e);
                bool moved = _panning;
                _panButton = MouseButtons.None;
                _panning = false;
                Capture = false;
                if (moved) _boardFrame.FinishNavigation();
                if (CurrentTool == PcbTool.Track && _drawing)
                {
                    if (!moved && e.Button == MouseButtons.Right)
                        BeginInvoke(() =>
                        {
                            if (CurrentTool == PcbTool.Track && _drawing) ShowRouteMenu(e.Location);
                        });
                }
                return;
            }

            if (e.Button == MouseButtons.Left && _roi.Active)
            {
                FinishSelectionBox(e.Location);
                return;
            }

            if (e.Button == MouseButtons.Left && _trackDrag != null)
            {
                OnMouseMove(s, e);
                var drag = _trackDrag;
                _trackDrag = null;
                Capture = false;
                if (drag.Error == null && drag.PreviewTracks != null)
                {
                    _selected.AddRange(drag.Commit());
                    RecordEdit();
                    NotifySelection();
                }
                Invalidate();
                return;
            }

            if (e.Button == MouseButtons.Left && _movingField != null)
            {
                OnMouseMove(s, e);
                bool changed = _movingField.At != _fieldStart;
                _movingField = null;
                _movingFieldOwner = null;
                Capture = false;
                if (changed) RecordEdit();
                NotifySelection();
                return;
            }

            if (e.Button == MouseButtons.Left && _movingFootprint != null)
            {
                OnMouseMove(s, e);
                bool changed = _movingFootprint.At != _footprintOrigin;
                var clickedPad = _footprintClickedPad;
                _movingFootprint = null;
                _footprintClickedPad = null;
                _movingRatsnest = null;
                Capture = false;
                if (changed) RecordEdit();
                else Invalidate();
                if (clickedPad != null) SelectItem(clickedPad);
                else NotifySelection();
            }
        }

        private void ClearSelection()
        {
            _bomFootprintFocus = false;
            ClearCrossProbe();
            foreach (var item in _selected) item.Selected = false;
            _selected.Clear();
            NotifySelection();
        }

        public void SelectAllItems()
        {
            ClearSelection();
            foreach (var item in PickableItems())
            {
                item.Selected = true;
                _selected.Add(item);
            }
            NotifySelection();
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
            _shiftClickNet = null;
            Capture = false;
            Invalidate();
        }

        private void FinishSelectionBox(Point end)
        {
            _roi.Update(end);
            if (!_roi.Dragged && _shiftClickNet is { } net)
            {
                CancelSelectionBox();
                HighlightNet(net);
                return;
            }
            if (_zoomArea)
            {
                var first = _vt.ToWorld(_roi.Start);
                var second = _vt.ToWorld(end);
                bool dragged = _roi.Dragged;
                _zoomArea = false;
                CancelSelectionBox();
                if (dragged) FitPcbBounds(CanvasSelection.Area(new(first.X, first.Y), new(second.X, second.Y)));
                return;
            }
            if (!_roi.Additive) ClearSelection();
            if (_roi.Dragged)
            {
                var a = _vt.ToWorld(_roi.Start);
                var b = _vt.ToWorld(end);
                var area = CanvasSelection.Area(new(a.X, a.Y), new(b.X, b.Y));
                foreach (var item in PickableItems())
                {
                    bool matches = !_roi.Crossing ? area.Contains(SelectionBounds(item)) : item is PcbTrack line
                        ? TrackCrosses(area, line)
                        : CanvasSelection.Intersects(area, SelectionBounds(item));
                    if (!matches || _selected.Contains(item)) continue;
                    item.Selected = true;
                    _selected.Add(item);
                }
            }
            CancelSelectionBox();
            StatusChanged?.Invoke(this, $"{_selected.Count}개 선택 · Delete로 삭제");
            NotifySelection();
        }

        private static bool TrackCrosses(RectangleF area, PcbTrack track)
        {
            area.Inflate(track.Width / 2, track.Width / 2);
            IReadOnlyList<PcbPoint> points = track.ArcVertices ?? [track.Start, track.End];
            return Enumerable.Range(1, points.Count - 1).Any(i => CanvasSelection.CrossesSegment(area,
                new(points[i - 1].X, points[i - 1].Y), new(points[i].X, points[i].Y)));
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            if (!Capture)
            {
                bool moved = _panning;
                _panButton = MouseButtons.None;
                _panning = false;
                if (moved) _boardFrame.FinishNavigation();
            }
            if (!Capture)
            {
                CancelSelectionBox();
                CancelFootprintMove();
                CancelTrackMove();
            }
        }

        private void CancelTrackMove()
        {
            if (_trackDrag == null) return;
            _trackDrag = null;
            Capture = false;
            Invalidate();
        }

        private void BeginFootprintMove(PcbFootprint footprint, Point position, PcbPad? clickedPad = null)
        {
            _movingFootprint = footprint;
            _footprintClickedPad = clickedPad;
            _footprintOrigin = footprint.At;
            _moveStart = position;
            Capture = true;
        }

        private void CancelFootprintMove()
        {
            if (_movingField != null)
            {
                _movingField.At = _fieldStart;
                _movingField = null;
                _movingFieldOwner = null;
                Capture = false;
                Invalidate();
            }
            if (_movingFootprint == null) return;
            _movingFootprint.MoveTo(_footprintOrigin);
            _movingFootprint = null;
            _footprintClickedPad = null;
            _movingRatsnest = null;
            Capture = false;
            Invalidate();
        }

        private RoutingObjects? _routingObjects;

        private sealed class RoutingObjects
        {
            internal readonly PcbSpatialIndex<(PcbFootprint Footprint, PcbPad Pad, PcbPoint Center)> Pads = new();
            internal readonly PcbSpatialIndex<PcbVia> Vias = new();
            internal readonly PcbSpatialIndex<PcbTrack> Tracks = new();

            internal RoutingObjects(PcbBoard board)
            {
                foreach (var footprint in board.Footprints)
                    foreach (var pad in footprint.Pads)
                    {
                        var center = footprint.PadPosition(pad);
                        float reach = (pad.Size.Width + pad.Size.Height) / 2;
                        Pads.Add(new(center.X - reach, center.Y - reach, 2 * reach, 2 * reach), (footprint, pad, center));
                    }
                foreach (var via in board.Vias) Vias.Add(new(via.At.X, via.At.Y, 0, 0), via);
                foreach (var track in board.Tracks) Tracks.Add(track.BoundingBox, track);
            }
        }

        private RoutingTarget? RoutingEndpoint(Point location, PcbLayer? targetLayer = null)
        {
            var layer = targetLayer ?? ActiveLayer;
            if (!PcbLayerInfo.IsCopper(layer) || (targetLayer == null && !IsLayerVisible(layer))) return null;
            var raw = _vt.ToWorld(location);
            float tolerance = 10f / _vt.Scale;
            var search = new RectangleF(raw.X - tolerance, raw.Y - tolerance, tolerance * 2, tolerance * 2);
            var objects = _routingObjects ??= new RoutingObjects(Board);
            (PcbPoint At, string Net, string? Name, float Distance) closest = (default, "", null, float.PositiveInfinity);
            float closestCenter = float.PositiveInfinity;
            foreach (var (fp, pad, center) in objects.Pads.Query(search))
                {
                    if (!pad.HasCopper(layer, fp.Layer)) continue;
                    var delta = raw - center;
                    float reach = (pad.Size.Width + pad.Size.Height) / 2 + tolerance;
                    if (Math.Abs(delta.X) > reach || Math.Abs(delta.Y) > reach) continue;
                    var (sine, cosine) = MathF.SinCos(pad.Angle * MathF.PI / 180f);
                    float x = delta.X * cosine - delta.Y * sine;
                    float y = delta.X * sine + delta.Y * cosine;
                    float dx = Math.Max(0, Math.Abs(x) - pad.Size.Width / 2);
                    float dy = Math.Max(0, Math.Abs(y) - pad.Size.Height / 2);
                    float distance = MathF.Sqrt(dx * dx + dy * dy);
                    float centerDistance = center.DistanceTo(raw);
                    if (!Better(distance, centerDistance, pad.Net)) continue;
                    closest = (center, pad.Net, $"{fp.Reference} 패드 {pad.Number}", distance);
                    closestCenter = centerDistance;
                }
            foreach (var via in objects.Vias.Query(search))
                if (via.ConnectsLayer(layer)) CheckEndpoint(via.At, via.Net, "비아");
            var tracks = objects.Tracks.Query(search).Where(track => track.Layer == layer && !_routeSegments.Contains(track)).ToArray();
            foreach (var track in tracks)
            {
                CheckEndpoint(track.Start, track.Net, "트랙 끝점");
                CheckEndpoint(track.End, track.Net, "트랙 끝점");
            }
            if (closest.Name == null)
            {
                foreach (var track in tracks.Where(item => item.HitTest(raw, tolerance / 2)))
                {
                    var path = track.ArcVertices ?? [track.Start, track.End];
                    for (int index = 1; index < path.Count; index++)
                    {
                        var a = path[index - 1];
                        var direction = path[index] - a;
                        var offset = raw - a;
                        float length = direction.X * direction.X + direction.Y * direction.Y;
                        if (length <= 0) continue;
                        float t = Math.Clamp((offset.X * direction.X + offset.Y * direction.Y) / length, 0, 1);
                        var projected = a + new PcbPoint(t * direction.X, t * direction.Y);
                        float distance = projected.DistanceTo(raw);
                        if (distance <= tolerance / 2 && (closest.Name == null || distance < closest.Distance))
                            closest = (projected, track.Net, "트랙 구간", distance);
                    }
                }
            }
            return closest.Name == null ? null : new RoutingTarget(closest.At, closest.Net, closest.Name,
                !_drawing || _routeNet.Length == 0 || closest.Net.Length == 0 || _routeNet == closest.Net);

            bool Better(float distance, float center, string net) => distance <= tolerance &&
                (closest.Name == null || distance < closest.Distance ||
                 distance == closest.Distance && (center < closestCenter ||
                    center == closestCenter && net.Length > closest.Net.Length));

            void CheckEndpoint(PcbPoint at, string net, string name)
            {
                if (Math.Abs(at.X - raw.X) > tolerance || Math.Abs(at.Y - raw.Y) > tolerance) return;
                float distance = at.DistanceTo(raw);
                if (!Better(distance, distance, net)) return;
                closest = (at, net, name, distance);
                closestCenter = distance;
            }
        }

        private void OnKeyDown(object? s, KeyEventArgs e)
        {
            if (ProcessRouteKey(e.KeyData)) { e.SuppressKeyPress = true; return; }
            switch (e.KeyCode)
            {
                case Keys.Escape:
                    ClearCrossProbe();
                    ClearNetHighlight();
                    _zoomArea = false;
                    CancelSelectionBox();
                    CancelFootprintMove();
                    CancelTrackMove();
                    _drawing = false; _zonePolygon.Clear(); _placementPoints.Clear(); CurrentTool = PcbTool.Select;
                    _pendingFp = null; ClearSelection();
                    StatusChanged?.Invoke(this, "선택 모드"); Invalidate();
                    break;
                case Keys.B when !e.Control && !_drawing && CurrentTool is PcbTool.Select or PcbTool.Track:
                    FillZones(); e.SuppressKeyPress = true; break;
                case Keys.E when !e.Control && CurrentTool == PcbTool.Select:
                    EditSelectedProperties(); e.SuppressKeyPress = true; break;
                case Keys.Delete:
                    DeleteSelected(); break;
                case Keys.Space:
                    RotateSelectionOrRoute();
                    e.SuppressKeyPress = true;
                    break;
                case Keys.F:
                    ZoomFit(); break;
                case Keys.G:
                    SetObjectVisibility(PcbObjectKind.Grid, !ShowGrid); break;
                case Keys.X when !e.Control:
                    // X: 트랙 그리기
                    CurrentTool = PcbTool.Track;
                    StatusChanged?.Invoke(this, "트랙 그리기  |  클릭: 웨이포인트, 더블클릭: 끝, Esc: 취소");
                    break;
                case Keys.V when !e.Control:
                    CurrentTool = PcbTool.Via; break;
            }
        }

        // ════════════════════════════════════════════════
        // Actions
        // ════════════════════════════════════════════════
        internal void RotateSelectionOrRoute()
        {
            CancelFootprintMove();
            CancelTrackMove();
            if (_drawing && CurrentTool == PcbTool.Track)
            {
                SwitchRoutePosture();
            }
            else if (_pendingFp != null)
            {
                CanvasRotation.Rotate(_pendingFp, _pendingFp.At);
            }
            else if (_trackDrag == null && _selected.Count > 0)
            {
                var box = _selected.Select(item => item.BoundingBox).Aggregate(RectangleF.Union);
                var center = new PcbPoint(box.Left + box.Width / 2, box.Top + box.Height / 2);
                var pivot = _selected.Count == 1 ? _selected[0] switch
                {
                    PcbFootprint footprint => footprint.At, PcbVia via => via.At,
                    PcbGraphicCircle circle => circle.Center, PcbText text => text.At, _ => center
                } : center;
                foreach (var item in _selected.Where(item => !item.Locked && OwnerOf(item) == null))
                    CanvasRotation.Rotate(item, pivot);
                NotifySelection();
                RecordEdit();
            }
            Invalidate();
        }

        private void SelectItem(PcbItem? hit)
        {
            if (hit != null)
            {
                bool toggle = (ModifierKeys & Keys.Control) != 0;
                if (!toggle && !_selected.Contains(hit)) ClearSelection();
                if (toggle && _selected.Remove(hit)) hit.Selected = false;
                else if (!_selected.Contains(hit)) { hit.Selected = true; _selected.Add(hit); }
                StatusChanged?.Invoke(this, hit switch
                {
                    PcbTrack t     => $"[트랙] Net={t.Net}  Width={t.Width}mm  Layer={PcbLayerInfo.Name(t.Layer)}",
                    PcbVia v       => $"[비아] Net={v.Net}  Drill={v.Drill}mm  Size={v.Size}mm",
                    PcbFootprint f => $"[풋프린트] {f.Reference} ({f.LibId})  Pads={f.Pads.Count}",
                    PcbPad pad     => $"[패드] {OwnerOf(pad)?.Reference} · {pad.Number} · {pad.Net}",
                    PcbZone z      => $"[존] Net={z.Net}  Layer={PcbLayerInfo.Name(z.Layer)}",
                    _              => hit.GetType().Name
                });
            }
            else StatusChanged?.Invoke(this, "선택 모드");
            NotifySelection();
        }

        private PcbPoint SnapToGrid(PcbPoint w, bool relative = false)
        {
            if (!SnapEnabled || !float.IsFinite(SnapMm) || SnapMm <= 0) return w;
            float g = SnapMm;
            var origin = relative ? default : GridPlacementOrigin;
            return new PcbPoint(origin.X + MathF.Round((w.X - origin.X) / g) * g,
                origin.Y + MathF.Round((w.Y - origin.Y) / g) * g);
        }

        // ── 샘플 보드 로드
        public void LoadSample()
        {
            ResetInteraction();
            Board = new PcbBoard { Title = "Sample PCB", Company = "GREEN-ENCO" };

            // 보드 외곽선 (Edge.Cuts)
            void Edge(float x1, float y1, float x2, float y2) =>
                Board.Add(new PcbGraphicLine { Start = new(x1, y1), End = new(x2, y2),
                    Layer = PcbLayer.EdgeCuts, Width = 0.05f });
            Edge( 5,  5, 95,  5); Edge(95,  5, 95, 75);
            Edge(95, 75,  5, 75); Edge( 5, 75,  5,  5);

            // 풋프린트 배치
            var r0603 = PcbFootprintLibrary.Get("Resistor_SMD:R_0603");
            if (r0603 != null) { r0603.At = new(20, 20); r0603.Reference = "R1"; r0603.Value = "10kΩ"; Board.Add(r0603); }

            var c0603 = PcbFootprintLibrary.Get("Capacitor_SMD:C_0603");
            if (c0603 != null) { c0603.At = new(30, 20); c0603.Reference = "C1"; c0603.Value = "100nF"; Board.Add(c0603); }

            var sop8 = PcbFootprintLibrary.Get("Package_SO:SOIC-8_3.9x4.9mm_P1.27mm");
            if (sop8 != null) { sop8.At = new(50, 40); sop8.Reference = "U1"; sop8.Value = "LM358"; Board.Add(sop8); }

            var hdr = PcbFootprintLibrary.Get("Connector_PinHeader_2.54mm:PinHeader_1x04_P2.54mm_Vertical");
            if (hdr != null) { hdr.At = new(80, 20); hdr.Reference = "J1"; hdr.Value = "Conn4"; Board.Add(hdr); }

            var usb = PcbFootprintLibrary.Get("Connector_USB:USB_Micro-B_Amphenol_10118194");
            if (usb != null) { usb.At = new(50, 70); usb.Reference = "J2"; usb.Value = "USB"; Board.Add(usb); }

            // 트랙
            Board.Add(new PcbTrack { Start = new(18.6f, 20), End = new(28.5f, 20), Layer = PcbLayer.FCu, Width = 0.25f, Net = "NET1" });
            Board.Add(new PcbTrack { Start = new(31.5f, 20), End = new(45f, 20),   Layer = PcbLayer.FCu, Width = 0.25f, Net = "NET1" });
            Board.Add(new PcbTrack { Start = new(45f, 20),   End = new(45f, 40),   Layer = PcbLayer.FCu, Width = 0.25f, Net = "NET1" });

            // 비아
            Board.Add(new PcbVia { At = new(45, 40), Size = 0.8f, Drill = 0.4f, Net = "NET1" });

            // 존 (GND)
            var gndZone = new PcbZone
            {
                Net    = "GND",
                Layer  = PcbLayer.BCu,
                Filled = true
            };
            gndZone.Polygon.AddRange(new[] {
                new PcbPoint(5, 5), new PcbPoint(95, 5),
                new PcbPoint(95, 75), new PcbPoint(5, 75) });
            Board.Add(gndZone);

            // 실크 텍스트
            Board.Add(new PcbText { Text = "GREEN-ENCO KiCad Designer", At = new(10, 72), Layer = PcbLayer.FSilkS, Size = 1.5f });

            DocumentHistory.For(Board);
            Invalidate();
        }
    }
}




