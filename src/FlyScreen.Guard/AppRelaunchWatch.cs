using System.Diagnostics;
using FlyScreen.LockInput;

namespace FlyScreen.Guard;

/// <summary>服务侧：主程序异常退出且未 Disarm 时延迟拉起。</summary>
internal static class AppRelaunchWatch
{
    private static int _pendingPid;
    private static long _deadSinceTick;
    private const int RelaunchDelayMs = 4000;

    public static void Tick()
    {
        if (!GuardRuntimeState.TryReadAppWatch(out var pid, out var exePath))
        {
            _pendingPid = 0;
            _deadSinceTick = 0;
            return;
        }

        if (GuardRuntimeState.IsAppWatchDisarmed())
        {
            _pendingPid = 0;
            _deadSinceTick = 0;
            return;
        }

        if (IsProcessAlive(pid))
        {
            _pendingPid = 0;
            _deadSinceTick = 0;
            return;
        }

        var now = Environment.TickCount64;
        if (_pendingPid != pid)
        {
            _pendingPid = pid;
            _deadSinceTick = now;
            return;
        }

        if (now - _deadSinceTick < RelaunchDelayMs)
            return;

        // 再次确认未 Disarm（更新窗口可能刚写入）
        if (GuardRuntimeState.IsAppWatchDisarmed())
        {
            _pendingPid = 0;
            return;
        }

        if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath))
            return;

        // 必须经会话代理拉起：服务直接 Process.Start 会落到 Session 0（用户看不见、也没有用户态能力）。
        // 会话代理内部优先用登录用户令牌，登录前才回退 SYSTEM。
        if (!SessionAgent.TryLaunchInConsoleSession(exePath, PrelogonHost.BuildAppArgs(), out _))
            return;

        // 避免连环拉起：清 Arm，等主程序重新 Arm
        GuardRuntimeState.ClearAppWatchArm();
        _pendingPid = 0;
        _deadSinceTick = 0;
    }

    private static bool IsProcessAlive(int pid)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            return !p.HasExited;
        }
        catch
        {
            return false;
        }
    }
}
