using System.Runtime.InteropServices;

namespace KiCadDesigner.Controls;

internal sealed class ThemedScrollBar : NativeWindow
{
    private const int HorizontalStyle = 0x00100000;
    private const int VerticalStyle = 0x00200000;
    private const int ClientBar = -4;
    private const int VerticalBar = -5;
    private const int HorizontalBar = -6;
    private readonly bool _standalone;
    private readonly bool _vertical;

    private ThemedScrollBar(Control control)
    {
        _standalone = control is ScrollBar;
        _vertical = control is VScrollBar;
        control.HandleCreated += (_, _) => AssignHandle(control.Handle);
        control.HandleDestroyed += (_, _) => ReleaseHandle();
        if (control.IsHandleCreated) AssignHandle(control.Handle);
    }

    internal static void Attach(Control control)
    {
        if (control is ScrollableControl or TextBoxBase or TreeView or ListView or ScrollBar)
            _ = new ThemedScrollBar(control);
    }

    internal static void RefreshFrame(Control control)
    {
        const uint invalidateFrameAndChildren = 0x0001 | 0x0400 | 0x0080;
        if (control.IsHandleCreated)
            RedrawWindow(control.Handle, IntPtr.Zero, IntPtr.Zero, invalidateFrameAndChildren);
    }

    protected override void WndProc(ref Message message)
    {
        base.WndProc(ref message);
        if (SystemInformation.HighContrast || Handle == IntPtr.Zero) return;
        // Scrollbar painting can occur on client paint, non-client paint or during native input.
        if (message.Msg is not (0x000F or 0x0085 or 0x0114 or 0x0115 or 0x0200 or 0x00A0
            or 0x0201 or 0x0202 or 0x00A1 or 0x00A2 or 0x02A2 or 0x02A3)) return;

        if (message.Msg == 0x0200 && !_standalone) return;
        int style = GetWindowLong(Handle, -16);
        if (!_standalone && (style & (VerticalStyle | HorizontalStyle)) == 0) return;
        if (!GetWindowRect(Handle, out var window)) return;
        var dc = GetWindowDC(Handle);
        if (dc == IntPtr.Zero) return;
        try
        {
            using var graphics = Graphics.FromHdc(dc);
            if (_standalone) DrawBar(graphics, window, ClientBar, _vertical);
            else
            {
                var vertical = (style & VerticalStyle) != 0 ? DrawBar(graphics, window, VerticalBar, true) : Rectangle.Empty;
                var horizontal = (style & HorizontalStyle) != 0 ? DrawBar(graphics, window, HorizontalBar, false) : Rectangle.Empty;
                if (!vertical.IsEmpty && !horizontal.IsEmpty)
                {
                    using var background = new SolidBrush(Theme.BgSecondary);
                    graphics.FillRectangle(background, vertical.X, horizontal.Y, vertical.Width, horizontal.Height);
                }
            }
        }
        finally { ReleaseDC(Handle, dc); }
    }

    private Rectangle DrawBar(Graphics graphics, NativeRect window, int id, bool vertical)
    {
        const uint invisible = 0x8000;
        const uint unavailable = 0x1;
        var info = new ScrollInfo { Size = Marshal.SizeOf<ScrollInfo>() };
        if (!GetScrollBarInfo(Handle, id, ref info) || (info.BarState & invisible) != 0) return Rectangle.Empty;
        var bounds = Rectangle.FromLTRB(info.Bounds.Left - window.Left, info.Bounds.Top - window.Top,
            info.Bounds.Right - window.Left, info.Bounds.Bottom - window.Top);
        if (bounds.Width <= 0 || bounds.Height <= 0) return Rectangle.Empty;

        using var track = new SolidBrush(Theme.BgSecondary);
        using var thumb = new SolidBrush((info.ThumbState & 0x88) != 0 ? Theme.AccentPrimary : Theme.BorderStrong);
        using var arrow = new SolidBrush(Theme.TextMuted);
        graphics.FillRectangle(track, bounds);

        int length = vertical ? bounds.Height : bounds.Width;
        int breadth = vertical ? bounds.Width : bounds.Height;
        int button = Math.Clamp(info.LineButton, 0, length / 2);
        int first = Math.Clamp(info.ThumbTop, button, length - button);
        int last = Math.Clamp(info.ThumbBottom, first, length - button);
        if ((info.ThumbState & (invisible | unavailable)) == 0 && last > first && breadth > 4)
        {
            var grip = vertical
                ? new Rectangle(bounds.Left + 2, bounds.Top + first, bounds.Width - 4, last - first)
                : new Rectangle(bounds.Left + first, bounds.Top + 2, last - first, bounds.Height - 4);
            graphics.FillRectangle(thumb, grip);
        }

        if (button < 5) return bounds;
        DrawArrow(button / 2, -1);
        DrawArrow(length - (button + 1) / 2, 1);
        return bounds;

        void DrawArrow(int center, int direction)
        {
            int x = vertical ? bounds.Left + bounds.Width / 2 : bounds.Left + center;
            int y = vertical ? bounds.Top + center : bounds.Top + bounds.Height / 2;
            int radius = Math.Max(1, Math.Min(button, breadth) / 4);
            Point[] points = vertical
                ? [new(x - radius, y - direction), new(x + radius, y - direction), new(x, y + direction * radius)]
                : [new(x - direction, y - radius), new(x - direction, y + radius), new(x + direction * radius, y)];
            graphics.FillPolygon(arrow, points);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct ScrollInfo
    {
        public int Size;
        public NativeRect Bounds;
        public int LineButton, ThumbTop, ThumbBottom, Reserved;
        public uint BarState, FirstArrowState, FirstTrackState, ThumbState, LastTrackState, LastArrowState;
    }

    [DllImport("user32.dll")]
    private static extern bool RedrawWindow(IntPtr window, IntPtr updateRect, IntPtr updateRegion, uint flags);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern int GetWindowLong(IntPtr window, int index);
    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr window, out NativeRect rect);
    [DllImport("user32.dll")]
    private static extern IntPtr GetWindowDC(IntPtr window);
    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr window, IntPtr dc);
    [DllImport("user32.dll")]
    private static extern bool GetScrollBarInfo(IntPtr window, int objectId, ref ScrollInfo info);
}
