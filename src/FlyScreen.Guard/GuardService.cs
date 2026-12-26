using System.ServiceProcess;
using FlyScreen.LockInput;

namespace FlyScreen.Guard;

/// <summary>
/// Session 0 服务：按能力开关保活 session-agent；监视主程序异常退出并拉起。
/// </summary>
internal sealed class GuardService : ServiceBase
{
    private CancellationTokenSource? _cts;
    private Thread? _watchThread;

    public GuardService()
    {
        ServiceName = LockScreenInputProtocol.ServiceName;
        CanStop = true;
        CanShutdown = true;
        CanHandleSessionChangeEvent = true;
    }

    protected override void OnStart(string[] args) => StartWork();
    protected override void OnStop() => StopWork();
    protected override void OnShutdown() => StopWork();

    protected override void OnSessionChange(SessionChangeDescription changeDescription)
    {
        base.OnSessionChange(changeDescription);
        try { SyncLockInputAgent(); } catch { /* ignore */ }

        try
        {
            switch (changeDescription.Reason)
            {
                case SessionChangeReason.SessionLogon:
                    PrelogonHost.OnLogon();
                    break;
                case SessionChangeReason.SessionLogoff:
                case SessionChangeReason.ConsoleDisconnect:
                case SessionChangeReason.RemoteDisconnect:
                    PrelogonHost.OnLogoff();
                    break;
            }
        }
        catch { /* ignore */ }
    }

    public void StartWork()
    {
        _cts = new CancellationTokenSource();
        // 先修状态目录权限：否则用户身份的主程序写不进 appwatch.arm（覆盖需管理员权限），
        // 守护会一直拿旧 pid 判「异常退出」而反复拉起
        try { GuardRuntimeState.EnsureGuardDirectoryWritable(); } catch { /* ignore */ }
        // 开机新班次：清掉上一班次残留的主动退出脱管标记，允许本次开机正常拉起
        try { GuardRuntimeState.ClearDisarm(); } catch { /* ignore */ }
        try { GuardRuntimeState.ClearCrashMarker(); } catch { /* ignore */ }
        try { SyncLockInputAgent(); } catch { /* ignore */ }

        // 登录前就要在线：对齐登记后立刻拉起会话宿主
        try { FlyScreen.Helpers.AutoStartHelper.MigrateToLogonTask(); } catch { /* ignore */ }
        try { PrelogonHost.Tick(); } catch { /* ignore */ }

        _watchThread = new Thread(() => WatchLoop(_cts.Token))
        {
            IsBackground = true,
            Name = "FlyScreen.Guard.Watch"
        };
        _watchThread.Start();
    }

    public void StopWork()
    {
        try { _cts?.Cancel(); } catch { /* ignore */ }
        try { _watchThread?.Join(2000); } catch { /* ignore */ }
        // 停服务（安装/升级/修复）只脱管，绝不杀主程序：安装过程由安装器决定是否结束/拉起
        try { PrelogonHost.Detach(); } catch { /* ignore */ }
        SessionAgent.Stop();
        _cts?.Dispose();
        _cts = null;
        _watchThread = null;
    }

    private static void WatchLoop(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try { SyncLockInputAgent(); } catch { /* ignore */ }
            try { PrelogonHost.Tick(); } catch { /* ignore */ }
            try { AppRelaunchWatch.Tick(); } catch { /* ignore */ }
            try { ct.WaitHandle.WaitOne(2000); }
            catch { break; }
        }
    }

    private static void SyncLockInputAgent()
    {
        if (GuardRuntimeState.IsLockInputCapabilityEnabled())
            SessionAgent.EnsureRunning();
        else
            SessionAgent.Stop();
    }
}
