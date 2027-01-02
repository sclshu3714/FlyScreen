namespace FlyScreen.Services.Input;

/// <summary>
/// 正在控对端时，对端链路可能因扩展投影收拢等短暂断开并马上重连。
/// 这段时间先保持控屏，避免本机光标被立刻拉回。
/// </summary>
public static class RemoteControlLinkHold
{
    public const int GraceMs = 4000;
    public const int PollMs = 100;
}
