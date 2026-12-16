namespace FlyScreen.Services.Idle;

/// <summary>
/// 参与「阻止其他机器屏保」聚合判定的一台机器快照（本机或对端）。
/// </summary>
/// <param name="IsSelf">是否本机。</param>
/// <param name="Locked">是否锁屏；<c>null</c> 表示尚未收到对端锁屏状态。</param>
/// <param name="Idle">距最近一次真实用户输入；<c>null</c> 表示未上报（旧端 / 平台不支持）。</param>
/// <param name="IsStale">曾经上报过，但已超过心跳超时（按已离开处理）。</param>
public readonly record struct IdleParticipant(bool IsSelf, bool? Locked, TimeSpan? Idle, bool IsStale);
