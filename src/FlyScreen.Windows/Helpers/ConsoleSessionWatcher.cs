using System.Runtime.InteropServices;

namespace FlyScreen.Helpers;

/// <summary>
/// 控制台会话的登录状态探测。
/// <para>
/// 常用于「玄鸟·守护」在登录前拉起的主程序实例：它从开机那一刻就在跑（网络/投屏/剪贴板全部在线），
/// 用户登录后 <b>不切换进程</b>，只需要知道自己现在可以出现在用户桌面上（显示窗口、挂托盘）。
/// 因此这里只做一件事：轮询当前进程所在的控制台会话有没有登录用户，登录时回调一次。
/// </para>
/// </summary>
public static class ConsoleSessionWatcher
{
    private static int _watching;
    private static readonly object _lock = new();
    private static readonly List<Action> _callbacks = new();

    /// <summary>当前进程所在会话是否有已登录的交互用户。</summary>
    public static bool IsCurrentSessionLoggedOn()
    {
        try
        {
            if (!ProcessIdToSessionId((uint)Environment.ProcessId, out var sessionId))
                return false;

            return IsSessionLoggedOn(sessionId);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>指定会话是否有已登录的交互用户（登录界面阶段用户名为空）。</summary>
    public static bool IsSessionLoggedOn(uint sessionId)
    {
        if (sessionId == 0 || sessionId == 0xFFFFFFFF)
            return false;

        var buffer = IntPtr.Zero;
        try
        {
            if (!WTSQuerySessionInformation(IntPtr.Zero, sessionId, WtsUserName, out buffer, out _))
                return false;

            var name = buffer == IntPtr.Zero ? "" : Marshal.PtrToStringUni(buffer);
            return !string.IsNullOrWhiteSpace(name);
        }
        catch
        {
            return false;
        }
        finally
        {
            if (buffer != IntPtr.Zero)
            {
                try { WTSFreeMemory(buffer); } catch { /* ignore */ }
            }
        }
    }

    /// <summary>
    /// 等当前会话出现登录用户后回调一次（已在登录状态则立刻回调）。
    /// 支持重复注册：多个回调都会在登录后依次触发，不会被后续注册覆盖。
    /// </summary>
    public static void WhenLoggedOn(Action onLoggedOn)
    {
        if (onLoggedOn == null) return;

        if (IsCurrentSessionLoggedOn())
        {
            SafeInvoke(onLoggedOn);
            return;
        }

        lock (_lock)
        {
            _callbacks.Add(onLoggedOn);
        }

        if (Interlocked.CompareExchange(ref _watching, 1, 0) != 0)
            return;

        var thread = new Thread(() =>
        {
            try
            {
                while (true)
                {
                    if (IsCurrentSessionLoggedOn())
                    {
                        List<Action> pending;
                        lock (_lock)
                        {
                            pending = new List<Action>(_callbacks);
                            _callbacks.Clear();
                        }

                        foreach (var cb in pending)
                            SafeInvoke(cb);
                        return;
                    }

                    Thread.Sleep(2000);
                }
            }
            catch
            {
                // 探测失败就放弃，不影响主程序
                lock (_lock)
                {
                    _callbacks.Clear();
                }
            }
            finally
            {
                Interlocked.Exchange(ref _watching, 0);
            }
        })
        {
            IsBackground = true,
            Name = "FlyScreen.ConsoleSessionWatch"
        };

        thread.Start();
    }

    private static void SafeInvoke(Action action)
    {
        try { action(); }
        catch { /* ignore */ }
    }

    private const int WtsUserName = 5;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool ProcessIdToSessionId(uint dwProcessId, out uint pSessionId);

    [DllImport("wtsapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool WTSQuerySessionInformation(
        IntPtr hServer,
        uint sessionId,
        int wtsInfoClass,
        out IntPtr ppBuffer,
        out int pBytesReturned);

    [DllImport("wtsapi32.dll")]
    private static extern void WTSFreeMemory(IntPtr pMemory);
}
