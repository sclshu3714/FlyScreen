using System.Runtime.InteropServices;

namespace FlyScreen.LockInput;

/// <summary>
/// 区分锁屏欢迎页 / 屏保和真正的登录凭据页。
/// 欢迎页与屏保走普通录屏；只有登录框出现后才走安全桌面抓屏。
/// 须在已切到输入桌面的助手线程上探测。
/// </summary>
public static class LogonCredentialProbe
{
    private const int GuiCaretBlinking = 0x00000001;

    /// <summary>登录密码 / PIN 框已经出现。锁屏欢迎页只有时钟和壁纸，没有凭据框。</summary>
    public static bool IsLoginCredentialVisible()
    {
        if (!LockScreenSession.IsLogonUiRunning())
            return false;

        try
        {
            if (!SecureDesktopInjector.IsSecureDesktopName(SecureDesktopInjector.QueryCurrentDesktopName()))
                SecureDesktopInjector.EnsureSecureDesktopAttached();

            _logonPids = CollectLogonUiPids();
            if (_logonPids.Count == 0)
                return false;
            if (HasCredentialControl())
                return true;
            if (HasLogonCaret())
                return true;
            // Win11 登录框由 XAML 绘制，经典 Edit / 插入符经常不存在。
            return LogonUiAutomation.HasVisibleCredential(_logonPids);
        }
        catch
        {
            return false;
        }
    }

    private static bool HasCredentialControl()
    {
        var found = false;
        EnumWindowsProc callback = (hwnd, _) =>
        {
            if (found) return false;
            if (!IsWindowVisible(hwnd) || !IsLogonUiWindow(hwnd))
                return true;
            if (WindowOrChildLooksLikeCredential(hwnd))
            {
                found = true;
                return false;
            }

            return true;
        };
        EnumWindows(callback, IntPtr.Zero);
        GC.KeepAlive(callback);
        return found;
    }

    private static bool WindowOrChildLooksLikeCredential(IntPtr hwnd)
    {
        if (LooksLikeCredential(hwnd))
            return true;

        var found = false;
        EnumWindowsProc child = (childHwnd, _) =>
        {
            if (!LooksLikeCredential(childHwnd))
                return true;
            found = true;
            return false;
        };
        EnumChildWindows(hwnd, child, IntPtr.Zero);
        GC.KeepAlive(child);
        return found;
    }

    private static bool LooksLikeCredential(IntPtr hwnd)
    {
        if (!IsWindowVisible(hwnd))
            return false;

        var cls = GetClassNameText(hwnd);
        if (cls.Equals("Edit", StringComparison.OrdinalIgnoreCase)
            || cls.Equals("EditBox", StringComparison.OrdinalIgnoreCase)
            || cls.Contains("Password", StringComparison.OrdinalIgnoreCase))
            return true;

        var style = GetWindowLong(hwnd, GwlStyle);
        if ((style & EsPassword) != 0)
            return true;

        var title = GetWindowTitle(hwnd);
        return title.Contains("密码", StringComparison.OrdinalIgnoreCase)
               || title.Contains("Password", StringComparison.OrdinalIgnoreCase)
               || title.Contains("PIN", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>登录页密码框聚焦时 LogonUI 线程会有插入符；欢迎页通常没有。</summary>
    private static bool HasLogonCaret()
    {
        var found = false;
        EnumWindowsProc callback = (hwnd, _) =>
        {
            if (found || !IsWindowVisible(hwnd) || !IsLogonUiWindow(hwnd))
                return !found;

            var threadId = GetWindowThreadProcessId(hwnd, out uint _);
            var info = new GuiThreadInfo { cbSize = Marshal.SizeOf<GuiThreadInfo>() };
            if (GetGUIThreadInfo(threadId, ref info)
                && (info.hwndCaret != IntPtr.Zero || (info.flags & GuiCaretBlinking) != 0))
            {
                found = true;
                return false;
            }

            return true;
        };
        EnumWindows(callback, IntPtr.Zero);
        GC.KeepAlive(callback);
        return found;
    }

    private static HashSet<int> _logonPids = [];

    private static HashSet<int> CollectLogonUiPids()
    {
        var pids = new HashSet<int>();
        try
        {
            foreach (var name in new[] { "LogonUI", "CredentialUIBroker" })
            {
                foreach (var process in System.Diagnostics.Process.GetProcessesByName(name))
                {
                    try { pids.Add(process.Id); }
                    finally { process.Dispose(); }
                }
            }
        }
        catch
        {
            // 枚举失败时本轮按欢迎页处理，避免把屏保送进安全桌面抓屏
        }

        return pids;
    }

    private static bool IsLogonUiWindow(IntPtr hwnd)
    {
        GetWindowThreadProcessId(hwnd, out var pid);
        return _logonPids.Contains(unchecked((int)pid));
    }

    private static string GetClassNameText(IntPtr hwnd)
    {
        var buf = new char[256];
        var n = GetClassName(hwnd, buf, buf.Length);
        return n > 0 ? new string(buf, 0, n) : "";
    }

    private static string GetWindowTitle(IntPtr hwnd)
    {
        var buf = new char[256];
        var n = GetWindowText(hwnd, buf, buf.Length);
        return n > 0 ? new string(buf, 0, n) : "";
    }

    private const int GwlStyle = -16;
    private const int EsPassword = 0x0020;

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct GuiThreadInfo
    {
        public int cbSize;
        public int flags;
        public IntPtr hwndActive;
        public IntPtr hwndFocus;
        public IntPtr hwndCapture;
        public IntPtr hwndMenuOwner;
        public IntPtr hwndMoveSize;
        public IntPtr hwndCaret;
        public int caretLeft;
        public int caretTop;
        public int caretRight;
        public int caretBottom;
    }

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool EnumChildWindows(IntPtr hWndParent, EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hWnd, char[] lpClassName, int nMaxCount);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr hWnd, char[] lpString, int nMaxCount);

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll")]
    private static extern bool GetGUIThreadInfo(uint idThread, ref GuiThreadInfo lpgui);
}
