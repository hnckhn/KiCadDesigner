using System.Runtime.InteropServices;
using System.Drawing.Imaging;

namespace KiCadDesigner.Controls;

// A compatibility OpenGL context presents the retained raster scene and a separate
// premultiplied overlay. The scene texture is uploaded only when its revision changes.
internal sealed class OpenGlCanvasPresenter : IDisposable
{
    private const uint Texture2D = 0x0DE1, Blend = 0x0BE2;
    private nint _window, _dc, _context;
    private uint _scene, _overlay;
    private Bitmap? _overlayPixels;
    private long _revision = -1;
    private Size _sceneSize, _overlaySize;
    private int _maxTextureSize;

    internal static OpenGlCanvasPresenter? Create(nint window)
    {
        var presenter = new OpenGlCanvasPresenter { _window = window, _dc = GetDC(window) };
        if (presenter.Initialize()) return presenter;
        presenter.Dispose();
        return null;
    }

    private bool Initialize()
    {
        if (_dc == 0) return false;
        var wanted = new PixelFormatDescriptor
        {
            Size = 40, Version = 1, Flags = 0x25, ColorBits = 32
        };
        int format = GetPixelFormat(_dc);
        if (format == 0) format = ChoosePixelFormat(_dc, ref wanted);
        if (format == 0 || DescribePixelFormat(_dc, format, 40, out var actual) == 0 ||
            (actual.Flags & 0x25) != 0x25 ||
            ((actual.Flags & 0x40) != 0 && (actual.Flags & 0x1000) == 0))
            return false;
        if (GetPixelFormat(_dc) == 0 && !SetPixelFormat(_dc, format, ref actual)) return false;
        _context = wglCreateContext(_dc);
        if (_context == 0) return false;
        var previous = (Dc: wglGetCurrentDC(), Context: wglGetCurrentContext());
        if (!wglMakeCurrent(_dc, _context)) return false;
        try
        {
            string? version = Marshal.PtrToStringAnsi(glGetString(0x1F02));
            if (string.IsNullOrEmpty(version) || version[0] < '2') return false;
            glGetIntegerv(0x0D33, out _maxTextureSize);
            glGenTextures(1, out _scene);
            glGenTextures(1, out _overlay);
            return _scene != 0 && _overlay != 0 && glGetError() == 0;
        }
        finally { wglMakeCurrent(previous.Dc, previous.Context); }
    }

    internal Bitmap Overlay(Size size, int dpi)
    {
        if (_overlayPixels?.Size != size || _overlayPixels.HorizontalResolution != dpi)
        {
            _overlayPixels?.Dispose();
            _overlayPixels = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppPArgb);
            _overlayPixels.SetResolution(dpi, dpi);
        }
        return _overlayPixels;
    }

    internal bool Present(Bitmap scene, long revision, RectangleF source, Size viewport, Color background, Bitmap? overlay)
    {
        if (Math.Max(scene.Width, scene.Height) > _maxTextureSize ||
            Math.Max(viewport.Width, viewport.Height) > _maxTextureSize) return false;
        var previous = (Dc: wglGetCurrentDC(), Context: wglGetCurrentContext());
        if (!wglMakeCurrent(_dc, _context)) return false;
        try
        {
            glViewport(0, 0, viewport.Width, viewport.Height);
            glEnable(Texture2D);
            glDisable(Blend);
            glBindTexture(Texture2D, _scene);
            if (_revision != revision || _sceneSize != scene.Size)
            {
                if (!Upload(scene, ref _sceneSize)) return false;
                _revision = revision;
            }
            var visible = RectangleF.Intersect(source, new Rectangle(Point.Empty, scene.Size));
            if (visible != source)
            {
                glClearColor(background.R / 255f, background.G / 255f, background.B / 255f, 1f);
                glClear(0x4000);
            }
            if (!visible.IsEmpty)
                Quad(visible, scene.Size, BufferedCanvasControl.MapViewport(source, visible, new Size(1, 1)));
            if (overlay != null)
            {
                glBindTexture(Texture2D, _overlay);
                if (!Upload(overlay, ref _overlaySize)) return false;
                glEnable(Blend);
                glBlendFunc(1, 0x0303); // ONE, ONE_MINUS_SRC_ALPHA for PArgb.
                Quad(new Rectangle(Point.Empty, overlay.Size), overlay.Size, new RectangleF(0, 0, 1, 1));
            }
            return glGetError() == 0 && SwapBuffers(_dc);
        }
        finally { wglMakeCurrent(previous.Dc, previous.Context); }
    }

    private static bool Upload(Bitmap bitmap, ref Size allocated)
    {
        var bounds = new Rectangle(Point.Empty, bitmap.Size);
        var data = bitmap.LockBits(bounds, ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
        try
        {
            if (data.Stride != bitmap.Width * 4) return false;
            const uint bgra = 0x80E1, unsignedByte = 0x1401;
            if (allocated == bitmap.Size)
                glTexSubImage2D(Texture2D, 0, 0, 0, bitmap.Width, bitmap.Height, bgra, unsignedByte, data.Scan0);
            else
            {
                glTexParameteri(Texture2D, 0x2801, 0x2600);
                glTexParameteri(Texture2D, 0x2800, 0x2600);
                glTexParameteri(Texture2D, 0x2802, 0x812F);
                glTexParameteri(Texture2D, 0x2803, 0x812F);
                glTexImage2D(Texture2D, 0, 0x8058, bitmap.Width, bitmap.Height, 0, bgra, unsignedByte, data.Scan0);
                allocated = bitmap.Size;
            }
            return glGetError() == 0;
        }
        finally { bitmap.UnlockBits(data); }
    }

    private static void Quad(RectangleF source, Size texture, RectangleF destination)
    {
        float left = source.Left / texture.Width, right = source.Right / texture.Width;
        float top = source.Top / texture.Height, bottom = source.Bottom / texture.Height;
        float x1 = destination.Left * 2 - 1, x2 = destination.Right * 2 - 1;
        float y1 = 1 - destination.Top * 2, y2 = 1 - destination.Bottom * 2;
        glBegin(0x0007);
        glTexCoord2f(left, top); glVertex2f(x1, y1);
        glTexCoord2f(right, top); glVertex2f(x2, y1);
        glTexCoord2f(right, bottom); glVertex2f(x2, y2);
        glTexCoord2f(left, bottom); glVertex2f(x1, y2);
        glEnd();
    }

    public void Dispose()
    {
        _overlayPixels?.Dispose();
        _overlayPixels = null;
        if (_context != 0) wglDeleteContext(_context);
        if (_dc != 0) ReleaseDC(_window, _dc);
        _context = _dc = 0;
    }

    [StructLayout(LayoutKind.Sequential, Size = 40)]
    private struct PixelFormatDescriptor
    {
        public ushort Size, Version;
        public uint Flags;
        public byte PixelType, ColorBits;
    }

    [DllImport("user32")] private static extern nint GetDC(nint window);
    [DllImport("user32")] private static extern int ReleaseDC(nint window, nint dc);
    [DllImport("gdi32")] private static extern int GetPixelFormat(nint dc);
    [DllImport("gdi32")] private static extern int ChoosePixelFormat(nint dc, ref PixelFormatDescriptor descriptor);
    [DllImport("gdi32")] private static extern int DescribePixelFormat(nint dc, int format, uint size, out PixelFormatDescriptor descriptor);
    [DllImport("gdi32")] private static extern bool SetPixelFormat(nint dc, int format, ref PixelFormatDescriptor descriptor);
    [DllImport("gdi32")] private static extern bool SwapBuffers(nint dc);
    [DllImport("opengl32")] private static extern nint wglCreateContext(nint dc);
    [DllImport("opengl32")] private static extern bool wglDeleteContext(nint context);
    [DllImport("opengl32")] private static extern bool wglMakeCurrent(nint dc, nint context);
    [DllImport("opengl32")] private static extern nint wglGetCurrentContext();
    [DllImport("opengl32")] private static extern nint wglGetCurrentDC();
    [DllImport("opengl32")] private static extern nint glGetString(uint name);
    [DllImport("opengl32")] private static extern void glGetIntegerv(uint name, out int value);
    [DllImport("opengl32")] private static extern uint glGetError();
    [DllImport("opengl32")] private static extern void glGenTextures(int count, out uint texture);
    [DllImport("opengl32")] private static extern void glBindTexture(uint target, uint texture);
    [DllImport("opengl32")] private static extern void glTexParameteri(uint target, uint name, int value);
    [DllImport("opengl32")] private static extern void glTexImage2D(uint target, int level, int internalFormat, int width,
        int height, int border, uint format, uint type, nint data);
    [DllImport("opengl32")] private static extern void glTexSubImage2D(uint target, int level, int x, int y, int width,
        int height, uint format, uint type, nint data);
    [DllImport("opengl32")] private static extern void glViewport(int x, int y, int width, int height);
    [DllImport("opengl32")] private static extern void glClearColor(float red, float green, float blue, float alpha);
    [DllImport("opengl32")] private static extern void glClear(uint mask);
    [DllImport("opengl32")] private static extern void glEnable(uint capability);
    [DllImport("opengl32")] private static extern void glDisable(uint capability);
    [DllImport("opengl32")] private static extern void glBlendFunc(uint source, uint destination);
    [DllImport("opengl32")] private static extern void glBegin(uint mode);
    [DllImport("opengl32")] private static extern void glEnd();
    [DllImport("opengl32")] private static extern void glTexCoord2f(float x, float y);
    [DllImport("opengl32")] private static extern void glVertex2f(float x, float y);
}
