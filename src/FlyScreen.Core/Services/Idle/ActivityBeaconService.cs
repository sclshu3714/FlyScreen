using FlyScreen.Services.Network;

namespace FlyScreen.Services.Idle;

/// <summary>
/// 周期广播本机使用状态（空闲时长 + 锁屏），供对端做「阻止其他机器屏保」的聚合判定。
/// 只有控制面存活对端存在时才发包；采样不可用时发包也无意义，直接跳过并让对端按旧逻辑回落。
/// </summary>
public sealed class ActivityBeaconService : IDisposable
{
    public static readonly TimeSpan DefaultInterval = TimeSpan.FromSeconds(5);

    private readonly ConnectionManager _connections;
    private readonly ILocalIdleSource _idleSource;
    private readonly Func<bool>? _isLocallyLocked;
    private readonly Timer? _timer;
    private int _sending;
    private int _disposed;

    public ActivityBeaconService(
        ConnectionManager connections,
        ILocalIdleSource? idleSource = null,
        Func<bool>? isLocallyLocked = null,
        TimeSpan? interval = null)
    {
        _connections = connections ?? throw new ArgumentNullException(nameof(connections));
        _idleSource = idleSource ?? NullIdleSource.Instance;
        _isLocallyLocked = isLocallyLocked;

        var period = interval ?? DefaultInterval;
        _timer = new Timer(_ => SendNow(), null, period, period);
    }

    /// <summary>状态突变（锁屏 / 解锁 / 手动刷新）时立即补发一次。</summary>
    public void SendNow()
    {
        if (Volatile.Read(ref _disposed) != 0) return;
        if (Interlocked.Exchange(ref _sending, 1) != 0) return;
        _ = SendAsync();
    }

    private async Task SendAsync()
    {
        try
        {
            if (_connections.ListLivePeerNames().Count == 0) return;
            if (_idleSource.Sample() is not { } idle) return;

            var seconds = idle.TotalSeconds >= int.MaxValue ? int.MaxValue : (int)idle.TotalSeconds;
            var payload = MessageCodec.JsonBytes(new ActivityStatePayload
            {
                MachineName = LocalPeerIdentity.MachineName,
                IdleSeconds = seconds < 0 ? 0 : seconds,
                Locked = IsLocallyLocked()
            });
            await _connections.BroadcastAsync(MessageType.ActivityState, payload, requiredCap: null)
                .ConfigureAwait(false);
        }
        catch
        {
            // 心跳失败不影响主流程
        }
        finally
        {
            Interlocked.Exchange(ref _sending, 0);
        }
    }

    private bool IsLocallyLocked()
    {
        try { return _isLocallyLocked?.Invoke() == true; }
        catch { return false; }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        try { _timer?.Dispose(); } catch { /* ignore */ }
    }
}
