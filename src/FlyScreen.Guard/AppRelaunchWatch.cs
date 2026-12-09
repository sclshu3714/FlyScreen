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

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = exePath,
                WorkingDirectory = Path.GetDirectoryName(exePath) ?? "",
                UseShellExecute = true
            });
        }
        catch { /* ignore */ }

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
