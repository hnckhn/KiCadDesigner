using System.Drawing.Imaging;
using System.Drawing.Drawing2D;

namespace KiCadDesigner.Controls;

// Retain the last full scene while the camera moves. Tool overlays use the live camera.
internal sealed class CanvasFrame<TView> : IDisposable where TView : struct, IEquatable<TView>
{
    private Bitmap? _bitmap;
    private TView _view;
    private (float Scale, float X, float Y) _camera;
    private Point _margin;
    private bool _dirty = true;
    internal bool IsNavigating { get; private set; }
    private long _sceneRevision;
    private System.Windows.Forms.Timer? _navigationTimer;
    private Action? _finishNavigation;

    internal void Invalidate() => _dirty = true;

    internal void Navigating(Action redraw, bool dragging = false)
    {
        IsNavigating = true;
        _finishNavigation = redraw;
        _navigationTimer?.Stop();
        if (dragging) return;
        if (_navigationTimer == null)
        {
            _navigationTimer = new System.Windows.Forms.Timer { Interval = 120 };
            _navigationTimer.Tick += (_, _) => FinishNavigation();
        }
        _navigationTimer.Start();
    }

    internal void FinishNavigation()
    {
        _navigationTimer?.Stop();
        IsNavigating = false;
        var finish = _finishNavigation;
        _finishNavigation = null;
        finish?.Invoke();
    }

    internal void Draw(Graphics target, Size size, TView view, (float Scale, float X, float Y) camera,
        Action<Graphics, Size, Point, float> render, BufferedCanvasControl? surface = null, Color background = default)
    {
        RectangleF Source()
        {
            float zoom = camera.Scale / _camera.Scale;
            return new RectangleF(_margin.X + _camera.X - camera.X / zoom,
                _margin.Y + _camera.Y - camera.Y / zoom, size.Width / zoom, size.Height / zoom);
        }

        if (IsNavigating && _bitmap != null)
        {
            var source = Source();
            if (source.Left >= 0 && source.Top >= 0 && source.Right <= _bitmap.Width && source.Bottom <= _bitmap.Height)
            {
                Present(target, size, source, surface, background);
                return;
            }
        }
        // Refill an exposed edge with a wider, lower-resolution scene so subsequent
        // input can keep moving the texture without rendering on every event.
        float resolution = IsNavigating ? .5f : 1f;
        var padding = new Point(Math.Min(size.Width / 4, 256), Math.Min(size.Height / 4, 256));
        var expanded = new Size(size.Width + padding.X * 2, size.Height + padding.Y * 2);
        var margin = IsNavigating
            ? new Point((int)((expanded.Width - size.Width * resolution) / 2),
                (int)((expanded.Height - size.Height * resolution) / 2))
            : padding;
        if (_bitmap == null || _bitmap.Size != expanded ||
            _bitmap.HorizontalResolution != target.DpiX || _bitmap.VerticalResolution != target.DpiY)
        {
            _bitmap?.Dispose();
            _bitmap = new Bitmap(expanded.Width, expanded.Height, PixelFormat.Format32bppPArgb);
            _bitmap.SetResolution(target.DpiX, target.DpiY);
            _dirty = true;
        }
        if (_dirty || !_view.Equals(view) || IsNavigating || _camera.Scale != camera.Scale)
        {
            using var graphics = Graphics.FromImage(_bitmap);
            graphics.SmoothingMode = target.SmoothingMode;
            graphics.TextRenderingHint = target.TextRenderingHint;
            render(graphics, expanded, margin, resolution);
            _sceneRevision++;
            _view = view;
            _camera = (camera.Scale * resolution, camera.X * resolution, camera.Y * resolution);
            _margin = margin;
            _dirty = false;
        }
        Present(target, size, IsNavigating ? Source() : new Rectangle(margin, size), surface, background);
    }

    private void Present(Graphics target, Size size, RectangleF source, BufferedCanvasControl? surface, Color background)
    {
        if (surface?.StageCanvasScene(_bitmap!, _sceneRevision, source, background, IsNavigating) == true) return;
        var clipped = RectangleF.Intersect(source, new Rectangle(Point.Empty, _bitmap!.Size));
        if (clipped != source) target.Clear(background);
        if (clipped.IsEmpty) return;
        if (source.Width == size.Width && source.Height == size.Height &&
            source.X == MathF.Truncate(source.X) && source.Y == MathF.Truncate(source.Y))
        {
            target.DrawImageUnscaled(_bitmap!, -(int)source.X, -(int)source.Y);
            return;
        }

        var state = target.Save();
        try
        {
            target.InterpolationMode = InterpolationMode.NearestNeighbor;
            target.PixelOffsetMode = PixelOffsetMode.Half;
            target.DrawImage(_bitmap!, BufferedCanvasControl.MapViewport(source, clipped, size), clipped, GraphicsUnit.Pixel);
        }
        finally { target.Restore(state); }
    }

    public void Dispose()
    {
        _navigationTimer?.Dispose();
        _navigationTimer = null;
        _bitmap?.Dispose();
        _bitmap = null;
    }
}
