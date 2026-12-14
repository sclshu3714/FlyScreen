using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Reflection;
using System.Runtime.InteropServices;
using FlyScreen.Native;

namespace FlyScreen.LockInput;

/// <summary>
/// 锁屏助手侧隐私全屏遮罩：建在当前输入桌面（含 Winlogon）。
/// 遮罩须进入 DXGI/BitBlt 抓屏，使接收端与物理屏一致看到风景/深黑（不再露出系统锁屏登录 UI）。
/// 窗口仍点击穿透，远程注入可落到下层。
/// </summary>
public static class SecureDesktopPrivacyOverlay
{
    private const int WmShow = 0x8000 + 81;
    private const int WmHide = 0x8000 + 82;
    private const int WmPaint = 0x000F;
    private const int WmDestroy = 0x0002;
    private const int WmTimer = 0x0113;
    private const int WmDisplayChange = 0x007E;
    private const int DesktopWatchTimerId = 1;
    private const uint DesktopGenericAll = 0x000F01FF;
    private const uint DesktopReadObjects = 0x0001;

    private static readonly object Gate = new();
    private static readonly WndProcDelegate Proc = WndProc;

    private static Thread? _thread;
    private static IntPtr _hwnd;
    private static IntPtr _threadId;
    private static Image? _wallpaper;
    private static bool _classRegistered;
    private static int _wantVisible;
    private static int _appearance;
    private static string? _boundDesktop;

    public static bool IsVisible => Volatile.Read(ref _wantVisible) != 0;

    public static void Show(int style)
    {
        Interlocked.Exchange(ref _appearance, style == 1 ? 1 : 0);
        Interlocked.Exchange(ref _wantVisible, 1);
        EnsureThread();
        PostToThread(WmShow);
    }

    public static void Hide()
    {
        Interlocked.Exchange(ref _wantVisible, 0);
        PostToThread(WmHide);
    }

    private static void EnsureThread()
    {
        lock (Gate)
        {
            if (_thread != null) return;
            _thread = new Thread(ThreadMain)
            {
                IsBackground = true,
                Name = "FlyScreen.SecureDesktopPrivacyOverlay"
            };
            _thread.SetApartmentState(ApartmentState.STA);
            _thread.Start();
        }
    }

    private static void PostToThread(uint msg)
    {
        var tid = _threadId;
        if (tid != IntPtr.Zero)
            PostThreadMessage(tid, msg, IntPtr.Zero, IntPtr.Zero);
        else if (_hwnd != IntPtr.Zero)
            PostMessage(_hwnd, msg, IntPtr.Zero, IntPtr.Zero);
    }

    private static void ThreadMain()
    {
        _threadId = new IntPtr(unchecked((int)GetCurrentThreadId()));
        try { _wallpaper = LoadWallpaper(); }
        catch { _wallpaper = null; }

        var hInstance = NativeMethods.GetModuleHandle(null);
        if (!_classRegistered)
        {
            var cls = new WndClass
            {
                lpfnWndProc = Proc,
                hInstance = hInstance,
                lpszClassName = "FlyScreenSecurePrivacyOverlay",
                hbrBackground = IntPtr.Zero,
                hCursor = LoadCursor(IntPtr.Zero, 32512)
            };
            RegisterClass(ref cls);
            _classRegistered = true;
        }

        SetTimer(IntPtr.Zero, DesktopWatchTimerId, 400, IntPtr.Zero);

        if (Volatile.Read(ref _wantVisible) == 1)
            EnsureOnInputDesktop();

        var msg = new Msg();
        while (GetMessage(out msg, IntPtr.Zero, 0, 0) > 0)
        {
            if (msg.message == WmShow && Volatile.Read(ref _wantVisible) == 1)
                EnsureOnInputDesktop();
            else if (msg.message == WmHide)
                DestroyOverlay();
            else if (msg.message == WmTimer && msg.wParam == (IntPtr)DesktopWatchTimerId)
            {
                if (Volatile.Read(ref _wantVisible) == 1)
                    EnsureOnInputDesktop();
            }
            else
            {
                TranslateMessage(ref msg);
                DispatchMessage(ref msg);
            }
        }

        DestroyOverlay();
        try { _wallpaper?.Dispose(); } catch { /* ignore */ }
        _wallpaper = null;
        _threadId = IntPtr.Zero;
        _hwnd = IntPtr.Zero;
    }

    private static void EnsureOnInputDesktop()
    {
        var desktopName = PeekInputDesktopName();
        if (_hwnd != IntPtr.Zero
            && string.Equals(_boundDesktop, desktopName, StringComparison.OrdinalIgnoreCase))
        {
            Relayout();
            ShowWindow(_hwnd, 8); // SW_SHOWNA
            NativeMethods.SetWindowPos(
                _hwnd, NativeMethods.HWND_TOPMOST, 0, 0, 0, 0,
                NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE
                | NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_SHOWWINDOW);
            InvalidateRect(_hwnd, IntPtr.Zero, true);
            return;
        }

        DestroyOverlay();
        if (!AttachInputDesktop())
            return;

        VirtualScreen.GetBounds(out var left, out var top, out var width, out var height);
        width = Math.Max(1, width);
        height = Math.Max(1, height);

        var hInstance = NativeMethods.GetModuleHandle(null);
        // TOPMOST | TOOLWINDOW | NOACTIVATE | LAYERED | TRANSPARENT(点击穿透)
        // 不设 WDA_EXCLUDEFROMCAPTURE：锁屏 DXGI 路径也要采到隐私画面
        const int exStyle = unchecked((int)(0x00000008 | 0x00000080 | 0x08000000 | 0x00080000 | 0x00000020));
        _hwnd = CreateWindowEx(
            exStyle,
            "FlyScreenSecurePrivacyOverlay",
            "FlyScreen Privacy Secure",
            unchecked((int)0x80000000),
            left, top, width, height,
            IntPtr.Zero, IntPtr.Zero, hInstance, IntPtr.Zero);
        if (_hwnd == IntPtr.Zero) return;

        SetLayeredWindowAttributes(_hwnd, 0, 255, 2);
        ShowWindow(_hwnd, 8);
        NativeMethods.SetWindowPos(
            _hwnd, NativeMethods.HWND_TOPMOST, 0, 0, 0, 0,
            NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE
            | NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_SHOWWINDOW);
        InvalidateRect(_hwnd, IntPtr.Zero, true);
        _boundDesktop = desktopName ?? PeekInputDesktopName();
    }

    private static void DestroyOverlay()
    {
        if (_hwnd == IntPtr.Zero) return;
        try { DestroyWindow(_hwnd); } catch { /* ignore */ }
        _hwnd = IntPtr.Zero;
        _boundDesktop = null;
    }

    private static void Relayout()
    {
        if (_hwnd == IntPtr.Zero) return;
        VirtualScreen.GetBounds(out var left, out var top, out var width, out var height);
        width = Math.Max(1, width);
        height = Math.Max(1, height);
        NativeMethods.SetWindowPos(
            _hwnd, NativeMethods.HWND_TOPMOST, left, top, width, height,
            NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_SHOWWINDOW);
    }

    private static bool AttachInputDesktop()
    {
        var desktop = OpenInputDesktop(0, false, DesktopGenericAll);
        if (desktop == IntPtr.Zero)
            desktop = OpenDesktopW("Winlogon", 0, false, DesktopGenericAll);
        if (desktop == IntPtr.Zero)
            return false;
        try
        {
            return SetThreadDesktop(desktop);
        }
        finally
        {
            CloseDesktop(desktop);
        }
    }

    private static string? PeekInputDesktopName()
    {
        var desktop = OpenInputDesktop(0, false, DesktopReadObjects);
        if (desktop == IntPtr.Zero)
            desktop = OpenDesktopW("Winlogon", 0, false, DesktopReadObjects);
        if (desktop == IntPtr.Zero)
            return null;
        try
        {
            var buf = new char[256];
            var needed = 0u;
            if (!GetUserObjectInformation(desktop, 2, buf, (uint)(buf.Length * 2), ref needed))
                return null;
            var len = 0;
            while (len < buf.Length && buf[len] != 0) len++;
            return new string(buf, 0, len);
        }
        finally
        {
            CloseDesktop(desktop);
        }
    }

    private static IntPtr WndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        if (msg == WmPaint)
        {
            var ps = new PaintStruct();
            var hdc = BeginPaint(hWnd, out ps);
            try { PaintContent(hdc, hWnd); }
            catch { /* ignore */ }
            EndPaint(hWnd, ref ps);
            return IntPtr.Zero;
        }

        if (msg == WmDisplayChange)
        {
            if (Volatile.Read(ref _wantVisible) == 1)
                Relayout();
            return IntPtr.Zero;
        }

        if (msg == WmDestroy)
            return IntPtr.Zero;

        return DefWindowProc(hWnd, msg, wParam, lParam);
    }

    private static void PaintContent(IntPtr hdc, IntPtr hWnd)
    {
        if (!GetClientRect(hWnd, out var rc)) return;
        var w = Math.Max(1, rc.Right - rc.Left);
        var h = Math.Max(1, rc.Bottom - rc.Top);
        var deepBlack = Volatile.Read(ref _appearance) == 1;
        using var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.HighQuality;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            if (deepBlack)
            {
                g.Clear(Color.Black);
            }
            else
            {
                g.Clear(Color.FromArgb(15, 23, 42));
                if (_wallpaper != null)
                {
                    var iw = _wallpaper.Width;
                    var ih = _wallpaper.Height;
                    var scale = Math.Max(w / (float)iw, h / (float)ih);
                    var dw = iw * scale;
                    var dh = ih * scale;
                    var dx = (w - dw) * 0.5f;
                    var dy = (h - dh) * 0.5f;
                    g.DrawImage(_wallpaper, dx, dy, dw, dh);
                }
                else
                {
                    using var brush = new LinearGradientBrush(
                        new Rectangle(0, 0, w, h),
                        Color.FromArgb(30, 58, 95),
                        Color.FromArgb(120, 160, 120),
                        45f);
                    g.FillRectangle(brush, 0, 0, w, h);
                }
            }

            using var tipFont = new Font("Segoe UI", 18f, FontStyle.Regular, GraphicsUnit.Pixel);
            using var tipBrush = new SolidBrush(Color.FromArgb(deepBlack ? 160 : 220, 255, 255, 255));
            using var shadow = new SolidBrush(Color.FromArgb(120, 0, 0, 0));
            const string tip = "隐私屏保 · 远程投影进行中";
            var size = g.MeasureString(tip, tipFont);
            var x = (w - size.Width) * 0.5f;
            var y = h * 0.82f;
            g.DrawString(tip, tipFont, shadow, x + 1, y + 1);
            g.DrawString(tip, tipFont, tipBrush, x, y);
        }

        using var gHdc = Graphics.FromHdc(hdc);
        gHdc.DrawImageUnscaled(bmp, 0, 0);
    }

    private static Image? LoadWallpaper()
    {
        var asm = Assembly.GetExecutingAssembly();
        const string name = "FlyScreen.Assets.privacy-landscape.jpg";
        using var stream = asm.GetManifestResourceStream(name);
        if (stream != null)
            return Image.FromStream(stream);

        var path = Path.Combine(AppContext.BaseDirectory, "Assets", "privacy-landscape.jpg");
        if (File.Exists(path))
            return Image.FromFile(path);
        return null;
    }

    #region Win32

    private delegate IntPtr WndProcDelegate(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WndClass
    {
        public uint style;
        public WndProcDelegate lpfnWndProc;
        public int cbClsExtra;
        public int cbWndExtra;
        public IntPtr hInstance;
        public IntPtr hIcon;
        public IntPtr hCursor;
        public IntPtr hbrBackground;
        public string? lpszMenuName;
        public string lpszClassName;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Msg
    {
        public IntPtr hwnd;
        public uint message;
        public IntPtr wParam;
        public IntPtr lParam;
        public uint time;
        public int ptX;
        public int ptY;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PaintStruct
    {
        public IntPtr hdc;
        public int fErase;
        public int Left, Top, Right, Bottom;
        public int fRestore;
        public int fIncUpdate;
        public uint reserved0, reserved1, reserved2, reserved3, reserved4, reserved5, reserved6, reserved7;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left, Top, Right, Bottom;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern ushort RegisterClass(ref WndClass lpWndClass);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowEx(
        int dwExStyle, string lpClassName, string lpWindowName, int dwStyle,
        int x, int y, int nWidth, int nHeight,
        IntPtr hWndParent, IntPtr hMenu, IntPtr hInstance, IntPtr lpParam);

    [DllImport("user32.dll")]
    private static extern bool DestroyWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern bool SetLayeredWindowAttributes(IntPtr hwnd, uint crKey, byte bAlpha, uint dwFlags);

    [DllImport("user32.dll")]
    private static extern bool PostMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool PostThreadMessage(IntPtr idThread, uint Msg, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("user32.dll")]
    private static extern IntPtr SetTimer(IntPtr hWnd, int nIDEvent, uint uElapse, IntPtr lpTimerFunc);

    [DllImport("user32.dll")]
    private static extern int GetMessage(out Msg lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax);

    [DllImport("user32.dll")]
    private static extern bool TranslateMessage(ref Msg lpMsg);

    [DllImport("user32.dll")]
    private static extern IntPtr DispatchMessage(ref Msg lpMsg);

    [DllImport("user32.dll")]
    private static extern IntPtr DefWindowProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern IntPtr BeginPaint(IntPtr hWnd, out PaintStruct lpPaint);

    [DllImport("user32.dll")]
    private static extern bool EndPaint(IntPtr hWnd, ref PaintStruct lpPaint);

    [DllImport("user32.dll")]
    private static extern bool GetClientRect(IntPtr hWnd, out Rect lpRect);

    [DllImport("user32.dll")]
    private static extern bool InvalidateRect(IntPtr hWnd, IntPtr lpRect, bool bErase);

    [DllImport("user32.dll")]
    private static extern IntPtr LoadCursor(IntPtr hInstance, int lpCursorName);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr OpenInputDesktop(uint dwFlags, bool fInherit, uint dwDesiredAccess);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr OpenDesktopW(string lpszDesktop, uint dwFlags, bool fInherit, uint dwDesiredAccess);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetThreadDesktop(IntPtr hDesktop);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool CloseDesktop(IntPtr hDesktop);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool GetUserObjectInformation(
        IntPtr hObj, int nIndex, char[] pvInfo, uint nLength, ref uint lpnLengthNeeded);

    #endregion
}
