using System.Runtime.InteropServices;
using FlyScreen.Services.Idle;

namespace FlyScreen.Helpers;

/// <summary>
/// Windows 空闲采样：<c>GetLastInputInfo</c>，并滤掉本应用为了压屏保自己发出的零位移 SendInput。
/// 不过滤的话，被抑制的机器 LastInput 会每 30 秒被自己刷新一次，
/// 整组永远判定「刚有输入」，全组都睡不下去（自锁死）。
/// </summary>
public sealed class WindowsIdleSource : ILocalIdleSource
{
    /// <summary>自身噪声容差：注入输入与记录的 tick 允许相差几毫秒。</summary>
    private const uint SelfNudgeToleranceMs = 5;

    private readonly object _gate = new();
    private uint _lastSeenTick;
    private uint _lastRealTick;
    private bool _hasReal;

    public TimeSpan? Sample()
    {
        if (!TryGetLastInputTick(out var ticks)) return null;

        lock (_gate)
        {
            if (!_hasReal)
            {
                _hasReal = true;
                _lastRealTick = ticks;
            }
            else if (ticks != _lastSeenTick && !IsSelfNudge(ticks))
            {
                _lastRealTick = ticks;
            }

            _lastSeenTick = ticks;

            // dwTime 是 32 位 tick（约 49.7 天回绕），取无符号差值再收敛为有符号毫秒
            var idleMs = unchecked((int)(ticks - _lastRealTick));
            // 负值只可能来自回绕或基线尚未建立，按「很久没动」处理，绝不当作刚有输入
            return idleMs < 0 ? TimeSpan.FromDays(30) : TimeSpan.FromMilliseconds(idleMs);
        }
    }

    private static bool IsSelfNudge(uint ticks)
    {
        var nudge = WindowsIdleInhibit.LastNudgeTick;
        if (nudge == 0) return false;
        return unchecked(ticks - nudge) <= SelfNudgeToleranceMs;
    }

    private static bool TryGetLastInputTick(out uint ticks)
    {
        ticks = 0;
        try
        {
            var info = new LastInputInfo { cbSize = (uint)Marshal.SizeOf<LastInputInfo>() };
            if (!GetLastInputInfo(ref info)) return false;
            ticks = info.dwTime;
            return true;
        }
        catch
        {
            return false;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LastInputInfo
    {
        public uint cbSize;
        public uint dwTime;
    }

    [DllImport("user32.dll")]
    private static extern bool GetLastInputInfo(ref LastInputInfo plii);
}
