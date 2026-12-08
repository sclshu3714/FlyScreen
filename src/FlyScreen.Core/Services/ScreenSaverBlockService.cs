using FlyScreen.Models;
using FlyScreen.Services.Network;

namespace FlyScreen.Services;

/// <summary>
/// 有存活对端时阻止本机空闲睡眠/休眠，保证锁屏后仍可远程解锁。
/// 「阻止屏保」开启且本机未锁屏时，额外阻止息屏；已锁屏则允许显示器熄灭。
/// </summary>
public sealed class ScreenSaverBlockService : IDisposable
{
    private readonly AppSettings _settings;
    private readonly ConnectionManager _connections;
    private readonly Action<IdleInhibitMode> _setMode;
    private readonly Func<bool>? _isLocallyLocked;
    private readonly object _gate = new();
    private IdleInhibitMode _mode;
    private bool _disposed;

    public ScreenSaverBlockService(
        AppSettings settings,
        ConnectionManager connections,
        Action<IdleInhibitMode> setMode,
        Func<bool>? isLocallyLocked = null)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _connections = connections ?? throw new ArgumentNullException(nameof(connections));
        _setMode = setMode ?? throw new ArgumentNullException(nameof(setMode));
        _isLocallyLocked = isLocallyLocked;
        _connections.PeerLinkChanged += OnPeerLinkChanged;
    }

    public bool IsActive
    {
        get { lock (_gate) return _mode != IdleInhibitMode.Off; }
    }

    public IdleInhibitMode Mode
    {
        get { lock (_gate) return _mode; }
    }

    public void Refresh()
    {
        if (_disposed) return;
        var want = ComputeMode();
        bool changed;
        lock (_gate)
        {
            if (_disposed) return;
            changed = want != _mode;
            _mode = want;
        }

        if (!changed) return;
        try { _setMode(want); }
        catch { /* ignore platform failures */ }
    }

    private IdleInhibitMode ComputeMode()
    {
        if (!HasLivePeer()) return IdleInhibitMode.Off;
        // 已锁屏允许息屏；未锁屏且开启「阻止屏保」时继续阻止息屏。
        if (_settings.BlockScreenSaver && !IsLocallyLocked())
            return IdleInhibitMode.SystemAndDisplay;
        return IdleInhibitMode.SystemOnly;
    }

    private bool IsLocallyLocked()
    {
        try { return _isLocallyLocked?.Invoke() == true; }
        catch { return false; }
    }

    private bool HasLivePeer()
    {
        try
        {
            return _connections.ListLivePeerNames().Count > 0;
        }
        catch
        {
            return false;
        }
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
        if (_disposed) return;
        _disposed = true;
        try { _connections.PeerLinkChanged -= OnPeerLinkChanged; } catch { /* ignore */ }
        lock (_gate)
        {
            if (_mode == IdleInhibitMode.Off) return;
            _mode = IdleInhibitMode.Off;
        }

        try { _setMode(IdleInhibitMode.Off); } catch { /* ignore */ }
    }
}
