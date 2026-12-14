using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Reflection;
using System.Runtime.InteropServices;
using FlyScreen.Helpers;
using FlyScreen.LockInput;
using FlyScreen.Native;

namespace FlyScreen.ScreenExtend;

/// <summary>
/// Host 源机隐私全屏壁纸：物理屏与抓屏均显示风景/深黑；本机物理键鼠拦截；
/// 窗口点击穿透，远程 SendInput（带 InjectMarker）仍落到下方桌面。
/// </summary>
public static class PrivacyHostShieldHost
{
    private const int WmShow = 0x8000 + 71;
    private const int WmHide = 0x8000 + 72;
    private const int WmPaint = 0x000F;
    private const int WmDestroy = 0x0002;
    private const int WmDisplayChange = 0x007E;
    private const int WhKeyboardLl = 13;
    private const int WhMouseLl = 14;

    private static readonly object Gate = new();
    private static readonly WndProcDelegate Proc = WndProc;
    private static readonly NativeMethods.HookProc KeyHookProc = KeyHook;
    private static readonly NativeMethods.HookProc MouseHookProc = MouseHook;

    private static Thread? _thread;
    private static IntPtr _hwnd;
    private static IntPtr _keyHook;
    private static IntPtr _mouseHook;
    private static int _wantVisible;
    private static int _cursorHidden;
    private static int _systemCursorsBlanked;
    private static IntPtr _blankCursor;
    private static Image? _wallpaper;
    private static bool _classRegistered;
    private static int _appearance;

    // OCR_*：SetSystemCursor 替换系统光标（点击穿透时下层窗仍会 SetCursor，仅靠 ShowCursor 不够）
    private static readonly uint[] SystemCursorIds =
    [
        32512, // OCR_NORMAL
        32513, // OCR_IBEAM
        32514, // OCR_WAIT
        32515, // OCR_CROSS
        32516, // OCR_UP
        32642, // OCR_SIZENWSE
        32643, // OCR_SIZENESW
        32644, // OCR_SIZEWE
        32645, // OCR_SIZENS
        32646, // OCR_SIZEALL
        32648, // OCR_NO
        32649, // OCR_HAND
        32650  // OCR_APPSTARTING
    ];

    /// <summary>隐私屏是否应显示（含收起途中）；供其它路径避免把光标刷回来。</summary>
    public static bool IsVisible => Volatile.Read(ref _wantVisible) != 0;

    /// <summary>0=风景图 1=深黑；Show 前设置，可见时立即重绘。</summary>
    public static int Appearance
    {
        get => Volatile.Read(ref _appearance);
        set
        {
            var next = value == 1 ? 1 : 0;
            if (Interlocked.Exchange(ref _appearance, next) == next) return;
            if (_hwnd != IntPtr.Zero && Volatile.Read(ref _wantVisible) == 1)
            {
                InvalidateRect(_hwnd, IntPtr.Zero, true);
                NotifyGuardPrivacyShow();
            }
        }
    }

    public static void Show()
    {
        Interlocked.Exchange(ref _wantVisible, 1);
        EnsureThread();
        if (_hwnd != IntPtr.Zero)
            PostMessage(_hwnd, WmShow, IntPtr.Zero, IntPtr.Zero);
        // 助手在 Winlogon 再建一层可捕获遮罩，锁屏登录时物理屏与投屏一致盖住
        NotifyGuardPrivacyShow();
    }

    public static void Hide()
    {
        Interlocked.Exchange(ref _wantVisible, 0);
        NotifyGuardPrivacyHide();
        if (_hwnd != IntPtr.Zero)
            PostMessage(_hwnd, WmHide, IntPtr.Zero, IntPtr.Zero);
        else
        {
            // 线程尚未建窗：仍尽量恢复系统光标与本线程计数
            RestoreSystemCursors();
            ShowCursorOnThisThread();
        }
    }

    private static void NotifyGuardPrivacyShow()
    {
        if (!LockScreenInputBridge.HelperEnabled) return;
        try { LockScreenInputClient.TryPrivacyShow(Volatile.Read(ref _appearance)); }
        catch { /* ignore */ }
    }

    private static void NotifyGuardPrivacyHide()
    {
        if (!LockScreenInputBridge.HelperEnabled) return;
        try { LockScreenInputClient.TryPrivacyHide(); }
        catch { /* ignore */ }
    }

    /// <summary>供 <see cref="ProjectionHostPrivacy"/> 绑定：隐藏后锁屏（不息屏）。</summary>
    public static void LockAfterHide()
    {
        Hide();
        // 稍等遮罩收起再锁屏，避免锁屏闪一下壁纸
        ThreadPool.QueueUserWorkItem(_ =>
        {
            try { Thread.Sleep(120); } catch { /* ignore */ }
            try { WindowsScreenLock.TryLock(turnOffDisplay: false); }
            catch { /* ignore */ }
        });
    }

    private static void EnsureThread()
    {
        lock (Gate)
        {
            if (_thread != null) return;
            _thread = new Thread(ThreadMain)
            {
                IsBackground = true,
                Name = "FlyScreen.PrivacyHostShield"
            };
            _thread.SetApartmentState(ApartmentState.STA);
            _thread.Start();
        }
    }

    private static void ThreadMain()
    {
        try { _wallpaper = LoadWallpaper(); }
        catch { _wallpaper = null; }

        var hInstance = NativeMethods.GetModuleHandle(null);
        if (!_classRegistered)
        {
            var cls = new WndClass
            {
                lpfnWndProc = Proc,
                hInstance = hInstance,
                lpszClassName = "FlyScreenPrivacyHostShield",
                hbrBackground = IntPtr.Zero,
                hCursor = EnsureBlankCursor()
            };
            RegisterClass(ref cls);
            _classRegistered = true;
        }

        VirtualScreen.GetBounds(out var left, out var top, out var width, out var height);
        width = Math.Max(1, width);
        height = Math.Max(1, height);

        // TOPMOST | TOOLWINDOW | NOACTIVATE | LAYERED | TRANSPARENT(点击穿透)
        const int exStyle = unchecked((int)(0x00000008 | 0x00000080 | 0x08000000 | 0x00080000 | 0x00000020));
        _hwnd = CreateWindowEx(
            exStyle,
            "FlyScreenPrivacyHostShield",
            "FlyScreen Privacy",
            unchecked((int)0x80000000), // WS_POPUP
            left, top, width, height,
            IntPtr.Zero, IntPtr.Zero, hInstance, IntPtr.Zero);
        if (_hwnd == IntPtr.Zero) return;

        // 不设 WDA_EXCLUDEFROMCAPTURE：DXGI/BitBlt 均须采到隐私画面，避免接收端露出下层桌面
        SetLayeredWindowAttributes(_hwnd, 0, 255, 2);
        InstallHooks();

        if (Volatile.Read(ref _wantVisible) == 1)
            ApplyShow();

        var msg = new Msg();
        while (GetMessage(out msg, IntPtr.Zero, 0, 0) > 0)
        {
            if (msg.message == WmShow && Volatile.Read(ref _wantVisible) == 1)
                ApplyShow();
            else if (msg.message == WmHide)
                ApplyHide();
            else
            {
                TranslateMessage(ref msg);
                DispatchMessage(ref msg);
            }
        }

        RemoveHooks();
        try { _wallpaper?.Dispose(); } catch { /* ignore */ }
        _wallpaper = null;
        _hwnd = IntPtr.Zero;
    }

    private static void ApplyShow()
    {
        if (_hwnd == IntPtr.Zero) return;
        RelayoutToVirtualScreen();
        ShowWindow(_hwnd, 8); // SW_SHOWNA
        NativeMethods.SetWindowPos(
            _hwnd, NativeMethods.HWND_TOPMOST, 0, 0, 0, 0,
            NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_SHOWWINDOW);
        InvalidateRect(_hwnd, IntPtr.Zero, true);
        InstallHooks();
        // 穿透窗下层会 SetCursor；用系统光标替换为空白，并在本线程压低 ShowCursor 计数
        BlankSystemCursors();
        HideCursorOnThisThread();
        try { SetCursor(EnsureBlankCursor()); } catch { /* ignore */ }
    }

    private static void ApplyHide()
    {
        if (_hwnd == IntPtr.Zero) return;
        ShowWindow(_hwnd, 0);
        RemoveHooks();
        RestoreSystemCursors();
        ShowCursorOnThisThread();
    }

    private static void HideCursorOnThisThread()
    {
        if (Interlocked.Exchange(ref _cursorHidden, 1) == 1) return;
        try
        {
            while (NativeMethods.ShowCursor(false) >= 0) { }
        }
        catch { /* ignore */ }
    }

    private static void ShowCursorOnThisThread()
    {
        if (Interlocked.Exchange(ref _cursorHidden, 0) == 0) return;
        try
        {
            while (NativeMethods.ShowCursor(true) < 0) { }
        }
        catch { /* ignore */ }
    }

    private static IntPtr EnsureBlankCursor()
    {
        if (_blankCursor != IntPtr.Zero) return _blankCursor;
        // 32×32 全透明：AND=1 XOR=0
        var and = new byte[128];
        for (var i = 0; i < and.Length; i++) and[i] = 0xFF;
        var xor = new byte[128];
        _blankCursor = CreateCursor(IntPtr.Zero, 0, 0, 32, 32, and, xor);
        if (_blankCursor == IntPtr.Zero)
            _blankCursor = LoadCursor(IntPtr.Zero, 32512);
        return _blankCursor;
    }

    private static void BlankSystemCursors()
    {
        if (Interlocked.Exchange(ref _systemCursorsBlanked, 1) == 1) return;
        var blank = EnsureBlankCursor();
        if (blank == IntPtr.Zero) return;
        foreach (var id in SystemCursorIds)
        {
            try
            {
                // SetSystemCursor 会销毁传入句柄，必须 CopyIcon
                var copy = CopyIcon(blank);
                if (copy != IntPtr.Zero)
                    SetSystemCursor(copy, id);
            }
            catch { /* ignore */ }
        }
    }

    private static void RestoreSystemCursors()
    {
        if (Interlocked.Exchange(ref _systemCursorsBlanked, 0) == 0) return;
        try
        {
            SystemParametersInfo(SpiSetCursors, 0, IntPtr.Zero, 0);
        }
        catch { /* ignore */ }
    }

    private static void RelayoutToVirtualScreen()
    {
        VirtualScreen.GetBounds(out var left, out var top, out var width, out var height);
        width = Math.Max(1, width);
        height = Math.Max(1, height);
        NativeMethods.SetWindowPos(
            _hwnd, NativeMethods.HWND_TOPMOST, left, top, width, height,
            NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_SHOWWINDOW);
    }

    private static void InstallHooks()
    {
        if (_keyHook != IntPtr.Zero) return;
        var hMod = NativeMethods.GetModuleHandle(null);
        _keyHook = NativeMethods.SetWindowsHookEx(WhKeyboardLl, KeyHookProc, hMod, 0);
        _mouseHook = NativeMethods.SetWindowsHookEx(WhMouseLl, MouseHookProc, hMod, 0);
    }

    private static void RemoveHooks()
    {
        if (_keyHook != IntPtr.Zero)
        {
            try { NativeMethods.UnhookWindowsHookEx(_keyHook); } catch { /* ignore */ }
            _keyHook = IntPtr.Zero;
        }
        if (_mouseHook != IntPtr.Zero)
        {
            try { NativeMethods.UnhookWindowsHookEx(_mouseHook); } catch { /* ignore */ }
            _mouseHook = IntPtr.Zero;
        }
    }

    /// <summary>与 InputInjector.InjectMarker 一致，用于放行远程注入。</summary>
    private static readonly IntPtr InjectMarker = new(0xF15C);
    private const uint LlkfInjected = 0x00000010;
    private const uint LlmhfInjected = 0x00000001;
    private const uint LlmhfLowerIlInjected = 0x00000002;

    private static IntPtr KeyHook(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && Volatile.Read(ref _wantVisible) == 1)
        {
            try
            {
                var info = Marshal.PtrToStructure<NativeMethods.KBDLLHOOKSTRUCT>(lParam);
                var injected = info.dwExtraInfo == InjectMarker
                               || (info.flags & LlkfInjected) != 0;
                if (!injected)
                    return (IntPtr)1; // 吞本机物理键；注入键继续，供远程回控
            }
            catch { /* fall through */ }
        }
        return NativeMethods.CallNextHookEx(_keyHook, nCode, wParam, lParam);
    }

    private static IntPtr MouseHook(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && Volatile.Read(ref _wantVisible) == 1)
        {
            try
            {
                // 远程注入移动系统指针时强制空白光标，避免穿透后下层窗刷回箭头
                try { SetCursor(EnsureBlankCursor()); } catch { /* ignore */ }
                var info = Marshal.PtrToStructure<NativeMethods.MSLLHOOKSTRUCT>(lParam);
                var injected = info.dwExtraInfo == InjectMarker
                               || (info.flags & (LlmhfInjected | LlmhfLowerIlInjected)) != 0;
                if (!injected)
                    return (IntPtr)1;
            }
            catch { /* fall through */ }
        }
        return NativeMethods.CallNextHookEx(_mouseHook, nCode, wParam, lParam);
    }

    private static IntPtr WndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        if (msg == WmPaint)
        {
            var ps = new PaintStruct();
            var hdc = BeginPaint(hWnd, out ps);
            try { PaintWallpaper(hdc, hWnd); }
            catch { /* ignore */ }
            EndPaint(hWnd, ref ps);
            return IntPtr.Zero;
        }

        if (msg == WmDisplayChange)
        {
            if (Volatile.Read(ref _wantVisible) == 1)
                RelayoutToVirtualScreen();
            return IntPtr.Zero;
        }

        if (msg == WmDestroy)
        {
            RemoveHooks();
            PostQuitMessage(0);
            return IntPtr.Zero;
        }

        return DefWindowProc(hWnd, msg, wParam, lParam);
    }

    private static void PaintWallpaper(IntPtr hdc, IntPtr hWnd)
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
                    // Cover 裁切居中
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

        // 回退：旁边文件（开发时）
        var dir = AppContext.BaseDirectory;
        var path = Path.Combine(dir, "Assets", "privacy-landscape.jpg");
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
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern bool SetLayeredWindowAttributes(IntPtr hwnd, uint crKey, byte bAlpha, uint dwFlags);

    [DllImport("user32.dll")]
    private static extern bool PostMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern int GetMessage(out Msg lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax);

    [DllImport("user32.dll")]
    private static extern bool TranslateMessage(ref Msg lpMsg);

    [DllImport("user32.dll")]
    private static extern IntPtr DispatchMessage(ref Msg lpMsg);

    [DllImport("user32.dll")]
    private static extern void PostQuitMessage(int nExitCode);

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

    [DllImport("user32.dll")]
    private static extern IntPtr CreateCursor(
        IntPtr hInst, int xHotSpot, int yHotSpot, int nWidth, int nHeight, byte[] pvANDPlane, byte[] pvXORPlane);

    [DllImport("user32.dll")]
    private static extern bool SetCursor(IntPtr hCursor);

    [DllImport("user32.dll")]
    private static extern IntPtr CopyIcon(IntPtr hIcon);

    [DllImport("user32.dll")]
    private static extern bool SetSystemCursor(IntPtr hcur, uint id);

    private const uint SpiSetCursors = 0x0057;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SystemParametersInfo(uint uiAction, uint uiParam, IntPtr pvParam, uint fWinIni);

    #endregion
}
