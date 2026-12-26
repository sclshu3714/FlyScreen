using System.Diagnostics;
using FlyScreen.Services.Network;

namespace FlyScreen.LockInput;

/// <summary>应用启动时同步设置 ↔ 守护服务 ↔ Caps；行为勾选只开关能力并可选修复重启。</summary>
public static class LockScreenInputHost
{
    public static void InitializeFromSettings(bool enabledInSettings)
    {
        LockScreenSession.EnsureStarted();

        // 服务为强制组件：启动时尽量 Ensure（失败不挡主流程）
        try { _ = LockScreenInputServiceControl.EnsureInstalled(); } catch { /* ignore */ }

        ArmAppWatchBestEffort();

        if (enabledInSettings)
        {
            ApplyHelperEnabled(tryStart: true);
            if (!LockScreenInputBridge.HelperEnabled)
                StartHelperRetry();
            return;
        }

        _ = LockScreenInputServiceControl.SetCapability(false);
        LockScreenInputBridge.HelperEnabled = false;
        LocalPeerIdentity.SetFeatureCap(PeerCaps.LockScreenInput, false);
        BroadcastCaps();
    }

    /// <summary>
    /// 安装收尾会先起主程序、后起守护。启动当下服务可能还没起来，
    /// 若不重试，锁屏键鼠不会交给助手，登录页远程控制会失效。
    /// </summary>
    private static void ApplyHelperEnabled(bool tryStart)
    {
        var ok = tryStart && LockScreenInputServiceControl.SetCapability(true);
        var running = LockScreenInputServiceControl.IsServiceRunning();
        LockScreenInputBridge.HelperEnabled = ok && running;
        LocalPeerIdentity.SetFeatureCap(PeerCaps.LockScreenInput, LockScreenInputBridge.HelperEnabled);
        BroadcastCaps();
    }

    private static int _retrying;

    private static void StartHelperRetry()
    {
        if (Interlocked.Exchange(ref _retrying, 1) != 0)
            return;

        _ = Task.Run(async () =>
        {
            try
            {
                for (var i = 0; i < 20 && !LockScreenInputBridge.HelperEnabled; i++)
                {
                    await Task.Delay(1000).ConfigureAwait(false);
                    try { _ = LockScreenInputServiceControl.EnsureInstalled(); } catch { /* ignore */ }
                    ApplyHelperEnabled(tryStart: true);
                }
            }
            finally
            {
                Interlocked.Exchange(ref _retrying, 0);
            }
        });
    }

    private static void BroadcastCaps()
    {
        try { _ = ConnectionsBroadcastPeerInfo?.Invoke(); } catch { /* ignore */ }
    }

    /// <summary>
    /// 行为勾选应用。默认只对齐目标状态，**不做服务重启**：
    /// 能力位/服务状态/已部署组件都符合时直接返回，避免每次「应用」都把全组守护服务停起重装一遍。
    /// <paramref name="forceRepair"/> 仅由「重置服务」按钮使用：强制重写组件并重启服务。
    /// </summary>
    public static bool Apply(bool wantEnabled, bool forceRepair = false)
    {
        LockScreenSession.EnsureStarted();
        ArmAppWatchBestEffort();

        if (!wantEnabled)
        {
            // 已经是关闭态：不再碰服务与注册表
            if (!GuardRuntimeState.IsLockInputCapabilityEnabled() && !LockScreenInputBridge.HelperEnabled)
                return true;

            var off = LockScreenInputServiceControl.SetCapability(false);
            LockScreenInputBridge.HelperEnabled = false;
            LocalPeerIdentity.SetFeatureCap(PeerCaps.LockScreenInput, false);
            try { _ = ConnectionsBroadcastPeerInfo?.Invoke(); } catch { /* ignore */ }
            return off;
        }

        var running = LockScreenInputServiceControl.IsServiceRunning();
        var deployed = LockScreenInputServiceControl.IsDeployedExeCurrent();

        // 服务已在跑且组件是当前版本：只需对齐能力位与内存标志，零进程、零文件写
        if (!forceRepair && running && deployed)
        {
            var changed = !GuardRuntimeState.IsLockInputCapabilityEnabled()
                          || !LockScreenInputBridge.HelperEnabled;
            if (changed)
            {
                GuardRuntimeState.SetLockInputCapability(true);
                LockScreenInputBridge.HelperEnabled = true;
                LocalPeerIdentity.SetFeatureCap(PeerCaps.LockScreenInput, true);
                try { _ = ConnectionsBroadcastPeerInfo?.Invoke(); } catch { /* ignore */ }
            }
            return true;
        }

        // 组件缺失或版本不符：安装/重写一次
        var ok = LockScreenInputServiceControl.SetCapability(true);
        if (forceRepair || !ok || !LockScreenInputServiceControl.IsServiceRunning())
            ok = LockScreenInputServiceControl.RepairAndRestart() || LockScreenInputServiceControl.IsServiceRunning();

        var runningNow = LockScreenInputServiceControl.IsServiceRunning();
        LockScreenInputBridge.HelperEnabled = ok && runningNow;
        LocalPeerIdentity.SetFeatureCap(PeerCaps.LockScreenInput, LockScreenInputBridge.HelperEnabled);
        try { _ = ConnectionsBroadcastPeerInfo?.Invoke(); } catch { /* ignore */ }
        return LockScreenInputBridge.HelperEnabled;
    }

    /// <summary>帮助「重置服务」：重新部署并启动玄鸟·守护，同时打开锁屏/UAC 控制增强能力。</summary>
    public static bool ResetGuardService()
        => Apply(wantEnabled: true, forceRepair: true);

    /// <summary>正常退出 / 更新前调用，禁止守护拉起主程序。</summary>
    public static void DisarmAppWatch()
        => GuardRuntimeState.DisarmAppWatch();

    public static void ArmAppWatchBestEffort()
    {
        try
        {
            var exe = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(exe) || !File.Exists(exe))
                return;
            GuardRuntimeState.ArmAppWatch(Environment.ProcessId, exe);
        }
        catch { /* ignore */ }
    }

    /// <summary>由宿主注入：能力变化后广播 PeerInfo。</summary>
    public static Func<Task>? ConnectionsBroadcastPeerInfo { get; set; }
}
