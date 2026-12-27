using System.Diagnostics;
using FlyScreen.LockInput;

namespace FlyScreen.Guard;

/// <summary>
/// 服务侧：主程序异常退出且未 Disarm 时延迟拉起。
/// 用户主动退出（界面/托盘写 Disarm，或任务管理器结束进程且退出码为 0/1）不拉起。
/// </summary>
internal static class AppRelaunchWatch
{
    private static int _pendingPid;
    private static long _deadSinceTick;
    private static Process? _watched;
    private static int _watchedPid;
    private const int RelaunchDelayMs = 4000;

    public static void Tick()
    {
        if (GuardRuntimeState.IsInstallHoldActive())
        {
            ResetPending();
            return;
        }

        if (!GuardRuntimeState.TryReadAppWatch(out var pid, out var exePath, out var startTicks))
        {
            ResetPending();
            DisposeWatch();
            return;
        }

        if (GuardRuntimeState.IsAppWatchDisarmed())
        {
            ResetPending();
            return;
        }

        // 登录前由 PrelogonHost 拉起的那份，退出分类与重试由它负责，避免两边同时拉起。
        if (PrelogonHost.IsTracking(pid))
        {
            ResetPending();
            return;
        }

        EnsureWatch(pid);

        if (GuardRuntimeState.IsArmedProcessAlive(pid, startTicks))
        {
            ResetPending();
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

        if (GuardRuntimeState.IsAppWatchDisarmed() || GuardRuntimeState.IsInstallHoldActive())
        {
            ResetPending();
            return;
        }

        if (!ShouldRelaunchAfterDeath())
        {
            // 用户结束进程 / 正常退出但没来得及 Disarm：本班次不再拉起
            try { GuardRuntimeState.DisarmAppWatch(); } catch { /* ignore */ }
            GuardRuntimeState.ClearCrashMarker();
            ResetPending();
            DisposeWatch();
            return;
        }

        if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath))
            return;

        if (PrelogonHost.IsAppInstanceRunning(exePath))
        {
            ResetPending();
            return;
        }

        var session = SessionAgent.ActiveConsoleSessionId();
        var loggedOn = session != 0xFFFFFFFF && FlyScreen.Helpers.ConsoleSessionWatcher.IsSessionLoggedOn(session);
        if (loggedOn)
        {
            // 登录后主程序必须由计划任务独立启动，异常拉起也不得由守护 CreateProcess。
            if (!FlyScreen.Helpers.AutoStartHelper.TryRunLogonTask(out _))
                return;
        }
        else if (!SessionAgent.TryLaunchInConsoleSession(exePath, PrelogonHost.BuildAppArgs(), out _))
            return;

        GuardRuntimeState.ClearCrashMarker();
        GuardRuntimeState.ClearAppWatchArm();
        ResetPending();
        DisposeWatch();
    }

    private static bool ShouldRelaunchAfterDeath()
    {
        if (GuardRuntimeState.HasCrashMarker())
            return true;

        if (TryReadWatchedExitCode(out var code))
            return GuardRuntimeState.IsAbnormalExitCode(code);

        // 拿不到退出码且没有崩溃标记：按用户结束进程处理，避免误拉起
        return false;
    }

    private static void EnsureWatch(int pid)
    {
        if (_watched != null && _watchedPid == pid)
            return;

        DisposeWatch();
        try
        {
            var p = Process.GetProcessById(pid);
            _ = p.Handle; // 趁进程还在时握住句柄，退出后才能读 ExitCode
            _watched = p;
            _watchedPid = pid;
        }
        catch
        {
            _watched = null;
            _watchedPid = 0;
        }
    }

    private static bool TryReadWatchedExitCode(out int code)
    {
        code = 0;
        try
        {
            if (_watched == null)
                return false;
            if (!_watched.HasExited)
                return false;
            code = _watched.ExitCode;
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static void ResetPending()
    {
        _pendingPid = 0;
        _deadSinceTick = 0;
    }

    private static void DisposeWatch()
    {
        try { _watched?.Dispose(); } catch { /* ignore */ }
        _watched = null;
        _watchedPid = 0;
    }
}
