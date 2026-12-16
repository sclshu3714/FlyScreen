namespace FlyScreen.Services.Idle;

/// <summary>
/// 「阻止其他机器屏保」的纯判定：组内只要有一台机器**确实在被使用**，全组阻止屏保 / 息屏；
/// 全组都离开后按设置放行系统电源策略（锁屏、息屏、睡眠）。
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
    public static IdleInhibitMode Evaluate(
        bool hasLivePeer,
        bool blockScreenSaver,
        bool releaseWhenAllIdle,
        int activeIdleSeconds,
        IReadOnlyList<IdleParticipant> participants)
    {
        if (!hasLivePeer)
            return IdleInhibitMode.Off;

        // 关闭「阻止其他机器屏保」时仍需保活连接，否则对端睡着后无法远程唤醒
        if (!blockScreenSaver)
            return IdleInhibitMode.SystemOnly;

        var threshold = ClampActiveIdleSeconds(activeIdleSeconds);
        for (var i = 0; i < participants.Count; i++)
        {
            if (IsInUse(participants[i], threshold))
                return IdleInhibitMode.SystemAndDisplay;
        }

        return releaseWhenAllIdle ? IdleInhibitMode.Off : IdleInhibitMode.SystemOnly;
    }
}
