namespace FlyScreen.Services.Idle;

/// <summary>
/// 「阻止其他机器屏保」的纯判定：组内只要有一台机器**确实在被使用**，全组阻止屏保 / 息屏；
/// 全组都离开（或已锁屏）时只放行息屏与屏保，**始终不放行睡眠**——连接必须一直活着，
/// 否则对端睡着后就再也连不上、也叫不醒。
/// 旧端只报锁屏状态、不上报空闲时长，按「未锁屏即视为在用途」回落，保持历史行为。
/// </summary>
public static class IdleBlockPolicy
{
    /// <summary>「在用途」判定的默认空闲阈值（秒）。</summary>
    public const int DefaultActiveIdleSeconds = 120;

    public const int MinActiveIdleSeconds = 30;

    public const int MaxActiveIdleSeconds = 1800;

    /// <summary>把设置里的阈值收敛到可用区间；非法值（含 0 / 负数）回落到默认值。</summary>
    public static int ClampActiveIdleSeconds(int seconds)
        => seconds is >= MinActiveIdleSeconds and <= MaxActiveIdleSeconds
            ? seconds
            : seconds <= 0
                ? DefaultActiveIdleSeconds
                : Math.Clamp(seconds, MinActiveIdleSeconds, MaxActiveIdleSeconds);

    /// <summary>该机器此刻是否算「在用途」。</summary>
    public static bool IsInUse(in IdleParticipant participant, int activeIdleSeconds) => participant switch
    {
        // 锁屏状态未知（手机端 / 从未上报）：不参与唤醒，避免一台不报状态的设备把整组钉在长亮
        { Locked: null } => false,
        { Locked: true } => false,
        { IsStale: true } => false,
        { Idle: { } idle } => idle.TotalSeconds <= activeIdleSeconds,
        // 上报过锁屏（旧端）但不上报空闲：未锁屏即视为在用途，避免升级期整组提前休眠
        _ => true
    };

    /// <summary>聚合决策。</summary>
    /// <param name="hasLivePeer">当前是否有存活对端链路。</param>
    /// <param name="blockScreenSaver">「阻止其他机器屏保」总开关。</param>
    /// <param name="releaseWhenAllIdle">全组空闲/锁屏时是否允许息屏（关＝继续保亮）。任何情况下都不放行睡眠。</param>
    /// <param name="activeIdleSeconds">「在用途」空闲阈值。</param>
    /// <param name="participants">本机 + 各对端的锁屏/空闲快照。</param>
    /// <param name="keepAliveWithoutPeer">无存活对端是否仍需保活（本机作中继节点 / 已注册到信令服务）。</param>
    /// <param name="localLocked">
    /// 本机是否已锁屏。已锁屏即用户已离开这台机器，本机不再被「组内另一台正在用」拖着长亮；
    /// 否则 ES_DISPLAY_REQUIRED 与零位移注入会一直重置息屏计时，表现为锁屏屏保常亮、永不关显示器。
    /// 本机正在作 Host 投影时应传 false（息屏会让对端看到黑画面）。
    /// </param>
    public static IdleInhibitMode Evaluate(
        bool hasLivePeer,
        bool blockScreenSaver,
        bool releaseWhenAllIdle,
        int activeIdleSeconds,
        IReadOnlyList<IdleParticipant> participants,
        bool keepAliveWithoutPeer = false,
        bool localLocked = false)
    {
        // 既没有对端链路、也没有中继注册需要维持：本机可以正常睡眠
        if (!hasLivePeer && !keepAliveWithoutPeer)
            return IdleInhibitMode.Off;

        // 本机已锁屏且设置允许全组空闲时息屏：只保活、不放亮（睡眠仍被拦住）
        if (localLocked && releaseWhenAllIdle)
            return IdleInhibitMode.SystemOnly;

        // 关闭「阻止其他机器屏保」时仍需保活连接，否则对端睡着后无法远程唤醒
        if (!blockScreenSaver)
            return IdleInhibitMode.SystemOnly;

        var threshold = ClampActiveIdleSeconds(activeIdleSeconds);
        for (var i = 0; i < participants.Count; i++)
        {
            if (IsInUse(participants[i], threshold))
                return IdleInhibitMode.SystemAndDisplay;
        }

        // 全组空闲/锁屏：允许息屏与屏保，但绝不放行睡眠——
        // 一旦睡下去 WebSocket 与监听全断，对端既连不上也唤不醒。
        return releaseWhenAllIdle ? IdleInhibitMode.SystemOnly : IdleInhibitMode.SystemAndDisplay;
    }
}
