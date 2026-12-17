namespace FlyScreen.Services.Network;

/// <summary>「刷新」结果：<see cref="Skipped"/> 为保持原样（已双向连接）的对端数，<see cref="Retried"/> 为补连接的对端数。</summary>
public sealed record LayoutRefreshResult(int Skipped, int Retried)
{
    public int Total => Skipped + Retried;
}
