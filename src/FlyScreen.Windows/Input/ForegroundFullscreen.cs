using System.Runtime.InteropServices;
using FlyScreen.Native;

namespace FlyScreen.Input;

/// <summary>
/// 前台窗口是否全屏（游戏独占/无边框全屏、全屏视频）。
/// 全屏时鼠标贴到边缘会把焦点直接切到另一台机器，必须挡住穿边；热键切换不受影响。
/// </summary>
public static class ForegroundFullscreen
{
    private const int CacheMs = 500;
    private static long _checkedAt;
    private static bool _cached;

    /// <summary>结果缓存 500ms：穿边判定在工作线程逐帧调用，不能每次都查窗口。</summary>
    public static bool IsActive()
    {
        var now = Environment.TickCount64;
        if (now - Volatile.Read(ref _checkedAt) < CacheMs) return _cached;

        Volatile.Write(ref _checkedAt, now);
        _cached = Probe();
        return _cached;
    }

    private static bool Probe()
    {
        try
        {
            var hwnd = NativeMethods.GetForegroundWindow();
            if (hwnd == IntPtr.Zero) return false;

            // 自己的窗口全屏（投影全屏预览等）不算游戏，不能挡穿边
            NativeMethods.GetWindowThreadProcessId(hwnd, out var pid);
            if (pid == (uint)Environment.ProcessId) return false;

            return IsWindowFullscreen(hwnd);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>窗口矩形是否铺满所在显示器（游戏模式判定复用，2px 容差）。</summary>
    internal static bool IsWindowFullscreen(IntPtr hwnd)
    {
        try
        {
            if (!NativeMethods.GetWindowRect(hwnd, out var rect)) return false;

            var monitor = NativeMethods.MonitorFromWindow(hwnd, NativeMethods.MONITOR_DEFAULTTONEAREST);
            if (monitor == IntPtr.Zero) return false;

            var info = new NativeMethods.MONITORINFO
            {
                cbSize = Marshal.SizeOf<NativeMethods.MONITORINFO>()
            };
            if (!NativeMethods.GetMonitorInfo(monitor, ref info)) return false;

            var m = info.rcMonitor;
            // 留 2px 误差：无边框全屏窗口常有不可见的 DWM 边框
            return rect.Left <= m.Left + 2
                   && rect.Top <= m.Top + 2
                   && rect.Right >= m.Right - 2
                   && rect.Bottom >= m.Bottom - 2;
        }
        catch
        {
            return false;
        }
    }
}
