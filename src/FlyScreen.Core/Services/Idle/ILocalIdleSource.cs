namespace FlyScreen.Services.Idle;

/// <summary>
/// 本机「距最近一次真实用户输入」的采样源。
/// 实现必须滤掉本应用自身造成的噪声（例如 Windows 侧用于压屏保的零位移 SendInput），
/// 否则被抑制的机器会永远显示「刚有输入」，整组再也回不到空闲。
/// </summary>
public interface ILocalIdleSource
{
    /// <summary>空闲时长；<c>null</c> 表示该平台无法采样（判定回落为「未锁屏即视为在用途」）。</summary>
    TimeSpan? Sample();
}

/// <summary>无法采样平台的空实现（手机端 / 未接线的宿主）。</summary>
public sealed class NullIdleSource : ILocalIdleSource
{
    public static readonly NullIdleSource Instance = new();

    private NullIdleSource()
    {
    }

    public TimeSpan? Sample() => null;
}
