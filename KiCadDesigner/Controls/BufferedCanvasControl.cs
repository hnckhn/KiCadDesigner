using System.Runtime.InteropServices;

namespace KiCadDesigner.Controls;

public abstract class BufferedCanvasControl : Control
{
    private OpenGlCanvasPresenter? _presenter;
    private Bitmap? _scene;
    private RectangleF _source;
    private Color _background;
    private bool _navigationPresentation;
    private bool _showNavigationOverlay;
    private long _sceneRevision;

    protected bool DrawingGpuOverlay { get; private set; }
    protected virtual bool IsCanvasNavigating => false;
    internal bool Accelerated => _presenter != null;

    protected override CreateParams CreateParams
    {
        get
        {
            var parameters = base.CreateParams;
            parameters.ClassStyle |= 0x20; // CS_OWNDC for WGL.
            return parameters;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        if (!DesignMode && DesignerSettings.Current.Accelerated &&
            Environment.GetEnvironmentVariable("KICADDESIGNER_SOFTWARE_CANVAS") != "1")
            _presenter = OpenGlCanvasPresenter.Create(Handle);
    }

    internal void RefreshRenderer()
    {
        if (IsHandleCreated) RecreateHandle();
        Invalidate();
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        _presenter?.Dispose();
        _presenter = null;
        base.OnHandleDestroyed(e);
    }

    internal bool StageCanvasScene(Bitmap scene, long revision, RectangleF source, Color background, bool navigating)
    {
        if (!DrawingGpuOverlay) return false;
        _scene = scene;
        _sceneRevision = revision;
        _source = source;
        _background = background;
        _navigationPresentation = navigating;
        return true;
    }

    protected void BeginNavigationOverlay(Graphics graphics)
    {
        if (!DrawingGpuOverlay || _showNavigationOverlay) return;
        graphics.Clear(Color.Transparent);
        _showNavigationOverlay = true;
    }

    internal static RectangleF MapViewport(RectangleF source, RectangleF visible, Size viewport) => new(
        (visible.X - source.X) * viewport.Width / source.Width,
        (visible.Y - source.Y) * viewport.Height / source.Height,
        visible.Width * viewport.Width / source.Width, visible.Height * viewport.Height / source.Height);

    protected override void WndProc(ref Message m)
    {
        const int WmPaint = 0x000F;
        if (m.Msg == WmPaint && m.WParam == 0 && _presenter != null && ClientSize.Width > 0 && ClientSize.Height > 0)
        {
            if (PaintAccelerated(_presenter))
            {
                ValidateRect(m.HWnd, 0);
                m.Result = 0;
                return;
            }
            _presenter.Dispose();
            _presenter = null;
        }
        base.WndProc(ref m);
    }

    private bool PaintAccelerated(OpenGlCanvasPresenter presenter)
    {
        Bitmap overlay = presenter.Overlay(ClientSize, DeviceDpi);
        DrawingGpuOverlay = true;
        try
        {
            using (var graphics = Graphics.FromImage(overlay))
            using (var args = new PaintEventArgs(graphics, ClientRectangle))
            {
                if (!IsCanvasNavigating) graphics.Clear(Color.Transparent);
                OnPaint(args);
            }
            return _scene != null && presenter.Present(_scene, _sceneRevision, _source, ClientSize,
                _background, _navigationPresentation && !_showNavigationOverlay ? null : overlay);
        }
        finally
        {
            DrawingGpuOverlay = false;
            _showNavigationOverlay = false;
            _scene = null;
        }
    }

    [DllImport("user32")] private static extern bool ValidateRect(nint window, nint rectangle);
}
