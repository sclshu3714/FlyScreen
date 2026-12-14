using System.Runtime.InteropServices;
using FlyScreen.Linux.Environment;
using FlyScreen.Linux.Helpers;

namespace FlyScreen.Linux.ScreenExtend;

/// <summary>
/// Host 源机隐私全屏遮盖（X11 override-redirect 置顶窗）。
/// <para>纯 Wayland 且无 XWayland 时无法创建全屏 X11 窗，Show/Hide 为 no-op。</para>
/// </summary>
public static class LinuxPrivacyHostShield
{
    private static readonly object Gate = new();
    private static IntPtr _display;
    private static IntPtr _window;
    private static IntPtr _gc;
    private static IntPtr _blankCursor;
    private static int _visible;
    private static int _appearance;

    /// <summary>0=渐变风景色 1=深黑；Show 前设置。</summary>
    public static int Appearance
    {
        get => Volatile.Read(ref _appearance);
        set => Interlocked.Exchange(ref _appearance, value == 1 ? 1 : 0);
    }

    public static void Show()
    {
        if (!LinuxRuntimeEnvironment.IsLinux) return;
        if (string.IsNullOrWhiteSpace(LinuxRuntimeEnvironment.Display))
            return; // Wayland-only：无法以 X11 全屏遮盖，见类注释
        Interlocked.Exchange(ref _visible, 1);
        lock (Gate)
        {
            try { CreateOrRaise(); }
            catch { /* ignore */ }
        }
    }

    public static void Hide()
    {
        if (!LinuxRuntimeEnvironment.IsLinux) return;
        Interlocked.Exchange(ref _visible, 0);
        lock (Gate)
        {
            try { DestroyWindow(); }
            catch { /* ignore */ }
        }
    }

    /// <summary>供 <see cref="FlyScreen.Services.ScreenExtend.ProjectionHostPrivacy"/>：隐藏后锁屏（不息屏）。</summary>
    public static void LockAfterHide()
    {
        Hide();
        ThreadPool.QueueUserWorkItem(_ =>
        {
            try { Thread.Sleep(120); } catch { /* ignore */ }
            try { LinuxScreenLock.TryLock(turnOffDisplay: false); }
            catch { /* ignore */ }
        });
    }

    private static void CreateOrRaise()
    {
        if (_window != IntPtr.Zero)
        {
            XMapRaised(_display, _window);
            XFlush(_display);
            return;
        }

        _display = XOpenDisplay(IntPtr.Zero);
        if (_display == IntPtr.Zero) return;

        var screen = XDefaultScreen(_display);
        var root = XDefaultRootWindow(_display);
        var w = XDisplayWidth(_display, screen);
        var h = XDisplayHeight(_display, screen);

        var deepBlack = Volatile.Read(ref _appearance) == 1;
        if (XAllocNamedColor(_display,
                XDefaultColormap(_display, screen),
                deepBlack ? "#000000" : "#0F172A",
                out var exact,
                out _) == 0)
        {
            exact = default;
            exact.pixel = 0;
        }

        var attrs = new XSetWindowAttributes
        {
            background_pixel = exact.pixel,
            colormap = XDefaultColormap(_display, screen),
            override_redirect = 1,
            event_mask = ExposureMask
        };
        const ulong mask = CWBackPixel | CWColormap | CWOverrideRedirect | CWEventMask;
        _window = XCreateWindow(
            _display, root, 0, 0, (uint)w, (uint)h, 0,
            CopyFromParent, InputOutput, CopyFromParent, mask, ref attrs);
        if (_window == IntPtr.Zero)
        {
            DestroyWindow();
            return;
        }

        _gc = XCreateGC(_display, _window, 0, IntPtr.Zero);
        if (deepBlack)
            DrawSolidBlack(_display, _window, _gc, w, h);
        else
            DrawGradient(_display, _window, _gc, w, h);
        XSetWindowBackgroundPixmap(_display, _window, IntPtr.Zero);
        try
        {
            // 1x1 空白光标：指针在隐私窗上不可见
            var px = XCreatePixmap(_display, _window, 1, 1, 1);
            var color = new XColor();
            _blankCursor = XCreatePixmapCursor(_display, px, px, ref color, ref color, 0, 0);
            if (px != IntPtr.Zero)
                try { XFreePixmap(_display, px); } catch { /* ignore */ }
            if (_blankCursor != IntPtr.Zero)
                XDefineCursor(_display, _window, _blankCursor);
        }
        catch { /* ignore */ }
        XMapRaised(_display, _window);
        XFlush(_display);
    }

    private static void DrawSolidBlack(IntPtr dpy, IntPtr win, IntPtr gc, int w, int h)
    {
        if (gc == IntPtr.Zero) return;
        XSetForeground(dpy, gc, 0);
        for (var y = 0; y < h; y++)
            XDrawLine(dpy, win, gc, 0, y, w, y);

        const string tip = "隐私屏保 · 远程投影进行中";
        XSetForeground(dpy, gc, 0xA0A0A8);
        XDrawString(dpy, win, gc, Math.Max(0, w / 2 - 140), (int)(h * 0.84), tip, tip.Length);
    }

    private static void DrawGradient(IntPtr dpy, IntPtr win, IntPtr gc, int w, int h)
    {
        if (gc == IntPtr.Zero) return;
        for (var y = 0; y < h; y++)
        {
            var t = h <= 1 ? 0.0 : y / (double)h;
            var r = (byte)(30 + t * 60);
            var g = (byte)(58 + t * 40);
            var b = (byte)(95 + t * 10);
            var pixel = (ulong)((r << 16) | (g << 8) | b);
            XSetForeground(dpy, gc, pixel);
            XDrawLine(dpy, win, gc, 0, y, w, y);
        }

        const string tip = "隐私屏保 · 远程投影进行中";
        XSetForeground(dpy, gc, 0xE8E8F0);
        XDrawString(dpy, win, gc, Math.Max(0, w / 2 - 140), (int)(h * 0.84), tip, tip.Length);
    }

    private static void DestroyWindow()
    {
        if (_window != IntPtr.Zero && _display != IntPtr.Zero)
        {
            try { XUndefineCursor(_display, _window); } catch { /* ignore */ }
        }
        if (_blankCursor != IntPtr.Zero && _display != IntPtr.Zero)
        {
            try { XFreeCursor(_display, _blankCursor); } catch { /* ignore */ }
            _blankCursor = IntPtr.Zero;
        }
        if (_gc != IntPtr.Zero)
        {
            try { XFreeGC(_display, _gc); } catch { /* ignore */ }
            _gc = IntPtr.Zero;
        }
        if (_window != IntPtr.Zero)
        {
            try
            {
                XDestroyWindow(_display, _window);
                XFlush(_display);
            }
            catch { /* ignore */ }
            _window = IntPtr.Zero;
        }
        if (_display != IntPtr.Zero)
        {
            try { XCloseDisplay(_display); } catch { /* ignore */ }
            _display = IntPtr.Zero;
        }
    }

    private const string LibX11 = "libX11.so.6";

    private const int CopyFromParent = 0;
    private const int InputOutput = 1;
    private const ulong CWBackPixel = 1 << 1;
    private const ulong CWColormap = 1 << 13;
    private const ulong CWOverrideRedirect = 1 << 9;
    private const ulong CWEventMask = 1 << 11;
    private const long ExposureMask = 0x8000;

    [StructLayout(LayoutKind.Sequential)]
    private struct XColor
    {
        public ulong pixel;
        public ushort red, green, blue;
        public byte flags;
        public byte pad;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct XSetWindowAttributes
    {
        public IntPtr background_pixmap;
        public ulong background_pixel;
        public IntPtr border_pixmap;
        public ulong border_pixel;
        public int bit_gravity;
        public int win_gravity;
        public int backing_store;
        public long backing_planes;
        public int backing_pixel;
        public int save_under;
        public long event_mask;
        public long do_not_propagate_mask;
        public int override_redirect;
        public IntPtr colormap;
        public IntPtr cursor;
    }

    [DllImport(LibX11)] private static extern IntPtr XOpenDisplay(IntPtr display);
    [DllImport(LibX11)] private static extern int XCloseDisplay(IntPtr display);
    [DllImport(LibX11)] private static extern int XDefaultScreen(IntPtr display);
    [DllImport(LibX11)] private static extern IntPtr XDefaultRootWindow(IntPtr display);
    [DllImport(LibX11)] private static extern int XDisplayWidth(IntPtr display, int screen);
    [DllImport(LibX11)] private static extern int XDisplayHeight(IntPtr display, int screen);
    [DllImport(LibX11)] private static extern IntPtr XDefaultColormap(IntPtr display, int screen);
    [DllImport(LibX11)] private static extern int XAllocNamedColor(
        IntPtr display, IntPtr colormap, string name, out XColor exact, out XColor screen);
    [DllImport(LibX11)]
    private static extern IntPtr XCreateWindow(
        IntPtr display, IntPtr parent, int x, int y, uint width, uint height,
        uint border_width, int depth, int klass, IntPtr visual, ulong valuemask, ref XSetWindowAttributes attributes);
    [DllImport(LibX11)] private static extern IntPtr XCreateGC(IntPtr display, IntPtr drawable, ulong mask, IntPtr values);
    [DllImport(LibX11)] private static extern int XFreeGC(IntPtr display, IntPtr gc);
    [DllImport(LibX11)] private static extern int XMapRaised(IntPtr display, IntPtr w);
    [DllImport(LibX11)] private static extern int XDestroyWindow(IntPtr display, IntPtr w);
    [DllImport(LibX11)] private static extern int XFlush(IntPtr display);
    [DllImport(LibX11)] private static extern int XSetForeground(IntPtr display, IntPtr gc, ulong foreground);
    [DllImport(LibX11)] private static extern int XDrawLine(IntPtr display, IntPtr d, IntPtr gc, int x1, int y1, int x2, int y2);
    [DllImport(LibX11)]
    private static extern int XDrawString(IntPtr display, IntPtr d, IntPtr gc, int x, int y, string text, int length);
    [DllImport(LibX11)] private static extern int XSetWindowBackgroundPixmap(IntPtr display, IntPtr w, IntPtr pixmap);
    [DllImport(LibX11)] private static extern IntPtr XCreatePixmap(IntPtr display, IntPtr d, uint width, uint height, uint depth);
    [DllImport(LibX11)] private static extern int XFreePixmap(IntPtr display, IntPtr pixmap);
    [DllImport(LibX11)]
    private static extern IntPtr XCreatePixmapCursor(
        IntPtr display, IntPtr source, IntPtr mask, ref XColor foreground, ref XColor background, uint x, uint y);
    [DllImport(LibX11)] private static extern int XFreeCursor(IntPtr display, IntPtr cursor);
    [DllImport(LibX11)] private static extern int XDefineCursor(IntPtr display, IntPtr w, IntPtr cursor);
    [DllImport(LibX11)] private static extern int XUndefineCursor(IntPtr display, IntPtr w);
}