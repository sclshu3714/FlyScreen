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
            var ok = LockScreenInputServiceControl.SetCapability(true);
            var running = LockScreenInputServiceControl.IsServiceRunning();
            LockScreenInputBridge.HelperEnabled = ok && running;
            LocalPeerIdentity.SetFeatureCap(PeerCaps.LockScreenInput, LockScreenInputBridge.HelperEnabled);
            return;
        }

        _ = LockScreenInputServiceControl.SetCapability(false);
        LockScreenInputBridge.HelperEnabled = false;
        LocalPeerIdentity.SetFeatureCap(PeerCaps.LockScreenInput, false);
    }

    /// <summary>
    /// 行为勾选：开启 = 能力开 + 修复并重启守护；关闭 = 仅关能力（保留服务）。
    /// </summary>
    public static bool Apply(bool wantEnabled)
    {
        LockScreenSession.EnsureStarted();
        ArmAppWatchBestEffort();

        bool ok;
        if (wantEnabled)
        {
            ok = LockScreenInputServiceControl.SetCapability(true);
            if (ok)
                ok = LockScreenInputServiceControl.RepairAndRestart()
                     || LockScreenInputServiceControl.IsServiceRunning();
        }
        else
        {
            ok = LockScreenInputServiceControl.SetCapability(false);
        }

        var running = LockScreenInputServiceControl.IsServiceRunning();
        LockScreenInputBridge.HelperEnabled = wantEnabled && ok && running;
        LocalPeerIdentity.SetFeatureCap(PeerCaps.LockScreenInput, LockScreenInputBridge.HelperEnabled);
        try { _ = ConnectionsBroadcastPeerInfo?.Invoke(); } catch { /* ignore */ }
        return wantEnabled ? LockScreenInputBridge.HelperEnabled : true;
    }

    /// <summary>帮助「重置服务」：重新部署并启动玄鸟·守护，同时打开锁屏/UAC 控制增强能力。</summary>
    public static bool ResetGuardService()
        => Apply(wantEnabled: true);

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
