using System.Runtime.InteropServices;
using System.Text;
using FlyScreen.Linux.Environment;

namespace FlyScreen.Linux.Input;

/// <summary>
/// Linux 贴边接收系统文件拖放。Avalonia 11.3 的 X11 后端不声明 XdndAware，
/// 不能靠 Overlay 从文件管理器拿到路径。
/// </summary>
internal sealed class LinuxXdndEdgeCapture : IDisposable
{
    private const int Strip = 14;
    private const int ClientMessage = 33;
    private const int SelectionNotify = 31;
    private const int XdndVersion = 5;

    private readonly Action<IReadOnlyList<string>, int> _offer;
    private readonly Func<bool> _isActive;
    private readonly Thread _thread;
    private readonly ManualResetEventSlim _ready = new(false);
    private volatile bool _stop;
    private volatile bool _hidden;
    private IntPtr _display;
    private IntPtr _root;
    private readonly List<StripWindow> _strips = [];
    private IntPtr _xdndAware;
    private IntPtr _xdndEnter;
    private IntPtr _xdndPosition;
    private IntPtr _xdndStatus;
    private IntPtr _xdndLeave;
    private IntPtr _xdndDrop;
    private IntPtr _xdndFinished;
    private IntPtr _xdndSelection;
    private IntPtr _xdndActionCopy;
    private IntPtr _uriList;
    private IntPtr _atomPair;
    private IntPtr _opacityAtom;
    private IntPtr _cardinal;
    private IntPtr _prop;
    private IntPtr _source;
    private int _sourceVersion;
    private IntPtr _dropWindow;
    private int _dropSide;
    private long _dropTime;
    private long _lastRaiseTick;

    private LinuxXdndEdgeCapture(Action<IReadOnlyList<string>, int> offer, Func<bool> isActive)
    {
        _offer = offer;
        _isActive = isActive;
        _thread = new Thread(Loop)
        {
            IsBackground = true,
            Name = "FlyScreen.LinuxXdndEdge"
        };
        _thread.Start();
        _ready.Wait(TimeSpan.FromSeconds(2));
    }

    public static LinuxXdndEdgeCapture? TryStart(
        Action<IReadOnlyList<string>, int> offer,
        Func<bool> isActive)
    {
        if (!LinuxRuntimeEnvironment.IsLinux) return null;
        if (string.IsNullOrWhiteSpace(LinuxRuntimeEnvironment.Display)) return null;
        try
        {
            var capture = new LinuxXdndEdgeCapture(offer, isActive);
            if (capture._strips.Count > 0) return capture;
            capture.Dispose();
            return null;
        }
        catch
        {
            return null;
        }
    }

    public void SetHidden(bool hidden) => _hidden = hidden;

    public void Dispose()
    {
        _stop = true;
        try { _thread.Join(TimeSpan.FromSeconds(1)); } catch { /* ignore */ }
        _ready.Dispose();
    }

    private void Loop()
    {
        try
        {
            _ = XInitThreads();
            _display = XOpenDisplay(IntPtr.Zero);
            if (_display == IntPtr.Zero) return;
            _root = XDefaultRootWindow(_display);
            InternAtoms();
            CreateStrips();
        }
        catch
        {
            return;
        }
        finally
        {
            _ready.Set();
        }

        if (_strips.Count == 0)
        {
            CloseDisplay();
            return;
        }

        try
        {
            while (!_stop)
            {
                ApplyHidden();
                RaiseIfNeeded();
                while (XPending(_display) > 0)
                {
                    var buf = Marshal.AllocHGlobal(192);
                    try
                    {
                        _ = XNextEvent(_display, buf);
                        HandleEvent(buf);
                    }
                    finally
                    {
                        Marshal.FreeHGlobal(buf);
                    }
                }

                Thread.Sleep(8);
            }
        }
        catch
        {
            // 捕获线程退出后由 Dispose 关 Display
        }
        finally
        {
            DestroyStrips();
            CloseDisplay();
        }
    }

    private void InternAtoms()
    {
        _xdndAware = Atom("XdndAware");
        _xdndEnter = Atom("XdndEnter");
        _xdndPosition = Atom("XdndPosition");
        _xdndStatus = Atom("XdndStatus");
        _xdndLeave = Atom("XdndLeave");
        _xdndDrop = Atom("XdndDrop");
        _xdndFinished = Atom("XdndFinished");
        _xdndSelection = Atom("XdndSelection");
        _xdndActionCopy = Atom("XdndActionCopy");
        _uriList = Atom("text/uri-list");
        _atomPair = Atom("ATOM");
        _opacityAtom = Atom("_NET_WM_WINDOW_OPACITY");
        _cardinal = Atom("CARDINAL");
        _prop = Atom("FLYSCREEN_XDND");
    }

    private void CreateStrips()
    {
        var screen = XDefaultScreen(_display);
        var width = Math.Max(1, XDisplayWidth(_display, screen));
        var height = Math.Max(1, XDisplayHeight(_display, screen));
        AddStrip(-1, 0, 0, Strip, height);
        AddStrip(1, Math.Max(0, width - Strip), 0, Strip, height);
        AddStrip(-2, 0, 0, width, Strip);
        AddStrip(2, 0, Math.Max(0, height - Strip), width, Strip);
        _ = XFlush(_display);
    }

    private void AddStrip(int side, int x, int y, int width, int height)
    {
        var window = XCreateSimpleWindow(
            _display, _root, x, y, (uint)Math.Max(1, width), (uint)Math.Max(1, height),
            0, 0, 0);
        if (window == IntPtr.Zero) return;

        var attrs = new XSetWindowAttributes { override_redirect = 1 };
        _ = XChangeWindowAttributes(_display, window, 1 << 9, ref attrs);
        var version = new IntPtr[] { XdndVersion };
        _ = XChangeProperty(_display, window, _xdndAware, _atomPair, 32, 0, version, 1);
        // 接近全透明，避免四边出现黑条；仍保持可命中以接收 XDND。
        var opacity = new IntPtr[] { 0x01000000 };
        _ = XChangeProperty(_display, window, _opacityAtom, _cardinal, 32, 0, opacity, 1);
        _ = XMapRaised(_display, window);
        _strips.Add(new StripWindow(window, side));
    }

    private void HandleEvent(IntPtr buf)
    {
        var type = Marshal.ReadInt32(buf, 0);
        if (type == ClientMessage)
            HandleClient(buf);
        else if (type == SelectionNotify)
            HandleSelection(buf);
    }

    private void HandleClient(IntPtr buf)
    {
        var window = Marshal.ReadIntPtr(buf, 32);
        var message = Marshal.ReadIntPtr(buf, 40);
        var format = Marshal.ReadInt32(buf, 48);
        if (format != 32) return;
        var l0 = ReadLong(buf, 56);
        var l1 = ReadLong(buf, 64);
        var l2 = ReadLong(buf, 72);

        if (message == _xdndEnter)
        {
            _source = new IntPtr(l0);
            _sourceVersion = (int)((l1 >> 24) & 0xff);
            return;
        }

        if (message == _xdndPosition)
        {
            if (_sourceVersion > XdndVersion) return;
            ReplyStatus(window, new IntPtr(l0), accept: !_hidden && !_isActive());
            return;
        }

        if (message == _xdndLeave)
        {
            _source = IntPtr.Zero;
            return;
        }

        if (message != _xdndDrop) return;
        _source = new IntPtr(l0);
        _dropWindow = window;
        _dropSide = SideOf(window);
        _dropTime = _sourceVersion >= 1 ? l2 : 0;
        if (_hidden || _isActive() || _dropSide == 0)
        {
            ReplyFinished(_source, success: false);
            return;
        }

        _ = XConvertSelection(
            _display, _xdndSelection, _uriList, _prop, window,
            _dropTime == 0 ? IntPtr.Zero : new IntPtr(_dropTime));
        _ = XFlush(_display);
    }

    private void HandleSelection(IntPtr buf)
    {
        var property = Marshal.ReadIntPtr(buf, 56);
        var source = _source;
        var side = _dropSide;
        var window = _dropWindow;
        try
        {
            if (property == IntPtr.Zero || window == IntPtr.Zero || side == 0)
            {
                ReplyFinished(source, success: false);
                return;
            }

            var paths = ReadUriList(window);
            if (paths.Count == 0)
            {
                ReplyFinished(source, success: false);
                return;
            }

            ReplyFinished(source, success: true);
            _offer(paths, side);
        }
        catch
        {
            ReplyFinished(source, success: false);
        }
        finally
        {
            _source = IntPtr.Zero;
            _dropWindow = IntPtr.Zero;
            _dropSide = 0;
        }
    }

    private List<string> ReadUriList(IntPtr window)
    {
        var list = new List<string>();
        var status = XGetWindowProperty(
            _display, window, _prop, 0, 0x7fffffff, true, IntPtr.Zero,
            out _, out var format, out var nitems, out _, out var prop);
        if (status != 0 || prop == IntPtr.Zero || format != 8 || nitems <= 0)
        {
            if (prop != IntPtr.Zero) _ = XFree(prop);
            return list;
        }

        try
        {
            var bytes = new byte[nitems];
            Marshal.Copy(prop, bytes, 0, (int)nitems);
            var text = Encoding.UTF8.GetString(bytes);
            foreach (var raw in text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
            {
                var line = raw.Trim();
                if (line.Length == 0 || line.StartsWith('#')) continue;
                if (!Uri.TryCreate(line, UriKind.Absolute, out var uri) || !uri.IsFile)
                    continue;
                var path = Uri.UnescapeDataString(uri.LocalPath);
                if (string.IsNullOrWhiteSpace(path)) continue;
                if (!File.Exists(path) && !Directory.Exists(path)) continue;
                if (list.Contains(path, StringComparer.Ordinal)) continue;
                list.Add(path);
            }
        }
        finally
        {
            _ = XFree(prop);
        }

        return list;
    }

    private void ReplyStatus(IntPtr target, IntPtr source, bool accept)
    {
        if (source == IntPtr.Zero) return;
        SendClient(source, _xdndStatus, target.ToInt64(), accept ? 1 : 0, 0, 0,
            accept ? _xdndActionCopy.ToInt64() : 0);
    }

    private void ReplyFinished(IntPtr source, bool success)
    {
        if (source == IntPtr.Zero || _dropWindow == IntPtr.Zero) return;
        SendClient(source, _xdndFinished, _dropWindow.ToInt64(), success ? 1 : 0,
            success ? _xdndActionCopy.ToInt64() : 0, 0, 0);
    }

    private void SendClient(IntPtr dest, IntPtr message, long l0, long l1, long l2, long l3, long l4)
    {
        var buf = Marshal.AllocHGlobal(192);
        try
        {
            for (var i = 0; i < 192; i += 8)
                Marshal.WriteInt64(buf, i, 0);
            Marshal.WriteInt32(buf, 0, ClientMessage);
            Marshal.WriteIntPtr(buf, 24, _display);
            Marshal.WriteIntPtr(buf, 32, dest);
            Marshal.WriteIntPtr(buf, 40, message);
            Marshal.WriteInt32(buf, 48, 32);
            WriteLong(buf, 56, l0);
            WriteLong(buf, 64, l1);
            WriteLong(buf, 72, l2);
            WriteLong(buf, 80, l3);
            WriteLong(buf, 88, l4);
            _ = XSendEvent(_display, dest, false, IntPtr.Zero, buf);
            _ = XFlush(_display);
        }
        finally
        {
            Marshal.FreeHGlobal(buf);
        }
    }

    private void ApplyHidden()
    {
        var hide = _hidden || _isActive();
        foreach (var strip in _strips)
        {
            if (hide == strip.Hidden) continue;
            if (hide) _ = XUnmapWindow(_display, strip.Window);
            else _ = XMapRaised(_display, strip.Window);
            strip.Hidden = hide;
        }

        if (!hide)
            _ = XFlush(_display);
    }

    private void RaiseIfNeeded()
    {
        var now = System.Environment.TickCount64;
        if (now - _lastRaiseTick < 2000) return;
        _lastRaiseTick = now;
        if (_hidden || _isActive()) return;
        foreach (var strip in _strips)
            _ = XRaiseWindow(_display, strip.Window);
        _ = XFlush(_display);
    }

    private int SideOf(IntPtr window)
    {
        foreach (var strip in _strips)
        {
            if (strip.Window == window) return strip.Side;
        }

        return 0;
    }

    private void DestroyStrips()
    {
        foreach (var strip in _strips)
        {
            try { _ = XDestroyWindow(_display, strip.Window); } catch { /* ignore */ }
        }

        _strips.Clear();
    }

    private void CloseDisplay()
    {
        if (_display == IntPtr.Zero) return;
        try { _ = XCloseDisplay(_display); } catch { /* ignore */ }
        _display = IntPtr.Zero;
    }

    private IntPtr Atom(string name) => XInternAtom(_display, name, false);

    private static long ReadLong(IntPtr buf, int offset)
        => IntPtr.Size == 8 ? Marshal.ReadInt64(buf, offset) : Marshal.ReadInt32(buf, offset);

    private static void WriteLong(IntPtr buf, int offset, long value)
    {
        if (IntPtr.Size == 8) Marshal.WriteInt64(buf, offset, value);
        else Marshal.WriteInt32(buf, offset, (int)value);
    }

    private sealed class StripWindow(IntPtr window, int side)
    {
        public IntPtr Window { get; } = window;
        public int Side { get; } = side;
        public bool Hidden { get; set; }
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
        public ulong backing_planes;
        public ulong backing_pixel;
        public int save_under;
        public IntPtr event_mask;
        public IntPtr do_not_propagate_mask;
        public int override_redirect;
        public IntPtr colormap;
        public IntPtr cursor;
    }

    private const string LibX11 = "libX11.so.6";

    [DllImport(LibX11)] private static extern int XInitThreads();
    [DllImport(LibX11)] private static extern IntPtr XOpenDisplay(IntPtr display);
    [DllImport(LibX11)] private static extern int XCloseDisplay(IntPtr display);
    [DllImport(LibX11)] private static extern int XDefaultScreen(IntPtr display);
    [DllImport(LibX11)] private static extern IntPtr XDefaultRootWindow(IntPtr display);
    [DllImport(LibX11)] private static extern int XDisplayWidth(IntPtr display, int screen);
    [DllImport(LibX11)] private static extern int XDisplayHeight(IntPtr display, int screen);
    [DllImport(LibX11)] private static extern int XFlush(IntPtr display);
    [DllImport(LibX11)] private static extern int XPending(IntPtr display);
    [DllImport(LibX11)] private static extern int XNextEvent(IntPtr display, IntPtr e);
    [DllImport(LibX11)] private static extern int XFree(IntPtr data);
    [DllImport(LibX11)]
    private static extern IntPtr XCreateSimpleWindow(
        IntPtr display, IntPtr parent, int x, int y, uint width, uint height,
        uint borderWidth, ulong border, ulong background);
    [DllImport(LibX11)] private static extern int XMapRaised(IntPtr display, IntPtr window);
    [DllImport(LibX11)] private static extern int XUnmapWindow(IntPtr display, IntPtr window);
    [DllImport(LibX11)] private static extern int XRaiseWindow(IntPtr display, IntPtr window);
    [DllImport(LibX11)] private static extern int XDestroyWindow(IntPtr display, IntPtr window);
    [DllImport(LibX11)]
    private static extern int XChangeWindowAttributes(
        IntPtr display, IntPtr window, ulong valuemask, ref XSetWindowAttributes attributes);
    [DllImport(LibX11)]
    private static extern IntPtr XInternAtom(IntPtr display, string name, [MarshalAs(UnmanagedType.Bool)] bool onlyIfExists);
    [DllImport(LibX11)]
    private static extern int XChangeProperty(
        IntPtr display, IntPtr window, IntPtr property, IntPtr type, int format, int mode,
        IntPtr[] data, int nelements);
    [DllImport(LibX11)]
    private static extern int XConvertSelection(
        IntPtr display, IntPtr selection, IntPtr target, IntPtr property, IntPtr requestor, IntPtr time);
    [DllImport(LibX11)]
    private static extern int XGetWindowProperty(
        IntPtr display, IntPtr window, IntPtr property, long offset, long length,
        [MarshalAs(UnmanagedType.Bool)] bool delete, IntPtr reqType,
        out IntPtr actualType, out int actualFormat, out long nitems, out long bytesAfter, out IntPtr prop);
    [DllImport(LibX11)]
    private static extern int XSendEvent(
        IntPtr display, IntPtr window, [MarshalAs(UnmanagedType.Bool)] bool propagate,
        IntPtr eventMask, IntPtr eventSend);
}
