using System.Runtime.InteropServices;
using FlyScreen.Mac.Helpers;
using FlyScreen.Mac.Permissions;
namespace FlyScreen.Mac.ScreenExtend;

/// <summary>
/// Host 源机隐私全屏遮盖（不进屏幕共享的可选尝试：<c>sharingType = none</c>）。
/// 在 Avalonia 主应用进程内于主队列创建无边框置顶 <c>NSWindow</c>。
/// </summary>
public static class MacPrivacyHostShield
{
    private static readonly object Gate = new();
    private static readonly List<IntPtr> Windows = [];
    private static int _visible;
    private static int _cursorHidden;
    private static int _appearance;

    /// <summary>0=风景色块 1=深黑；Show 前设置。</summary>
    public static int Appearance
    {
        get => Volatile.Read(ref _appearance);
        set => Interlocked.Exchange(ref _appearance, value == 1 ? 1 : 0);
    }

    public static void Show()
    {
        if (!AccessibilityPermission.IsMacOS) return;
        Interlocked.Exchange(ref _visible, 1);
        DispatchOnMain(ShowOnMain);
    }

    public static void Hide()
    {
        if (!AccessibilityPermission.IsMacOS) return;
        Interlocked.Exchange(ref _visible, 0);
        DispatchOnMain(HideOnMain);
    }

  /// <summary>供 <see cref="Services.ScreenExtend.ProjectionHostPrivacy"/>：隐藏后锁屏（不息屏）。</summary>
    public static void LockAfterHide()
    {
        Hide();
        ThreadPool.QueueUserWorkItem(_ =>
        {
            try { Thread.Sleep(120); } catch { /* ignore */ }
            try { MacScreenLock.TryLock(turnOffDisplay: false); }
            catch { /* ignore */ }
        });
    }

    private static void DispatchOnMain(dispatch_function_t fn)
    {
        try
        {
            var q = dispatch_get_main_queue();
            dispatch_async_f(q, IntPtr.Zero, fn);
        }
        catch
        {
            try { fn(IntPtr.Zero); } catch { /* ignore */ }
        }
    }

    private static void ShowOnMain(IntPtr _)
    {
        if (Volatile.Read(ref _visible) != 1) return;
        HideOnMain(IntPtr.Zero);

        var pool = objc_autoreleasePoolPush();
        try
        {
            var union = UnionActiveBounds();
            var win = CreateShieldWindow(union);
            if (win == IntPtr.Zero) return;
            lock (Gate) Windows.Add(win);
            // ShowCursor 式栈：只 hide 一次，避免 Show 内先清窗再 hide 造成嵌套
            if (Interlocked.Exchange(ref _cursorHidden, 1) == 0)
            {
                try
                {
                    var cursorCls = objc_getClass("NSCursor");
                    Send(cursorCls, Sel("hide"));
                }
                catch { /* ignore */ }
            }
        }
        finally
        {
            objc_autoreleasePoolPop(pool);
        }
    }

    private static void HideOnMain(IntPtr _)
    {
        List<IntPtr> copy;
        lock (Gate)
        {
            copy = [..Windows];
            Windows.Clear();
        }

        var pool = objc_autoreleasePoolPush();
        try
        {
            foreach (var w in copy)
            {
                try
                {
                    SendVoid(w, Sel("orderOut:"), IntPtr.Zero);
                    Send(w, Sel("close"));
                    Send(w, Sel("release"));
                }
                catch { /* ignore */ }
            }

            // 仅在真正关闭隐私屏时恢复光标（Show 前的清理不要 unhide）
            if (Volatile.Read(ref _visible) == 0 &&
                Interlocked.Exchange(ref _cursorHidden, 0) == 1)
            {
                try
                {
                    var cursorCls = objc_getClass("NSCursor");
                    Send(cursorCls, Sel("unhide"));
                }
                catch { /* ignore */ }
            }
        }
        finally
        {
            objc_autoreleasePoolPop(pool);
        }
    }

    private static MacDisplayNative.CGRect UnionActiveBounds()
    {
        var main = MacDisplayNative.CGMainDisplayID();
        var union = MacDisplayNative.CGDisplayBounds(main);
        try
        {
            var displays = new uint[16];
            if (MacDisplayNative.CGGetActiveDisplayList(16, displays, out var count) == 0)
            {
                for (var i = 0; i < (int)count; i++)
                {
                    var b = MacDisplayNative.CGDisplayBounds(displays[i]);
                    union = Union(union, b);
                }
            }
        }
        catch { /* main only */ }
        return union;
    }

    private static MacDisplayNative.CGRect Union(MacDisplayNative.CGRect a, MacDisplayNative.CGRect b)
    {
        var x1 = Math.Min(a.Origin.X, b.Origin.X);
        var y1 = Math.Min(a.Origin.Y, b.Origin.Y);
        var x2 = Math.Max(a.Origin.X + a.Size.Width, b.Origin.X + b.Size.Width);
        var y2 = Math.Max(a.Origin.Y + a.Size.Height, b.Origin.Y + b.Size.Height);
        return new MacDisplayNative.CGRect
        {
            Origin = new MacDisplayNative.CGPoint { X = x1, Y = y1 },
            Size = new MacDisplayNative.CGSize { Width = x2 - x1, Height = y2 - y1 }
        };
    }

    private static IntPtr CreateShieldWindow(MacDisplayNative.CGRect frame)
    {
        var winCls = objc_getClass("NSWindow");
        if (winCls == IntPtr.Zero) return IntPtr.Zero;

        const nint borderless = 0;
        const nint buffered = 2;
        var win = Send5Rect(
            Send(winCls, Sel("alloc")),
            Sel("initWithContentRect:styleMask:backing:defer:"),
            frame,
            borderless,
            buffered,
            (byte)0);
        if (win == IntPtr.Zero) return IntPtr.Zero;

        Send1D(win, Sel("setLevel:"), 1000); // NSScreenSaverWindowLevel
        Send1L(win, Sel("setCollectionBehavior:"), 257); // all spaces + fullscreen auxiliary
        Send1L(win, Sel("setSharingType:"), 0); // NSWindowSharingNone
        SendVoidBool(win, Sel("setOpaque:"), 1);
        SendVoidBool(win, Sel("setHasShadow:"), 0);
        SendVoidBool(win, Sel("setIgnoresMouseEvents:"), 0);
        SendVoidBool(win, Sel("setMovable:"), 0);

        var deepBlack = Volatile.Read(ref _appearance) == 1;
        var bg = deepBlack
            ? NsColor(0.0, 0.0, 0.0, 1.0)
            : NsColor(0.06, 0.09, 0.17, 1.0);
        if (bg != IntPtr.Zero)
            Send1(win, Sel("setBackgroundColor:"), bg);

        var content = Send(win, Sel("contentView"));
        if (content != IntPtr.Zero)
            AddTipLabel(content, frame.Size.Width, frame.Size.Height);

        Send(win, Sel("orderFrontRegardless"));
        return win;
    }

    private static void AddTipLabel(IntPtr contentView, double width, double height)
    {
        var fieldCls = objc_getClass("NSTextField");
        if (fieldCls == IntPtr.Zero) return;

        var label = Send1Utf8(fieldCls, Sel("labelWithString:"), "隐私屏保 · 远程投影进行中");
        if (label == IntPtr.Zero) return;

        const nint alignCenter = 2;
        Send1L(label, Sel("setAlignment:"), alignCenter);
        SendVoidBool(label, Sel("setEditable:"), 0);
        SendVoidBool(label, Sel("setSelectable:"), 0);
        SendVoidBool(label, Sel("setBezeled:"), 0);
        SendVoidBool(label, Sel("setDrawsBackground:"), 0);
        var white = NsColor(0.92, 0.94, 0.96, 1.0);
        if (white != IntPtr.Zero)
            Send1(label, Sel("setTextColor:"), white);

        const double labelW = 520;
        const double labelH = 32;
        var tipFrame = new MacDisplayNative.CGRect
        {
            Origin = new MacDisplayNative.CGPoint
            {
                X = Math.Max(0, (width - labelW) * 0.5),
                Y = Math.Max(0, height * 0.82)
            },
            Size = new MacDisplayNative.CGSize { Width = labelW, Height = labelH }
        };
        Send1Rect(label, Sel("setFrame:"), tipFrame);
        Send1(contentView, Sel("addSubview:"), label);
    }

    private static IntPtr NsColor(double r, double g, double b, double a)
    {
        var cls = objc_getClass("NSColor");
        return cls == IntPtr.Zero
            ? IntPtr.Zero
            : Send4d(cls, Sel("colorWithRed:green:blue:alpha:"), r, g, b, a);
    }

    private static IntPtr NsString(string text)
    {
        var cls = objc_getClass("NSString");
        return cls == IntPtr.Zero ? IntPtr.Zero : Send1Utf8(cls, Sel("stringWithUTF8String:"), text);
    }

    private static IntPtr Sel(string name) => sel_registerName(name);

    private const string Objc = "/usr/lib/libobjc.A.dylib";
    private const string System = "/usr/lib/libSystem.dylib";

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void dispatch_function_t(IntPtr context);

    [DllImport(System)]
    private static extern IntPtr dispatch_get_main_queue();

    [DllImport(System)]
    private static extern void dispatch_async_f(IntPtr queue, IntPtr context, dispatch_function_t work);

    [DllImport(Objc, EntryPoint = "objc_getClass")]
    private static extern IntPtr objc_getClass(string name);

    [DllImport(Objc, EntryPoint = "sel_registerName")]
    private static extern IntPtr sel_registerName(string name);

    [DllImport(Objc, EntryPoint = "objc_autoreleasePoolPush")]
    private static extern IntPtr objc_autoreleasePoolPush();

    [DllImport(Objc, EntryPoint = "objc_autoreleasePoolPop")]
    private static extern void objc_autoreleasePoolPop(IntPtr pool);

    [DllImport(Objc, EntryPoint = "objc_msgSend")]
    private static extern IntPtr Send(IntPtr receiver, IntPtr selector);

    [DllImport(Objc, EntryPoint = "objc_msgSend")]
    private static extern IntPtr Send1(IntPtr receiver, IntPtr selector, IntPtr arg);

    [DllImport(Objc, EntryPoint = "objc_msgSend")]
    private static extern void SendVoid(IntPtr receiver, IntPtr selector, IntPtr arg);

    [DllImport(Objc, EntryPoint = "objc_msgSend")]
    private static extern void SendVoidBool(IntPtr receiver, IntPtr selector, byte arg);

    [DllImport(Objc, EntryPoint = "objc_msgSend")]
    private static extern IntPtr Send1Utf8(IntPtr receiver, IntPtr selector, string utf8);

    [DllImport(Objc, EntryPoint = "objc_msgSend")]
    private static extern void Send1D(IntPtr receiver, IntPtr selector, double arg);

    [DllImport(Objc, EntryPoint = "objc_msgSend")]
    private static extern void Send1L(IntPtr receiver, IntPtr selector, nint arg);

    [DllImport(Objc, EntryPoint = "objc_msgSend")]
    private static extern void Send1Rect(IntPtr receiver, IntPtr selector, MacDisplayNative.CGRect rect);

    [DllImport(Objc, EntryPoint = "objc_msgSend")]
    private static extern IntPtr Send4d(IntPtr receiver, IntPtr selector, double r, double g, double b, double a);

    [DllImport(Objc, EntryPoint = "objc_msgSend")]
    private static extern IntPtr Send5Rect(
        IntPtr receiver, IntPtr selector, MacDisplayNative.CGRect rect, nint style, nint backing, byte defer);
}