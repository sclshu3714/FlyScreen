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

        // 登录：让位给用户身份实例；注销/切换用户：立刻接管回 prelogon
        try
        {
            switch (changeDescription.Reason)
            {
                case SessionChangeReason.SessionLogon:
                case SessionChangeReason.SessionUnlock:
                    PrelogonHost.OnLogon();
                    break;
                case SessionChangeReason.SessionLogoff:
                case SessionChangeReason.SessionLock:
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
        try { SyncLockInputAgent(); } catch { /* ignore */ }

        // 服务启动 = 开机，此刻就把主程序拉进控制台会话（登录前在线）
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
        try { PrelogonHost.Stop(); } catch { /* ignore */ }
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
