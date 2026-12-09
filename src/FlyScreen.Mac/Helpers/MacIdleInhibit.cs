using System.Runtime.InteropServices;
using FlyScreen.Mac.Permissions;
using FlyScreen.Services;

namespace FlyScreen.Mac.Helpers;

/// <summary>
/// macOS：IOPM 断言。SystemOnly 只阻止空闲睡眠；SystemAndDisplay 再阻止空闲熄屏。
/// 非 macOS（Win 调试宿主）走 SetThreadExecutionState。
/// </summary>
public static class MacIdleInhibit
{
    private const string Reason = "FlyScreen keep reachable";
    private const string TypeDisplay = "PreventUserIdleDisplaySleep";
    private const string TypeSystem = "PreventUserIdleSystemSleep";
    private const uint EsContinuous = 0x80000000;
    private const uint EsSystemRequired = 0x00000001;
    private const uint EsDisplayRequired = 0x00000002;
    private const uint AssertionLevelOn = 255;

    private static readonly object Gate = new();
    private static uint _displayAssertion;
    private static uint _systemAssertion;
    private static IdleInhibitMode _mode;
    private static Timer? _timer;

    public static void SetMode(IdleInhibitMode mode)
    {
        lock (Gate)
        {
            if (AccessibilityPermission.IsMacOS)
                SetMac(mode);
            else if (OperatingSystem.IsWindows())
                SetWindows(mode);
            else
                _mode = mode;
        }
    }

    private static void SetMac(IdleInhibitMode mode)
    {
        _mode = mode;
        if (mode == IdleInhibitMode.Off)
        {
            try { _timer?.Dispose(); } catch { /* ignore */ }
            _timer = null;
            ReleaseMacAssertions();
            return;
        }

        EnsureMacAssertions();
        _timer ??= new Timer(_ =>
        {
            lock (Gate)
            {
                if (_mode != IdleInhibitMode.Off) EnsureMacAssertions();
            }
        }, null, TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(60));
    }

    private static void EnsureMacAssertions()
    {
        try
        {
            SyncAssertion(TypeDisplay, _mode == IdleInhibitMode.SystemAndDisplay, ref _displayAssertion);
            SyncAssertion(TypeSystem, _mode != IdleInhibitMode.Off, ref _systemAssertion);
        }
        catch
        {
            // ignore
        }
    }

    private static void SyncAssertion(string typeName, bool want, ref uint id)
    {
        if (want)
        {
            if (id == 0)
                TryCreate(typeName, out id);
            return;
        }

        if (id == 0) return;
        try { IOPMAssertionRelease(id); } catch { /* ignore */ }
        id = 0;
    }

    private static void TryCreate(string typeName, out uint id)
    {
        id = 0;
        var type = CfString(typeName);
        var name = CfString(Reason);
        try
        {
            if (type == IntPtr.Zero || name == IntPtr.Zero) return;
            if (IOPMAssertionCreateWithName(type, AssertionLevelOn, name, out var created) == 0)
                id = created;
        }
        finally
        {
            if (type != IntPtr.Zero) CFRelease(type);
            if (name != IntPtr.Zero) CFRelease(name);
        }
    }

    private static void ReleaseMacAssertions()
    {
        try
        {
            if (_displayAssertion != 0)
            {
                IOPMAssertionRelease(_displayAssertion);
                _displayAssertion = 0;
            }

            if (_systemAssertion != 0)
            {
                IOPMAssertionRelease(_systemAssertion);
                _systemAssertion = 0;
            }
        }
        catch
        {
            _displayAssertion = 0;
            _systemAssertion = 0;
        }
    }

    private static void SetWindows(IdleInhibitMode mode)
    {
        _mode = mode;
        try
        {
            var flags = mode switch
            {
                IdleInhibitMode.SystemAndDisplay => EsContinuous | EsSystemRequired | EsDisplayRequired,
                IdleInhibitMode.SystemOnly => EsContinuous | EsSystemRequired,
                _ => EsContinuous
            };
            SetThreadExecutionState(flags);
        }
        catch
        {
            // ignore
        }
    }

    private static IntPtr CfString(string s)
        => CFStringCreateWithCString(IntPtr.Zero, s, 0x08000100);

    private const string IOKit = "/System/Library/Frameworks/IOKit.framework/IOKit";
    private const string CoreFoundation =
        "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";

    [DllImport(IOKit)]
    private static extern int IOPMAssertionCreateWithName(
        IntPtr assertionType, uint assertionLevel, IntPtr assertionName, out uint assertionId);

    [DllImport(IOKit)]
    private static extern int IOPMAssertionRelease(uint assertionId);

    [DllImport(CoreFoundation)]
    private static extern IntPtr CFStringCreateWithCString(IntPtr alloc, string str, uint encoding);

    [DllImport(CoreFoundation)]
    private static extern void CFRelease(IntPtr cf);

    [DllImport("kernel32.dll")]
    private static extern uint SetThreadExecutionState(uint esFlags);
}
