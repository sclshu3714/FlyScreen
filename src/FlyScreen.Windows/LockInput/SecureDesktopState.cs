namespace FlyScreen.LockInput;

/// <summary>
/// 缓存输入桌面，以及当前该走普通录屏还是登录/UAC 安全桌面抓屏。
/// </summary>
public static class SecureDesktopState
{
    private static readonly object Gate = new();
    private static long _nextProbeMs;
    private static bool _secure;
    private static bool _loginCredential;
    private static string? _name;
    private static int _probeRunning;
    private static long _lastOkMs;
    private static bool? _pendingLogin;

    /// <summary>最近一次探测到的输入桌面名。</summary>
    public static string? LastDesktopName
    {
        get { lock (Gate) return _name; }
    }

    /// <summary>
    /// 登录凭据页或 UAC：普通 DXGI 看不到密码框 / 同意框，改走安全桌面 JPEG。
    /// 息屏、屏保、锁屏欢迎页走普通录屏。
    /// </summary>
    public static bool ShouldCaptureSecureDesktop
    {
        get
        {
            LockScreenSession.SyncFromOsThrottled();
            if (LockScreenSession.IsConsentUiRunning())
                return true;

            // 已登录且未锁屏时走普通录屏。会话 0 助手若误报登录页，主程序会改走助手抓屏，桌面投影就会一直没有画面。
            if (!LockScreenSession.IsLocked
                && !LockScreenSession.IsLogonUiRunning()
                && FlyScreen.Helpers.ConsoleSessionWatcher.IsCurrentSessionLoggedOn())
                return false;

            if (LockScreenInputBridge.HelperPipeReady && TryProbeHelperDesktop(out _, out var login))
                return login;

            return false;
        }
    }

    /// <summary>
    /// 本机就能判断的登录/UAC 画面。屏保和锁屏欢迎页不算。
    /// </summary>
    public static bool LooksLocallySecure()
        => ShouldCaptureSecureDesktop;

    /// <summary>
    /// 键鼠是否走助手。锁屏、屏保、登录页、UAC 的输入桌面都不是普通 Default，
    /// 与抓屏分流分开，避免欢迎页点击落空。
    /// </summary>
    public static bool ShouldRouteSecureInput
    {
        get
        {
            LockScreenSession.SyncFromOsThrottled();
            if (LockScreenSession.IsSecurePromptRunning())
                return true;
            if (SecureDesktopInjector.IsScreenSaverRunning())
                return true;
            try
            {
                if (!FlyScreen.Helpers.ConsoleSessionWatcher.IsCurrentSessionLoggedOn())
                    return true;
            }
            catch { /* ignore */ }

            if (LockScreenInputBridge.HelperPipeReady && TryProbeHelperDesktop(out var helperSecure, out _))
                return helperSecure;

            return LockScreenSession.IsLocked;
        }
    }

    /// <summary>是否应走助手注入。</summary>
    public static bool ShouldUseHelper
        => LockScreenInputBridge.HelperEnabled && ShouldRouteSecureInput;

    public static bool IsNonDefaultInputDesktop
        => TryProbeHelperDesktop(out var secure, out _) && secure;

    /// <summary>向助手查询当前输入桌面。短暂失败时沿用刚才的结论，避免登录页闪回普通录屏。</summary>
    private static bool TryProbeHelperDesktop(out bool secure, out bool loginCredential)
    {
        secure = false;
        loginCredential = false;
        if (!LockScreenInputBridge.HelperPipeReady)
            return false;

        var now = Environment.TickCount64;
        bool cachedSecure;
        bool cachedLogin;
        bool due;
        lock (Gate)
        {
            cachedSecure = _secure;
            cachedLogin = _loginCredential;
            due = now >= _nextProbeMs;
            if (due)
                _nextProbeMs = now + 400;
        }

        if (!due)
        {
            secure = cachedSecure;
            loginCredential = cachedLogin;
            return _name != null;
        }

        if (Interlocked.CompareExchange(ref _probeRunning, 1, 0) != 0)
        {
            secure = cachedSecure;
            loginCredential = cachedLogin;
            return _name != null;
        }

        try
        {
            if (LockScreenInputClient.TryQueryDesktop(out var name, out var nextSecure, out var nextLogin))
            {
                lock (Gate)
                {
                    _name = name;
                    _secure = nextSecure;
                    _loginCredential = StabilizeLogin(nextLogin);
                    _lastOkMs = Environment.TickCount64;
                    nextLogin = _loginCredential;
                }

                secure = nextSecure;
                loginCredential = nextLogin;
                return true;
            }
        }
        finally
        {
            Interlocked.Exchange(ref _probeRunning, 0);
        }

        // 探测偶发失败时沿用刚才的登录结论，避免登录页掉回普通录屏后密码框消失。
        lock (Gate)
        {
            if (_name != null
                && Environment.TickCount64 - _lastOkMs <= 2500
                && (LockScreenSession.IsLogonUiRunning() || _loginCredential))
            {
                secure = _secure;
                loginCredential = _loginCredential;
                return true;
            }

            _secure = false;
            _loginCredential = false;
            _pendingLogin = null;
        }

        return false;
    }

    /// <summary>连续两次探测一致才切换，避免锁屏欢迎页和登录页来回抢抓屏通道。</summary>
    private static bool StabilizeLogin(bool nextLogin)
    {
        if (nextLogin == _loginCredential)
        {
            _pendingLogin = null;
            return nextLogin;
        }

        if (_pendingLogin == nextLogin)
        {
            _pendingLogin = null;
            return nextLogin;
        }

        _pendingLogin = nextLogin;
        return _loginCredential;
    }

    /// <summary>强制下次重新探测（投影开始/结束时可调用）。</summary>
    public static void Invalidate()
    {
        lock (Gate)
            _nextProbeMs = 0;
    }
}
