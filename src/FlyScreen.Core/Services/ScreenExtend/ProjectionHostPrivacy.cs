namespace FlyScreen.Services.ScreenExtend;

/// <summary>
/// 设备管理投影：Host 源机隐私屏保会话状态。
/// 显示/隐藏与锁屏由各端注入委托；仅在结束时仍处于激活态才锁屏。
/// 播放器中途关闭隐私屏会 <see cref="DismissWithoutLock"/>，之后结束不再锁屏。
/// </summary>
public sealed class ProjectionHostPrivacy
{
    private readonly object _gate = new();
    private bool _requested;
    private bool _active;

    public Action? ShowOverlay { get; set; }
    public Action? HideOverlay { get; set; }
    /// <summary>结束隐私后锁屏（不息屏）。</summary>
    public Action? LockWorkstation { get; set; }

    public bool IsRequested
    {
        get { lock (_gate) return _requested; }
    }

    public bool IsActive
    {
        get { lock (_gate) return _active; }
    }

    public void SetRequested(bool on)
    {
        lock (_gate) _requested = on;
    }

    /// <summary>Host 会话就绪后显示隐私屏（仅当请求过）。</summary>
    public void OnHostSessionReady()
    {
        bool show;
        lock (_gate)
        {
            show = _requested && !_active;
            if (show) _active = true;
        }
        if (show)
        {
            try { ShowOverlay?.Invoke(); }
            catch { /* ignore */ }
        }
    }

    /// <summary>会话中开启隐私屏（智能菜单）；结束时仍会锁屏。</summary>
    public void Enable()
    {
        bool show;
        lock (_gate)
        {
            _requested = true;
            show = !_active;
            _active = true;
        }
        if (show)
        {
            try { ShowOverlay?.Invoke(); }
            catch { /* ignore */ }
        }
    }

    /// <summary>会话中关闭隐私屏；清除激活态，结束会话时不再锁屏。</summary>
    public void DismissWithoutLock()
    {
        bool hide;
        lock (_gate)
        {
            hide = _active;
            _active = false;
            _requested = false;
        }
        if (hide)
        {
            try { HideOverlay?.Invoke(); }
            catch { /* ignore */ }
        }
    }

    /// <summary>Host 会话结束：收起隐私屏；若仍激活则锁屏。</summary>
    public void OnHostSessionEnded()
    {
        bool hide;
        bool lockNow;
        lock (_gate)
        {
            hide = _active;
            lockNow = _active;
            _active = false;
            _requested = false;
        }

        if (hide)
        {
            try { HideOverlay?.Invoke(); }
            catch { /* ignore */ }
        }

        if (lockNow)
        {
            try { LockWorkstation?.Invoke(); }
            catch { /* ignore */ }
        }
    }

    /// <summary>请求失败或未开成 Host：仅清请求，不锁屏。</summary>
    public void CancelRequest()
    {
        lock (_gate)
        {
            if (_active) return;
            _requested = false;
        }
    }
}
