using System.Drawing.Drawing2D;
using KiCadDesigner.PCB;

namespace KiCadDesigner.PCB
{
    internal readonly record struct ViaHoleTreatment(bool? Filled, bool? Capped, bool? FrontPlugged, bool? BackPlugged,
        bool? FrontCovered = null, bool? BackCovered = null)
    {
        internal bool IsCovered(bool back, ViaHoleTreatment fallback) =>
            (Capped ?? fallback.Capped) == true ||
            (back ? BackCovered ?? fallback.BackCovered : FrontCovered ?? fallback.FrontCovered) == true;

        internal bool IsClosed(bool back, ViaHoleTreatment fallback) =>
            (Filled ?? fallback.Filled) == true || (Capped ?? fallback.Capped) == true ||
            (back ? BackPlugged ?? fallback.BackPlugged : FrontPlugged ?? fallback.FrontPlugged) == true;
    }
}

namespace KiCadDesigner.Controls
{
    public partial class PcbCanvas
    {
        private static readonly Color TreatedViaInk = Color.FromArgb(235, 190, 48);
        private static readonly Color ThroughViaInk = Color.FromArgb(246, 231, 175);
        private string? _holeSetup;
        private ViaHoleTreatment _defaultHoleTreatment;

        private void DrawBoardHoles(Graphics graphics, PcbViewTransform paint, RectangleF viewport,
            PcbFootprint[] footprints, PcbVia[] vias, PcbLayer[] copperLayers)
        {
            if (copperLayers.Length == 0) return;
            if (_holeSetup != Board.NativeSetup)
            {
                _holeSetup = Board.NativeSetup;
                _defaultHoleTreatment = PcbFileIo.ReadBoardViaHoleTreatment(_holeSetup);
            }

            bool back = paint.ActiveLayer == PcbLayer.BCu ||
                paint.ActiveLayer != PcbLayer.FCu && BottomView;
            using var gold = new SolidBrush(TreatedViaInk);
            using var through = new SolidBrush(ThroughViaInk);
            using var viaEdge = new Pen(Color.White, 1.15f);
            using var open = new SolidBrush(CanvasColors.Get("PCB", Theme.BgCanvas));
            using var rim = new Pen(gold.Color, 1.3f);
            using var quietGold = new SolidBrush(Color.FromArgb(255 * BackgroundObjectOpacity / 100, gold.Color));
            using var quietThrough = new SolidBrush(Color.FromArgb(255 * BackgroundObjectOpacity / 100, through.Color));
            using var quietRim = new Pen(quietGold.Color, rim.Width);
            using var quietViaEdge = new Pen(Color.FromArgb(255 * BackgroundObjectOpacity / 100, viaEdge.Color), viaEdge.Width);
            foreach (var via in vias)
            {
                if (via.Drill <= 0 || !copperLayers.Any(via.ConnectsLayer)) continue;
                var center = paint.ToScreen(via.At);
                float diameter = Math.Max(1, via.Drill * paint.Scale);
                var rect = new RectangleF(center.X - diameter / 2, center.Y - diameter / 2, diameter, diameter);
                bool closed = via.HoleTreatment.IsClosed(back, _defaultHoleTreatment);
                bool outerSide = via.ConnectsLayer(back ? PcbLayer.BCu : PcbLayer.FCu);
                bool quiet = _bomFootprintFocus && !via.Selected;
                if (outerSide && via.HoleTreatment.IsCovered(back, _defaultHoleTreatment))
                {
                    float covered = Math.Max(diameter, via.Size * paint.Scale);
                    graphics.FillEllipse(quiet ? quietGold : gold, center.X - covered / 2, center.Y - covered / 2, covered, covered);
                }
                bool throughVia = via.ViaKind.Length == 0;
                graphics.FillEllipse(closed ? (quiet ? quietGold : gold) : throughVia ? (quiet ? quietThrough : through) : open, rect);
                graphics.DrawEllipse(throughVia || closed ? (quiet ? quietViaEdge : viaEdge) : (quiet ? quietRim : rim), rect);
            }

            foreach (var footprint in footprints)
                foreach (var pad in footprint.Pads)
                {
                    if (pad.Type == PadType.SMD || pad.Drill <= 0 || !ObjectVisible(pad) ||
                        Isolating && !footprint.Selected && !ShownBySelection(pad)) continue;
                    if (pad.Type != PadType.NPTH && !copperLayers.Any(layer => pad.HasCopper(layer, footprint.Layer))) continue;
                    if (pad.Type == PadType.NPTH && !pad.VisibleOnTechnicalLayer(footprint.Layer, IsLayerVisible) &&
                        !IsLayerVisible(footprint.Layer)) continue;
                    var center = footprint.PadPosition(pad) + RotatePoint(pad.DrillOffset, -pad.Angle);
                    float w = Math.Max(1, pad.Drill * paint.Scale);
                    float h = Math.Max(1, (pad.DrillHeight > 0 ? pad.DrillHeight : pad.Drill) * paint.Scale);
                    float reach = Math.Max(w, h) / paint.Scale;
                    if (!PcbCopperShape.Overlaps(viewport, new(center.X, center.Y, 0, 0), reach)) continue;

                    var screen = paint.ToScreen(center);
                    var holeRim = _bomFootprintFocus && !footprint.Selected && !pad.Selected ? quietRim : rim;
                    if (Math.Abs(w - h) < .01f)
                    {
                        var circle = new RectangleF(screen.X - w / 2, screen.Y - h / 2, w, h);
                        graphics.FillEllipse(open, circle);
                        if (pad.Type != PadType.NPTH) graphics.DrawEllipse(holeRim, circle);
                        continue;
                    }
                    var transform = graphics.Save();
                    graphics.TranslateTransform(screen.X, screen.Y);
                    graphics.RotateTransform(-pad.Angle);
                    var rect = new RectangleF(-w / 2, -h / 2, w, h);
                    using var hole = new GraphicsPath();
                    if (w > h)
                    {
                        hole.AddArc(rect.Left, rect.Top, h, h, 90, 180);
                        hole.AddArc(rect.Right - h, rect.Top, h, h, 270, 180);
                    }
                    else
                    {
                        hole.AddArc(rect.Left, rect.Top, w, w, 180, 180);
                        hole.AddArc(rect.Left, rect.Bottom - w, w, w, 0, 180);
                    }
                    hole.CloseFigure();
                    graphics.FillPath(open, hole);
                    if (pad.Type != PadType.NPTH) graphics.DrawPath(holeRim, hole);
                    graphics.Restore(transform);
                }
        }
    }
}
