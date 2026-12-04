using System.Runtime.InteropServices;
using FlyScreen.Linux.Environment;

namespace FlyScreen.Linux.ScreenExtend;

/// <summary>X11 抓屏：XGetImage 读根窗口区域，软件叠光标，JPEG 编码。</summary>
internal static class X11ScreenCapture
{
    public readonly record struct Frame(byte[] Jpeg, int Width, int Height);
    public readonly record struct RawFrame(byte[] Bgra, int Width, int Height, int Stride);

    private const string LibX11 = "libX11.so.6";
    private const string LibXfixes = "libXfixes.so.3";
    private const ulong AllPlanes = 0xFFFFFFFFFFFFFFFFUL;
    private const int ZPixmap = 2;

    public static bool IsAvailable
    {
        get
        {
            if (!LinuxRuntimeEnvironment.IsLinux) return false;
            if (string.IsNullOrWhiteSpace(LinuxRuntimeEnvironment.Display)) return false;
            try
            {
                var dpy = XOpenDisplay(IntPtr.Zero);
                if (dpy == IntPtr.Zero) return false;
                XCloseDisplay(dpy);
                return true;
            }
            catch
            {
                return false;
            }
        }
    }

    public static IReadOnlyList<LinuxDisplayRect> ListMonitors()
    {
        if (!LinuxRuntimeEnvironment.IsLinux) return [];
        IntPtr dpy = IntPtr.Zero;
        try
        {
            dpy = XOpenDisplay(IntPtr.Zero);
            if (dpy == IntPtr.Zero) return [];

            var screen = XDefaultScreen(dpy);
            var rootW = XDisplayWidth(dpy, screen);
            var rootH = XDisplayHeight(dpy, screen);
            if (TryXinerama(dpy, out var list) && list.Count > 0)
                return list;

            return
            [
                new LinuxDisplayRect(0, 0, Math.Max(1, rootW), Math.Max(1, rootH), true, "Screen-0")
            ];
        }
        catch
        {
            return [];
        }
        finally
        {
            if (dpy != IntPtr.Zero)
            {
                try { XCloseDisplay(dpy); } catch { /* ignore */ }
            }
        }
    }

    public static Frame? Capture(LinuxDisplayRect monitor, int jpegQuality, int maxEdge, bool drawCursor)
    {
        var raw = CaptureBgra(monitor, maxEdge, drawCursor);
        if (raw == null) return null;
        var jpeg = LinuxJpeg.EncodeBgra(raw.Value.Bgra, raw.Value.Width, raw.Value.Height, raw.Value.Stride,
            jpegQuality, maxEdge: 0);
        return jpeg is { Length: > 0 }
            ? new Frame(jpeg, raw.Value.Width, raw.Value.Height)
            : null;
    }

    public static RawFrame? CaptureBgra(LinuxDisplayRect monitor, int maxEdge, bool drawCursor)
    {
        if (!LinuxRuntimeEnvironment.IsLinux) return null;
        if (monitor.Width <= 0 || monitor.Height <= 0) return null;

        IntPtr dpy = IntPtr.Zero;
        IntPtr image = IntPtr.Zero;
        try
        {
            dpy = XOpenDisplay(IntPtr.Zero);
            if (dpy == IntPtr.Zero) return null;

            var root = XDefaultRootWindow(dpy);
            image = XGetImage(dpy, root, monitor.X, monitor.Y,
                (uint)monitor.Width, (uint)monitor.Height, AllPlanes, ZPixmap);
            if (image == IntPtr.Zero) return null;

            var xi = Marshal.PtrToStructure<XImage>(image);
            if (xi.width <= 0 || xi.height <= 0 || xi.data == IntPtr.Zero || xi.bits_per_pixel < 24)
                return null;

            var stride = xi.bytes_per_line;
            var bgra = new byte[stride * xi.height];
            Marshal.Copy(xi.data, bgra, 0, bgra.Length);

            if (xi.bits_per_pixel == 24)
                bgra = Expand24To32(bgra, xi.width, xi.height, stride, out stride);
            else if (xi.byte_order == 0 /* MSBFirst */)
                SwapRgb(bgra, xi.width, xi.height, stride);

            if (drawCursor)
                TryOverlayCursor(dpy, bgra, xi.width, xi.height, stride, monitor);

            var scaled = LinuxJpeg.ScaleBgra(bgra, xi.width, xi.height, stride, maxEdge);
            return scaled == null
                ? null
                : new RawFrame(scaled.Value.Bgra, scaled.Value.Width, scaled.Value.Height, scaled.Value.Stride);
        }
        catch
        {
            return null;
        }
        finally
        {
            if (image != IntPtr.Zero)
            {
                try { XDestroyImage(image); } catch { /* ignore */ }
            }

            if (dpy != IntPtr.Zero)
            {
                try { XCloseDisplay(dpy); } catch { /* ignore */ }
            }
        }
    }

    private static bool TryXinerama(IntPtr dpy, out List<LinuxDisplayRect> list)
    {
        list = [];
        try
        {
            if (XineramaQueryExtension(dpy, out _, out _) == 0) return false;
            if (XineramaIsActive(dpy) == 0) return false;
            var screens = XineramaQueryScreens(dpy, out var count);
            if (screens == IntPtr.Zero || count <= 0) return false;
            try
            {
                var size = Marshal.SizeOf<XineramaScreenInfo>();
                for (var i = 0; i < count; i++)
                {
                    var info = Marshal.PtrToStructure<XineramaScreenInfo>(screens + i * size);
                    list.Add(new LinuxDisplayRect(
                        info.x_org, info.y_org,
                        Math.Max(1, (int)info.width), Math.Max(1, (int)info.height),
                        i == 0,
                        $"Screen-{i}"));
                }

                return list.Count > 0;
            }
            finally
            {
                XFree(screens);
            }
        }
        catch
        {
            list = [];
            return false;
        }
    }

    private static void TryOverlayCursor(
        IntPtr dpy, byte[] bgra, int width, int height, int stride, LinuxDisplayRect monitor)
    {
        try
        {
            var root = XDefaultRootWindow(dpy);
            if (XQueryPointer(dpy, root, out _, out _, out var rootX, out var rootY,
                    out _, out _, out _) == 0)
                return;

            var cx = rootX - monitor.X;
            var cy = rootY - monitor.Y;
            if ((uint)cx >= (uint)width || (uint)cy >= (uint)height) return;

            if (TryOverlayXFixesCursor(dpy, bgra, width, height, stride, cx, cy))
                return;

            DrawArrowFallback(bgra, width, height, stride, cx, cy);
        }
        catch
        {
            /* ignore */
        }
    }

    private static bool TryOverlayXFixesCursor(
        IntPtr dpy, byte[] bgra, int width, int height, int stride, int hotX, int hotY)
    {
        try
        {
            var imgPtr = XFixesGetCursorImage(dpy);
            if (imgPtr == IntPtr.Zero) return false;
            try
            {
                var ci = Marshal.PtrToStructure<XFixesCursorImage>(imgPtr);
                if (ci.width <= 0 || ci.height <= 0 || ci.pixels == IntPtr.Zero) return false;

                var destX = hotX - ci.xhot;
                var destY = hotY - ci.yhot;
                for (var row = 0; row < ci.height; row++)
                {
                    var dy = destY + row;
                    if ((uint)dy >= (uint)height) continue;
                    for (var col = 0; col < ci.width; col++)
                    {
                        var dx = destX + col;
                        if ((uint)dx >= (uint)width) continue;
                        var argb = unchecked((ulong)Marshal.ReadInt64(ci.pixels, (row * ci.width + col) * sizeof(long)));
                        var a = (byte)((argb >> 24) & 0xFF);
                        if (a == 0) continue;
                        var r = (byte)((argb >> 16) & 0xFF);
                        var g = (byte)((argb >> 8) & 0xFF);
                        var b = (byte)(argb & 0xFF);
                        var i = dy * stride + dx * 4;
                        if (a == 255)
                        {
                            bgra[i] = b;
                            bgra[i + 1] = g;
                            bgra[i + 2] = r;
                            bgra[i + 3] = 255;
                        }
                        else
                        {
                            var na = a / 255f;
                            bgra[i] = (byte)(b * na + bgra[i] * (1 - na));
                            bgra[i + 1] = (byte)(g * na + bgra[i + 1] * (1 - na));
                            bgra[i + 2] = (byte)(r * na + bgra[i + 2] * (1 - na));
                            bgra[i + 3] = 255;
                        }
                    }
                }

                return true;
            }
            finally
            {
                XFree(imgPtr);
            }
        }
        catch
        {
            return false;
        }
    }

    private static void DrawArrowFallback(byte[] bgra, int width, int height, int stride, int x, int y)
    {
        // 与 Android VirtualCursorOverlay 类似的箭头路径（约 12×20）
        ReadOnlySpan<(int X, int Y)> tip =
        [
            (0, 0), (0, 17), (4, 13), (7, 20), (10, 18), (7, 11), (12, 11)
        ];
        FillPolygon(bgra, width, height, stride, x, y, tip, 255, 255, 255);
        // 描边
        for (var i = 0; i < tip.Length; i++)
        {
            var a = tip[i];
            var b = tip[(i + 1) % tip.Length];
            DrawLine(bgra, width, height, stride, x + a.X, y + a.Y, x + b.X, y + b.Y, 20, 20, 20);
        }
    }

    private static void FillPolygon(
        byte[] bgra, int width, int height, int stride, int ox, int oy,
        ReadOnlySpan<(int X, int Y)> pts, byte r, byte g, byte b)
    {
        var minY = int.MaxValue;
        var maxY = int.MinValue;
        foreach (var p in pts)
        {
            minY = Math.Min(minY, p.Y);
            maxY = Math.Max(maxY, p.Y);
        }

        for (var y = minY; y <= maxY; y++)
        {
            var nodes = new List<int>();
            for (var i = 0; i < pts.Length; i++)
            {
                var p1 = pts[i];
                var p2 = pts[(i + 1) % pts.Length];
                if ((p1.Y < y && p2.Y >= y) || (p2.Y < y && p1.Y >= y))
                {
                    var t = (y - p1.Y) / (double)(p2.Y - p1.Y);
                    nodes.Add(p1.X + (int)Math.Round(t * (p2.X - p1.X)));
                }
            }

            nodes.Sort();
            for (var i = 0; i + 1 < nodes.Count; i += 2)
            {
                var x0 = nodes[i];
                var x1 = nodes[i + 1];
                for (var x = x0; x <= x1; x++)
                    Put(bgra, width, height, stride, ox + x, oy + y, r, g, b);
            }
        }
    }

    private static void DrawLine(
        byte[] bgra, int width, int height, int stride, int x0, int y0, int x1, int y1, byte r, byte g, byte b)
    {
        var dx = Math.Abs(x1 - x0);
        var dy = Math.Abs(y1 - y0);
        var sx = x0 < x1 ? 1 : -1;
        var sy = y0 < y1 ? 1 : -1;
        var err = dx - dy;
        while (true)
        {
            Put(bgra, width, height, stride, x0, y0, r, g, b);
            if (x0 == x1 && y0 == y1) break;
            var e2 = 2 * err;
            if (e2 > -dy) { err -= dy; x0 += sx; }
            if (e2 < dx) { err += dx; y0 += sy; }
        }
    }

    private static void Put(byte[] bgra, int width, int height, int stride, int x, int y, byte r, byte g, byte b)
    {
        if ((uint)x >= (uint)width || (uint)y >= (uint)height) return;
        var i = y * stride + x * 4;
        bgra[i] = b;
        bgra[i + 1] = g;
        bgra[i + 2] = r;
        bgra[i + 3] = 255;
    }

    private static byte[] Expand24To32(byte[] src, int width, int height, int srcStride, out int stride)
    {
        stride = width * 4;
        var dst = new byte[stride * height];
        for (var y = 0; y < height; y++)
        {
            var so = y * srcStride;
            var dout = y * stride;
            for (var x = 0; x < width; x++)
            {
                dst[dout + x * 4] = src[so + x * 3];
                dst[dout + x * 4 + 1] = src[so + x * 3 + 1];
                dst[dout + x * 4 + 2] = src[so + x * 3 + 2];
                dst[dout + x * 4 + 3] = 255;
            }
        }

        return dst;
    }

    private static void SwapRgb(byte[] bgra, int width, int height, int stride)
    {
        for (var y = 0; y < height; y++)
        {
            var row = y * stride;
            for (var x = 0; x < width; x++)
            {
                var i = row + x * 4;
                (bgra[i], bgra[i + 2]) = (bgra[i + 2], bgra[i]);
            }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct XImage
    {
        public int width;
        public int height;
        public int xoffset;
        public int format;
        public IntPtr data;
        public int byte_order;
        public int bitmap_unit;
        public int bitmap_bit_order;
        public int bitmap_pad;
        public int depth;
        public int bytes_per_line;
        public int bits_per_pixel;
        public ulong red_mask;
        public ulong green_mask;
        public ulong blue_mask;
        public IntPtr obdata;
        // 函数指针表省略：XDestroyImage 走库导出即可
        public IntPtr f_create_image;
        public IntPtr f_destroy_image;
        public IntPtr f_get_pixel;
        public IntPtr f_put_pixel;
        public IntPtr f_sub_image;
        public IntPtr f_add_pixel;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct XineramaScreenInfo
    {
        public int screen_number;
        public short x_org;
        public short y_org;
        public short width;
        public short height;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct XFixesCursorImage
    {
        public short x;
        public short y;
        public ushort width;
        public ushort height;
        public ushort xhot;
        public ushort yhot;
        public ulong cursor_serial;
        public IntPtr pixels;
        public IntPtr atom;
        public IntPtr name;
    }

    [DllImport(LibX11)] private static extern IntPtr XOpenDisplay(IntPtr display);
    [DllImport(LibX11)] private static extern int XCloseDisplay(IntPtr display);
    [DllImport(LibX11)] private static extern int XDefaultScreen(IntPtr display);
    [DllImport(LibX11)] private static extern IntPtr XDefaultRootWindow(IntPtr display);
    [DllImport(LibX11)] private static extern int XDisplayWidth(IntPtr display, int screen);
    [DllImport(LibX11)] private static extern int XDisplayHeight(IntPtr display, int screen);
    [DllImport(LibX11)] private static extern int XFree(IntPtr data);
    [DllImport(LibX11)]
    private static extern IntPtr XGetImage(IntPtr display, IntPtr drawable, int x, int y,
        uint width, uint height, ulong planeMask, int format);
    [DllImport(LibX11)] private static extern int XDestroyImage(IntPtr image);
    [DllImport(LibX11)]
    private static extern int XQueryPointer(
        IntPtr display, IntPtr window,
        out IntPtr rootReturn, out IntPtr childReturn,
        out int rootX, out int rootY,
        out int winX, out int winY,
        out int mask);

    [DllImport("libXinerama.so.1")]
    private static extern int XineramaQueryExtension(IntPtr display, out int eventBase, out int errorBase);
    [DllImport("libXinerama.so.1")]
    private static extern int XineramaIsActive(IntPtr display);
    [DllImport("libXinerama.so.1")]
    private static extern IntPtr XineramaQueryScreens(IntPtr display, out int number);

    [DllImport(LibXfixes)]
    private static extern IntPtr XFixesGetCursorImage(IntPtr display);
}
