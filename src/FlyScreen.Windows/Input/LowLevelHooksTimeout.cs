using Microsoft.Win32;
using FlyScreen.Services;

namespace FlyScreen.Input;

/// <summary>
/// Windows 低级钩子的超时阈值：HKCU\Control Panel\Desktop\LowLevelHooksTimeout（毫秒）。
/// 默认 300ms；被改成 25000 这类大值时，一旦某次回调卡住，整个系统键鼠会排队等到超时才恢复。
/// 这里检测到异常大值时把用户级设置改回默认（系统默认值，不引入新行为），改不动就只告警。
/// </summary>
public static class LowLevelHooksTimeout
{
    public const int DefaultMs = 300;
    public const int WarnAboveMs = 1000;
    private const string KeyPath = @"Control Panel\Desktop";
    private const string ValueName = "LowLevelHooksTimeout";
    private static int _checked;

    public static int Read()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(KeyPath, writable: false);
            if (key?.GetValue(ValueName) is int value) return value;
        }
        catch
        {
            // 读不到就按默认
        }

        return DefaultMs;
    }

    /// <summary>
    /// 只检查一次：超过 <see cref="WarnAboveMs"/> 就写回 <see cref="DefaultMs"/>。
    /// 该值在用户登录时读取，所以本会话内不会立刻变，下一次登录生效。
    /// </summary>
    public static void WarnIfTooHigh()
    {
        if (Interlocked.Exchange(ref _checked, 1) != 0) return;

        var ms = Read();
        if (ms <= WarnAboveMs) return;

        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(KeyPath, writable: true);
            if (key != null)
            {
                key.SetValue(ValueName, DefaultMs, RegistryValueKind.DWord);
                AppLog.Info(
                    $"LowLevelHooksTimeout 由 {ms}ms 恢复为默认 {DefaultMs}ms（下次登录生效）：大值会让一次卡顿把本机键鼠整体排队到超时。");
                return;
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn($"恢复 LowLevelHooksTimeout 失败（{ex.GetType().Name}: {ex.Message}），当前值 {ms}ms。");
            return;
        }

        AppLog.Warn(
            $"LowLevelHooksTimeout={ms}ms（默认 {DefaultMs}ms）：回调一旦卡顿，本机键鼠会整体排队到超时。建议改回 {DefaultMs}。");
    }
}
