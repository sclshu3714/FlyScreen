namespace FlyScreen.LockInput;

/// <summary>
/// 缓存「当前是否在安全桌面」（UAC/锁屏 Winlogon）。
/// 通过锁屏助手查询；助手未开时无法可靠探测。
/// </summary>
public static class SecureDesktopState
{
    private static readonly object Gate = new();
    private static long _nextProbeMs;
    private static bool _secure;
    private static string? _name;
    private static int _probeRunning;

    /// <summary>最近一次探测到的输入桌面名。</summary>
    public static string? LastDesktopName
    {
        get { lock (Gate) return _name; }
    }

    /// <summary>是否应走助手抓屏/注入（非 Default，或会话已锁屏）。</summary>
    public static bool ShouldUseHelper
    {
        get
        {
            if (!LockScreenInputBridge.HelperEnabled)
                return false;
            if (LockScreenSession.IsLocked)
                return true;
            return IsNonDefaultInputDesktop;
        }
    }

    public static bool IsNonDefaultInputDesktop
    {
        get
        {
            if (!LockScreenInputBridge.HelperEnabled)
                return false;

            var now = Environment.TickCount64;
            bool secure;
            bool due;
            lock (Gate)
            {
                secure = _secure;
                due = now >= _nextProbeMs;
                if (due)
                    _nextProbeMs = now + 400;
            }

            if (!due)
                return secure;

            // 仅一个探测者同步查询（锁外），其它调用方立刻返回缓存，避免鼠标被 desktop 查询堵住
            if (Interlocked.CompareExchange(ref _probeRunning, 1, 0) != 0)
                return secure;

            try
            {
                if (LockScreenInputClient.TryQueryDesktop(out var name, out var nextSecure))
                {
                    lock (Gate)
                    {
                        _name = name;
                        _secure = nextSecure;
                        return nextSecure;
                    }
                }
            }
            finally
            {
                Interlocked.Exchange(ref _probeRunning, 0);
            }

            return secure;
        }
    }

    /// <summary>强制下次重新探测（投影开始/结束时可调用）。</summary>
    public static void Invalidate()
    {
        lock (Gate)
            _nextProbeMs = 0;
    }
}
