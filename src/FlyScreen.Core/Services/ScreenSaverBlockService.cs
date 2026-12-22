using FlyScreen.Models;
using FlyScreen.Services.Idle;
using FlyScreen.Services.Network;

namespace FlyScreen.Services;

/// <summary>
/// 「阻止其他机器屏保」聚合策略：
/// 有存活对端且组内**至少一台机器正在被使用**时，全组阻止屏保 / 息屏；
/// 全组都离开（或已锁屏）时只放行息屏与屏保，**始终阻止睡眠**，保证连接一直在。
/// 本机已锁屏即视为用户离开本机，不再被组内其他机器拖成长亮（本机正在作 Host 投影时除外）。
/// 关闭本项时仍阻止空闲睡眠，保证对端可随时远程唤醒解锁。
/// 判定本身是纯函数（<see cref="IdleBlockPolicy"/>），本类只负责采样、定时与落地。
/// </summary>
public sealed class ScreenSaverBlockService : IDisposable
{
    /// <summary>本地判定周期：比心跳（5s）更密，保证对端离开后能及时放行。</summary>
    public static readonly TimeSpan DefaultPollInterval = TimeSpan.FromSeconds(2);

    /// <summary>对端心跳过期：超时未刷新按「已离开」处理，避免崩溃端把整组钉在长亮。</summary>
    public static readonly TimeSpan PeerActivityTimeout = TimeSpan.FromSeconds(15);

    private readonly AppSettings _settings;
    private readonly ConnectionManager _connections;
    private readonly Action<IdleInhibitMode> _setMode;
    private readonly Func<bool>? _isLocallyLocked;
    private readonly Func<bool>? _isProjectingHost;
    private readonly ILocalIdleSource _idleSource;
    private readonly Timer? _timer;
    private readonly object _gate = new();
    private IdleInhibitMode _mode;
    private int _disposed;

    public ScreenSaverBlockService(
        AppSettings settings,
        ConnectionManager connections,
        Action<IdleInhibitMode> setMode,
        Func<bool>? isLocallyLocked = null,
        ILocalIdleSource? idleSource = null,
        TimeSpan? pollInterval = null,
        Func<bool>? isProjectingHost = null)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _connections = connections ?? throw new ArgumentNullException(nameof(connections));
        _setMode = setMode ?? throw new ArgumentNullException(nameof(setMode));
        _isLocallyLocked = isLocallyLocked;
        _isProjectingHost = isProjectingHost;
        _idleSource = idleSource ?? NullIdleSource.Instance;

        _connections.PeerLinkChanged += OnPeerLinkChanged;

        var period = pollInterval ?? DefaultPollInterval;
        _timer = new Timer(_ => Refresh(), null, period, period);
    }

    public bool IsActive
    {
        get { lock (_gate) return _mode != IdleInhibitMode.Off; }
    }

    public IdleInhibitMode Mode
    {
        get { lock (_gate) return _mode; }
    }

    /// <summary>立即重算一次（启动、收到同步、锁屏变化等外部触发）。</summary>
    public void Refresh()
    {
        if (Volatile.Read(ref _disposed) != 0) return;

        IdleInhibitMode want;
        try
        {
            want = ComputeMode();
        }
        catch
        {
            return;
        }

        bool changed;
        lock (_gate)
        {
            if (Volatile.Read(ref _disposed) != 0) return;
            changed = want != _mode;
            _mode = want;
        }

        if (!changed) return;
        try { _setMode(want); }
        catch { /* ignore platform failures */ }
    }

    private IdleInhibitMode ComputeMode()
    {
        var peers = SafeLivePeerNames();
        var localLocked = SafeLocalLocked();
        // 本机已锁屏但仍在本机作 Host 出流时不算「已离开」：显示器一关，部分显卡的桌面复制会黑屏，
        // 对端立刻看不到画面（屏保投影会失效）。会话结束即恢复正常判定。
        var lockCountsAsLeft = localLocked && !SafeIsProjectingHost();

        var participants = new List<IdleParticipant>(peers.Count + 1)
        {
            new(true, localLocked, SafeLocalIdle(), false)
        };

        foreach (var peer in peers)
            participants.Add(BuildPeerParticipant(peer));

        return IdleBlockPolicy.Evaluate(
            peers.Count > 0,
            _settings.BlockScreenSaver,
            _settings.ReleaseWhenAllIdle,
            _settings.IdleActiveSeconds,
            participants,
            NeedsKeepAliveWithoutPeer(),
            lockCountsAsLeft);
    }

    private bool SafeIsProjectingHost()
    {
        try { return _isProjectingHost?.Invoke() == true; }
        catch { return false; }
    }

    /// <summary>
    /// 没有在线对端时是否仍要保活：本机作中继节点、或已注册到信令服务（服务行已连上）。
    /// 这两种情况睡下去就等于掉线，对端再也找不回来。
    /// </summary>
    private bool NeedsKeepAliveWithoutPeer()
    {
        try
        {
            if (_settings.ActAsRelayNode) return true;
            return (_settings.ConnectionEndpoints ?? [])
                .Any(e => e.Kind == ConnectionEndpoint.KindRelay
                          && e.State == ConnectionEndpoint.StateConnected
                          && !string.IsNullOrWhiteSpace(e.Address));
        }
        catch
        {
            return false;
        }
    }

    private IdleParticipant BuildPeerParticipant(string peer)
    {
        var locked = _connections.GetPeerScreenLocked(peer);
        var sample = _connections.GetPeerIdle(peer);
        // 从未上报 → 旧端：按「未锁即视为在用途」回落；上报过但过期 → 视为已离开
        return sample is { } s
            ? new IdleParticipant(false, locked, s.Idle, s.Age > PeerActivityTimeout)
            : new IdleParticipant(false, locked, null, false);
    }

    private IReadOnlyList<string> SafeLivePeerNames()
    {
        try { return _connections.ListLivePeerNames(); }
        catch { return Array.Empty<string>(); }
    }

    private TimeSpan? SafeLocalIdle()
    {
        try { return _idleSource.Sample(); }
        catch { return null; }
    }

    private bool SafeLocalLocked()
    {
        try { return _isLocallyLocked?.Invoke() == true; }
        catch { return false; }
    }

    private void OnPeerLinkChanged(string name, bool outbound, bool inbound)
    {
        _ = name;
        _ = outbound;
        _ = inbound;
        Refresh();
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        try { _connections.PeerLinkChanged -= OnPeerLinkChanged; } catch { /* ignore */ }
        try { _timer?.Dispose(); } catch { /* ignore */ }

        lock (_gate)
        {
            if (_mode == IdleInhibitMode.Off) return;
            _mode = IdleInhibitMode.Off;
        }

        try { _setMode(IdleInhibitMode.Off); } catch { /* ignore */ }
    }
}
