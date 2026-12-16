namespace FlyScreen.Services.Network;

/// <summary>
/// 对端最近一次 <see cref="MessageType.ActivityState"/> 的快照。
/// </summary>
/// <param name="Idle">对端上报的空闲时长（自报，接收方用本机阈值判定）。</param>
/// <param name="Age">该样本距今时长，用于过期判断。</param>
public readonly record struct PeerIdleSample(TimeSpan Idle, TimeSpan Age);
