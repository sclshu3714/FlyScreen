using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace FlyScreen.LockInput;

/// <summary>本机会话锁屏状态（SessionSwitch + 输入桌面探测）。</summary>
public static class LockScreenSession
{
    private static int _started;
    private static volatile bool _locked;
    private static long _nextSyncMs;

    public static bool IsLocked => _locked;

    public static event Action<bool>? Changed;

    public static void EnsureStarted()
    {
        if (Interlocked.Exchange(ref _started, 1) != 0)
        {
            // 已订阅时仍同步一次，避免启动前已锁屏漏事件
            SyncFromOs();
            return;
        }

        try
        {
            SystemEvents.SessionSwitch += OnSessionSwitch;
            SyncFromOs();
        }
        catch
        {
            Interlocked.Exchange(ref _started, 0);
        }
    }

    /// <summary>
    /// 用当前输入桌面校正锁屏标志。SessionSwitch 在订阅前已发生时 <see cref="IsLocked"/> 会一直为 false。
    /// </summary>
    public static void SyncFromOs()
    {
        try
        {
            var locked = ProbeOsLocked();
            _nextSyncMs = Environment.TickCount64 + 400;
            if (_locked == locked) return;
            _locked = locked;
            SecureDesktopState.Invalidate();
            try { Changed?.Invoke(locked); } catch { /* ignore */ }
            if (!locked)
                LockScreenInputClient.Reset();
        }
        catch
        {
            // ignore
        }
    }

    /// <summary>抓屏前短间隔校正。点锁屏进入登录页不会触发 SessionSwitch。</summary>
    public static void SyncFromOsThrottled()
    {
        if (Environment.TickCount64 < _nextSyncMs) return;
        SyncFromOs();
    }

    private static void OnSessionSwitch(object sender, SessionSwitchEventArgs e)
    {
        var locked = _locked;
        if (e.Reason == SessionSwitchReason.SessionLock)
            locked = true;
        else if (e.Reason is SessionSwitchReason.SessionUnlock
                 or SessionSwitchReason.ConsoleConnect
                 or SessionSwitchReason.SessionLogon)
            locked = false;
        else
            return;

        if (_locked == locked) return;
        _locked = locked;
        SecureDesktopState.Invalidate();
        try { Changed?.Invoke(locked); } catch { /* ignore */ }
        if (!locked)
            LockScreenInputClient.Reset();
    }

    /// <summary>
    /// 登录前没有交互用户；锁屏/登录时输入桌面不是 Default。
    /// 用户进程 OpenInputDesktop 常失败。只认 Winlogon 会把登录前会话判成未锁屏。
    /// </summary>
    private static bool ProbeOsLocked()
    {
        var loggedOn = true;
        try { loggedOn = FlyScreen.Helpers.ConsoleSessionWatcher.IsCurrentSessionLoggedOn(); }
        catch { /* 探测失败时继续看输入桌面 */ }

        var desktop = OpenInputDesktop(0, false, DesktopReadObjects);
        if (desktop == IntPtr.Zero)
            return DecideLocked(loggedOn, openFailed: true, desktopName: null, _locked);

        try
        {
            return DecideLocked(loggedOn, openFailed: false, GetDesktopName(desktop), _locked);
        }
        finally
        {
            try { CloseDesktop(desktop); } catch { /* ignore */ }
        }
    }

    /// <summary>锁屏判定。登录前一律视为需要安全桌面采集。</summary>
    internal static bool DecideLocked(bool sessionLoggedOn, bool openFailed, string? desktopName, bool previousLocked)
    {
        if (!sessionLoggedOn) return true;
        if (IsSecurePromptRunning()) return true;
        if (SecureDesktopInjector.IsScreenSaverRunning()) return true;
        if (openFailed) return true;
        if (string.IsNullOrEmpty(desktopName)) return previousLocked;
        return !desktopName.Equals("Default", StringComparison.OrdinalIgnoreCase);
    }

    private static long _logonProbeMs;
    private static bool _logonRunning;
    private static long _consentProbeMs;
    private static bool _consentRunning;

    /// <summary>登录页、锁屏或 UAC 提示正在显示。这些界面都在 Winlogon 安全桌面。</summary>
    internal static bool IsSecurePromptRunning()
        => IsLogonUiRunning() || IsConsentUiRunning();

    /// <summary>登录页 / 锁屏欢迎页期间 LogonUI 在跑。点进密码框不会触发 SessionSwitch。</summary>
    internal static bool IsLogonUiRunning()
        => ProbeProcess("LogonUI", ref _logonProbeMs, ref _logonRunning);

    /// <summary>UAC 同意框由 consent.exe 画在安全桌面。普通 DXGI 看不到这层窗口。</summary>
    internal static bool IsConsentUiRunning()
        => ProbeProcess("consent", ref _consentProbeMs, ref _consentRunning);

    private static bool ProbeProcess(string processName, ref long nextProbeMs, ref bool running)
    {
        var now = Environment.TickCount64;
        if (now < nextProbeMs)
            return running;

        try
        {
            var list = System.Diagnostics.Process.GetProcessesByName(processName);
            try { running = list.Length > 0; }
            finally
            {
                foreach (var p in list) p.Dispose();
            }
        }
        catch
        {
            running = false;
        }

        nextProbeMs = now + 400;
        return running;
    }

    private static string GetDesktopName(IntPtr desktop)
    {
        var needed = 0;
        GetUserObjectInformation(desktop, UoiName, IntPtr.Zero, 0, ref needed);
        if (needed <= 0) return "";

        var buffer = Marshal.AllocHGlobal(needed);
        try
        {
            if (!GetUserObjectInformation(desktop, UoiName, buffer, needed, ref needed))
                return "";
            return Marshal.PtrToStringUni(buffer)?.TrimEnd('\0') ?? "";
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private const int UoiName = 2;
    private const uint DesktopReadObjects = 0x0001;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr OpenInputDesktop(uint dwFlags, bool fInherit, uint dwDesiredAccess);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool CloseDesktop(IntPtr hDesktop);

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool GetUserObjectInformation(
        IntPtr hObj, int nIndex, IntPtr pvInfo, int nLength, ref int lpnLengthNeeded);
}
