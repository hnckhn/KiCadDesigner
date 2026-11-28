using KiCadDesigner.PCB;

namespace KiCadDesigner.Controls;

public partial class PcbCanvas
{
    private readonly CanvasFrame<(float Scale, float X, float Y, PcbLayer Layer)> _boardFrame = new();
    private bool _invalidatingRouteOverlay;
    private Bitmap? _netNamesFrame;
    private bool _netNamesDirty = true;
    private (float Scale, float X, float Y, int Dpi) _netNamesView;
    protected override bool IsCanvasNavigating => _boardFrame.IsNavigating;

    protected override void OnInvalidated(InvalidateEventArgs e)
    {
        if (!_invalidatingRouteOverlay)
        {
            _boardFrame.Invalidate();
            _netNamesDirty = true;
        }
        base.OnInvalidated(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _boardFrame.Dispose();
            _netNamesFrame?.Dispose();
            _routePreviewTimer?.Dispose();
        }
        base.Dispose(disposing);
    }

    private void PaintNetNames(Graphics target)
    {
        if (!ShowNetNames || Width <= 0 || Height <= 0) return;
        if (_boardFrame.IsNavigating)
        {
            if (_netNamesDirty) return;
            target.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            foreach (var track in _visibleNetNameTracks)
                DrawNetName(target, track, ClientRectangle);
            return;
        }
        if (_netNamesFrame == null || _netNamesFrame.Size != ClientSize)
        {
            _netNamesFrame?.Dispose();
            _netNamesFrame = new Bitmap(Width, Height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            _netNamesDirty = true;
        }
        var view = (_vt.Scale, _vt.OffsetX, _vt.OffsetY, DeviceDpi);
        if (_netNamesDirty || _netNamesView != view)
        {
            using var graphics = Graphics.FromImage(_netNamesFrame);
            graphics.Clear(Color.Transparent);
            graphics.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            RenderNetNames(graphics);
            _netNamesView = view;
            _netNamesDirty = false;
        }
        target.DrawImageUnscaled(_netNamesFrame, 0, 0);
    }

    protected override void OnPaintBackground(PaintEventArgs pevent) { }

    private void InvalidateRouteOverlay()
    {
        _invalidatingRouteOverlay = true;
        try { Invalidate(); }
        finally { _invalidatingRouteOverlay = false; }
    }

    private void PaintBoardScene(Graphics graphics)
    {
        if (Width <= 0 || Height <= 0) return;
        _boardFrame.Draw(graphics, ClientSize, (_vt.Scale, _vt.OffsetX, _vt.OffsetY, ActiveLayer),
            (_vt.Scale, _vt.OffsetX, _vt.OffsetY), (target, size, margin, resolution) =>
            {
                var exact = (_vt.Scale, _vt.OffsetX, _vt.OffsetY);
                _vt.Scale = exact.Scale * resolution;
                _vt.OffsetX = exact.OffsetX * resolution + margin.X;
                _vt.OffsetY = exact.OffsetY * resolution + margin.Y;
                try { RenderBoardScene(target, new Rectangle(Point.Empty, size)); }
                finally { (_vt.Scale, _vt.OffsetX, _vt.OffsetY) = exact; }
            }, this, CanvasColors.Get("PCB", Theme.BgCanvas));
    }

    private void RenderBoardScene(Graphics graphics, Rectangle renderArea)
    {
        graphics.Clear(CanvasColors.Get("PCB", Theme.BgCanvas));
        if (ObjectAppearance.Shown(PcbObjectKind.Sheet))
        {
            var page = _vt.RectToScreen(PageBounds);
            using var paper = new SolidBrush(CanvasColors.Get("PCB", CanvasColors.Paper));
            using var edge = new Pen(CanvasColors.PageEdge);
            graphics.FillRectangle(paper, page);
            graphics.DrawRectangle(edge, page.X, page.Y, page.Width, page.Height);
        }

        _vt.Palette = LayerAppearance;
        _vt.ActiveLayer = ActiveLayer;
        _vt.CopperStack = Board.CopperStack();
        _vt.MaskMargin = Board.MaskMargin;
        _vt.PasteMargin = Board.PasteMargin;
        _vt.PasteRatio = Board.PasteRatio;
        _vt.FrontViasTented = Board.FrontViasTented;
        _vt.BackViasTented = Board.BackViasTented;
        if (ShowGrid && _vt.Scale > 3f) DrawGrid(graphics, renderArea.Size);
        DrawBoard(graphics, renderArea);
    }
}
