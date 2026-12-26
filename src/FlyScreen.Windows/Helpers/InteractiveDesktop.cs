using System.Runtime.InteropServices;

namespace FlyScreen.Helpers;

/// <summary>
/// 把当前线程接到交互输入桌面。
/// 登录前拉起的实例，UI/钩子线程往往停在 Winlogon；用户登录后若不重接，
/// 托盘窗口收不到 TaskbarCreated，低级键鼠钩子也对不上用户桌面。进程本身不用换，连接可以一直在。
/// </summary>
public static class InteractiveDesktop
{
    private const uint DesktopGenericAll = 0x01FF;

    /// <summary>接到当前输入桌面；失败再试 Default。调用线程此时不能已有窗口或钩子。</summary>
    public static bool TryAttachCurrentThreadToInput()
    {
        var desktop = OpenInputDesktop(0, false, DesktopGenericAll);
        if (desktop == IntPtr.Zero)
            desktop = OpenDesktop("Default", 0, false, DesktopGenericAll);
        if (desktop == IntPtr.Zero)
            return false;

        if (SetThreadDesktop(desktop))
            return true;

        try { CloseDesktop(desktop); } catch { /* ignore */ }
        return false;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr OpenInputDesktop(uint dwFlags, bool fInherit, uint dwDesiredAccess);

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr OpenDesktop(string lpszDesktop, uint dwFlags, bool fInherit, uint dwDesiredAccess);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetThreadDesktop(IntPtr hDesktop);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool CloseDesktop(IntPtr hDesktop);
}
