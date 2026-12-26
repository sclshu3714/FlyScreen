using System.Runtime.InteropServices;
using FlyScreen.Native;

namespace FlyScreen.LockInput;

/// <summary>
/// 尽量切到当前输入桌面（锁屏时常为 Winlogon）再 SendInput。
/// 在 SYSTEM 服务 / 控制台会话线程中调用效果最好。
/// </summary>
public static class SecureDesktopInjector
{
    private static readonly IntPtr InjectMarker = new(0xF15C);
    private static readonly object Gate = new();
    [ThreadStatic] private static string? _attachedDesktopName;
    [ThreadStatic] private static long _attachedCheckTick;
    private const int AttachRecheckMs = 80;

    public static void MoveAbsoluteNormalized(double nx, double ny)
    {
        var vw = NativeMethods.GetSystemMetrics(NativeMethods.SM_CXVIRTUALSCREEN);
        var vh = NativeMethods.GetSystemMetrics(NativeMethods.SM_CYVIRTUALSCREEN);
        if (vw <= 0 || vh <= 0) return;
        nx = Math.Clamp(nx, 0, 1);
        ny = Math.Clamp(ny, 0, 1);
        var absX = (int)Math.Round(nx * 65535);
        var absY = (int)Math.Round(ny * 65535);
        SendMouse(
            NativeMethods.MOUSEEVENTF_MOVE | NativeMethods.MOUSEEVENTF_ABSOLUTE | NativeMethods.MOUSEEVENTF_VIRTUALDESK,
            absX, absY, 0);
    }

    public static void MoveRelative(int dx, int dy)
        => SendMouse(NativeMethods.MOUSEEVENTF_MOVE, dx, dy, 0);

    public static void MouseButton(int button, bool down)
    {
        uint flags = (button, down) switch
        {
            (0, true) => NativeMethods.MOUSEEVENTF_LEFTDOWN,
            (0, false) => NativeMethods.MOUSEEVENTF_LEFTUP,
            (1, true) => NativeMethods.MOUSEEVENTF_RIGHTDOWN,
            (1, false) => NativeMethods.MOUSEEVENTF_RIGHTUP,
            (2, true) => NativeMethods.MOUSEEVENTF_MIDDLEDOWN,
            (2, false) => NativeMethods.MOUSEEVENTF_MIDDLEUP,
            _ => 0
        };
        if (flags == 0) return;
        SendMouse(flags, 0, 0, 0);
    }

    public static void MouseWheel(int delta, bool horizontal)
    {
        var flags = horizontal ? NativeMethods.MOUSEEVENTF_HWHEEL : NativeMethods.MOUSEEVENTF_WHEEL;
        SendMouse(flags, 0, 0, unchecked((uint)delta));
    }

    public static void Key(ushort vk, bool down, bool extended)
    {
        WithInputDesktop(() =>
        {
            var input = new NativeMethods.INPUT
            {
                type = NativeMethods.INPUT_KEYBOARD,
                U = new NativeMethods.InputUnion
                {
                    ki = new NativeMethods.KEYBDINPUT
                    {
                        wVk = vk,
                        wScan = (ushort)NativeMethods.MapVirtualKey(vk, 0),
                        dwFlags = (down ? 0u : NativeMethods.KEYEVENTF_KEYUP)
                                  | (extended ? NativeMethods.KEYEVENTF_EXTENDEDKEY : 0u),
                        dwExtraInfo = InjectMarker
                    }
                }
            };
            NativeMethods.SendInput(1, [input], Marshal.SizeOf<NativeMethods.INPUT>());
        });
    }

    public static void InsertText(string text)
    {
        if (string.IsNullOrEmpty(text)) return;
        WithInputDesktop(() =>
        {
            var batch = new List<NativeMethods.INPUT>(text.Length * 2);
            foreach (var ch in text)
            {
                batch.Add(UnicodeKey(ch, down: true));
                batch.Add(UnicodeKey(ch, down: false));
            }

            NativeMethods.SendInput((uint)batch.Count, batch.ToArray(), Marshal.SizeOf<NativeMethods.INPUT>());
        });
    }

    private static NativeMethods.INPUT UnicodeKey(char ch, bool down)
        => new()
        {
            type = NativeMethods.INPUT_KEYBOARD,
            U = new NativeMethods.InputUnion
            {
                ki = new NativeMethods.KEYBDINPUT
                {
                    wVk = 0,
                    wScan = ch,
                    dwFlags = NativeMethods.KEYEVENTF_UNICODE | (down ? 0u : NativeMethods.KEYEVENTF_KEYUP),
                    dwExtraInfo = InjectMarker
                }
            }
        };

    private static void SendMouse(uint flags, int dx, int dy, uint data)
    {
        WithInputDesktop(() =>
        {
            var input = new NativeMethods.INPUT
            {
                type = NativeMethods.INPUT_MOUSE,
                U = new NativeMethods.InputUnion
                {
                    mi = new NativeMethods.MOUSEINPUT
                    {
                        dx = dx,
                        dy = dy,
                        mouseData = data,
                        dwFlags = flags,
                        dwExtraInfo = InjectMarker
                    }
                }
            };
            NativeMethods.SendInput(1, [input], Marshal.SizeOf<NativeMethods.INPUT>());
        });
    }

    private static void WithInputDesktop(Action action)
        => RunOnInputDesktop(() =>
        {
            action();
            return true;
        });

    /// <summary>
    /// 切到当前输入桌面（优先 OpenInputDesktop / Winlogon）执行；供抓屏复用。
    /// 成功后线程保持在目标桌面（不再切回），后续注入/抓屏可跳过重复 SetThreadDesktop。
    /// 桌面切换用短锁；action 在锁外执行，避免抓屏 BitBlt 堵住另一线程的键鼠注入。
    /// </summary>
    public static T? RunOnInputDesktop<T>(Func<T?> action)
    {
        EnsureAttachedToInputDesktop();
        return action();
    }

    private static void EnsureAttachedToInputDesktop()
    {
        var now = Environment.TickCount64;
        // 短时内已对齐过则跳过 OpenInputDesktop（每次移动都开桌面句柄是 UAC 下拖影主因之一）
        var expected = SecureDesktopState.LastDesktopName;
        if (_attachedDesktopName != null
            && now - _attachedCheckTick < AttachRecheckMs
            && (expected == null
                || string.Equals(expected, _attachedDesktopName, StringComparison.OrdinalIgnoreCase)))
            return;

        lock (Gate)
        {
            now = Environment.TickCount64;
            expected = SecureDesktopState.LastDesktopName;
            if (_attachedDesktopName != null
                && now - _attachedCheckTick < AttachRecheckMs
                && (expected == null
                    || string.Equals(expected, _attachedDesktopName, StringComparison.OrdinalIgnoreCase)))
                return;

            var desktop = OpenInputDesktop(0, false, DesktopGenericAll);
            if (desktop == IntPtr.Zero)
                desktop = OpenDesktopW("Winlogon", 0, false, DesktopGenericAll);
            if (desktop == IntPtr.Zero)
                desktop = OpenDesktopW("Default", 0, false, DesktopGenericAll);
            if (desktop == IntPtr.Zero)
                return;

            try
            {
                var targetName = QueryDesktopName(desktop);
                if (!string.Equals(targetName, _attachedDesktopName, StringComparison.OrdinalIgnoreCase))
                {
                    if (SetThreadDesktop(desktop))
                        _attachedDesktopName = targetName;
                }

                _attachedCheckTick = Environment.TickCount64;
            }
            finally
            {
                try { CloseDesktop(desktop); } catch { /* ignore */ }
            }
        }
    }

    /// <summary>当前线程桌面名（须已 SetThreadDesktop 或本身在目标桌面）。</summary>
    public static string? QueryCurrentDesktopName()
    {
        var h = GetThreadDesktop(GetCurrentThreadId());
        return QueryDesktopName(h);
    }

    private static string? QueryDesktopName(IntPtr h)
    {
        if (h == IntPtr.Zero) return null;
        var buf = new char[256];
        if (!GetUserObjectInformation(h, UoiName, buf, buf.Length * 2, out var needed) || needed <= 2)
            return null;
        var len = Math.Max(0, (needed / 2) - 1);
        return new string(buf, 0, Math.Min(len, buf.Length));
    }

    /// <summary>是否非用户 Default 桌面（Winlogon / 屏保等）。</summary>
    public static bool IsSecureDesktopName(string? name)
        => !string.IsNullOrWhiteSpace(name)
           && !name.Equals("Default", StringComparison.OrdinalIgnoreCase);

    /// <summary>系统屏保正在前台。会话助手在交互会话内，才能看到 Screen-saver 桌面。</summary>
    public static bool IsScreenSaverRunning()
    {
        try
        {
            var running = 0;
            return SystemParametersInfo(SpiGetScreenSaverRunning, 0, ref running, 0) && running != 0;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>把当前线程切到指定桌面。抓屏超时线程与助手抓屏线程共用。</summary>
    public static bool TryAttachCurrentThreadToDesktop(string? desktopName)
    {
        if (string.IsNullOrWhiteSpace(desktopName))
            return false;

        var desktop = OpenDesktopW(desktopName, 0, false, DesktopGenericAll);
        if (desktop == IntPtr.Zero)
            return false;

        try
        {
            if (!SetThreadDesktop(desktop))
                return false;
            _attachedDesktopName = QueryDesktopName(desktop);
            _attachedCheckTick = Environment.TickCount64;
            return true;
        }
        finally
        {
            try { CloseDesktop(desktop); } catch { /* ignore */ }
        }
    }

    /// <summary>
    /// UAC / 登录页期间输入桌面是 Winlogon。屏保在 Screen-saver。
    /// OpenInputDesktop 失败或仍停在 Default 时，按当前前台切过去再抓屏。
    /// </summary>
    public static void EnsureSecureDesktopAttached()
    {
        if (IsScreenSaverRunning())
        {
            var saver = QueryCurrentDesktopName();
            if (string.Equals(saver, "Screen-saver", StringComparison.OrdinalIgnoreCase)
                || TryAttachCurrentThreadToDesktop("Screen-saver"))
                return;
        }

        var current = QueryCurrentDesktopName();
        if (IsSecureDesktopName(current))
            return;

        var desktop = OpenInputDesktop(0, false, DesktopGenericAll);
        var openedName = desktop == IntPtr.Zero ? null : QueryDesktopName(desktop);
        // OpenInputDesktop 成功但名字仍是 Default：UAC 同意框不在这张桌面上，必须改开 Winlogon。
        if (desktop == IntPtr.Zero || !IsSecureDesktopName(openedName))
        {
            if (desktop != IntPtr.Zero)
            {
                try { CloseDesktop(desktop); } catch { /* ignore */ }
            }

            desktop = IsScreenSaverRunning()
                ? OpenDesktopW("Screen-saver", 0, false, DesktopGenericAll)
                : IntPtr.Zero;
            if (desktop == IntPtr.Zero)
                desktop = OpenDesktopW("Winlogon", 0, false, DesktopGenericAll);
        }

        if (desktop == IntPtr.Zero)
            return;

        try
        {
            var name = QueryDesktopName(desktop);
            if (SetThreadDesktop(desktop))
            {
                _attachedDesktopName = name;
                _attachedCheckTick = Environment.TickCount64;
            }
        }
        finally
        {
            try { CloseDesktop(desktop); } catch { /* ignore */ }
        }
    }

    private const uint DesktopGenericAll = 0x10000000;
    private const int UoiName = 2;
    private const uint SpiGetScreenSaverRunning = 0x0072;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SystemParametersInfo(uint uiAction, uint uiParam, ref int pvParam, uint fWinIni);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr OpenInputDesktop(uint dwFlags, bool fInherit, uint dwDesiredAccess);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr OpenDesktopW(string lpszDesktop, uint dwFlags, bool fInherit, uint dwDesiredAccess);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetThreadDesktop(IntPtr hDesktop);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool CloseDesktop(IntPtr hDesktop);

    [DllImport("user32.dll")]
    private static extern IntPtr GetThreadDesktop(uint dwThreadId);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool GetUserObjectInformation(
        IntPtr hObj, int nIndex, char[] pvInfo, int nLength, out int lpnLengthNeeded);
}
