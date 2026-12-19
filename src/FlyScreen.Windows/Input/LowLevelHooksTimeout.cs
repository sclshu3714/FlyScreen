using Microsoft.Win32;
using FlyScreen.Services;

namespace FlyScreen.Input;

/// <summary>
/// Windows 低级钩子的超时阈值：HKCU\Control Panel\Desktop\LowLevelHooksTimeout（毫秒）。
/// 默认 300ms；被改成 25000 这类大值时，一旦某次回调卡住，整个系统键鼠会排队等到超时才恢复。
/// 这里只做检测与告警，不改用户注册表。
/// </summary>
public static class LowLevelHooksTimeout
{
    public const int DefaultMs = 300;
    public const int WarnAboveMs = 1000;
    private static int _warned;

    public static int Read()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop", writable: false);
            if (key?.GetValue("LowLevelHooksTimeout") is int value) return value;
        }
        catch
        {
            // 读不到就按默认
        }

        return DefaultMs;
    }

    public static void WarnIfTooHigh()
    {
        if (Interlocked.Exchange(ref _warned, 1) != 0) return;
        var ms = Read();
        if (ms <= WarnAboveMs) return;
        AppLog.Warn(
            $"LowLevelHooksTimeout={ms}ms（默认 {DefaultMs}ms）：回调一旦卡顿，本机键鼠会整体排队到超时。建议改回 {DefaultMs}。");
    }
}
