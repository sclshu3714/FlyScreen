using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Text;
using FlyScreen.Native;
using FlyScreen.Services.Input;

namespace FlyScreen.Input;

/// <summary>
/// 采集游戏判定所需的原始证据。全部是只读 Win32 查询：
/// 不打开游戏进程的内存、不注入、不挂钩、不读显卡驱动，反作弊看不到本程序。
/// </summary>
public static class GameModeProbe
{
    private const int ProcessNameCacheMs = 30_000;
    private const int ProcessNameCacheLimit = 256;
    private static readonly ConcurrentDictionary<int, (string Name, long Tick)> ProcessNameCache = new();

    /// <summary>
    /// 采样一次。
    /// </summary>
    /// <param name="cursorHiddenBySelf">光标是本程序主动隐藏的（控远端/非活动机），不能当成游戏特征。</param>
    /// <param name="userInputRecently">最近一个采样窗口内出现过真实（非注入）键鼠输入。</param>
    /// <param name="idleTooLong">连续无真实输入已超过空闲阈值。</param>
    public static GameProbeSample Capture(bool cursorHiddenBySelf, bool userInputRecently, bool idleTooLong)
    {
        var empty = new GameProbeSample
        {
            UserInputRecently = userInputRecently,
            IdleTooLong = idleTooLong
        };

        var hwnd = NativeMethods.GetForegroundWindow();
        if (hwnd == IntPtr.Zero) return empty;

        NativeMethods.GetWindowThreadProcessId(hwnd, out var pid);
        var self = pid != 0 && pid == (uint)Environment.ProcessId;

        var exStyle = NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE);
        var toolWindow = (exStyle & (NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE)) != 0;
        var style = NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWL_STYLE);
        var frameless = (style & (NativeMethods.WS_CAPTION | NativeMethods.WS_THICKFRAME)) == 0;

        var (exclusive, busy, presentation) = ReadShellState();
        var cursorVisible = ReadCursorVisible();

        return empty with
        {
            ForegroundOwnedBySelf = self,
            WindowFullscreen = ForegroundFullscreen.IsWindowFullscreen(hwnd),
            FramelessWindow = frameless,
            WindowCloaked = ReadCloaked(hwnd),
            ToolWindow = toolWindow,
            ExclusiveFullScreen = exclusive,
            ShellBusy = busy,
            PresentationMode = presentation,
            CursorClipped = ReadCursorClipped(),
            // 光标不可见：只有不是本程序隐藏的、且系统确实报告不显示，才算游戏特征
            CursorHidden = !cursorVisible && !cursorHiddenBySelf,
            ProcessName = self ? "" : ReadProcessName(pid),
            WindowClass = ReadClassName(hwnd)
        };
    }

    private static (bool Exclusive, bool Busy, bool Presentation) ReadShellState()
    {
        try
        {
            // 返回 S_OK 时 state 有效；失败一律当「没有信号」
            if (NativeMethods.SHQueryUserNotificationState(out var state) < 0)
                return (false, false, false);

            return (state == NativeMethods.QUNS_RUNNING_D3D_FULL_SCREEN,
                state == NativeMethods.QUNS_BUSY,
                state == NativeMethods.QUNS_PRESENTATION_MODE);
        }
        catch
        {
            return (false, false, false);
        }
    }

    private static bool ReadCursorVisible()
    {
        try
        {
            var info = new NativeMethods.CURSORINFO
            {
                cbSize = Marshal.SizeOf<NativeMethods.CURSORINFO>()
            };
            if (!NativeMethods.GetCursorInfo(ref info)) return true;
            return (info.flags & NativeMethods.CURSOR_SHOWING) != 0;
        }
        catch
        {
            return true;
        }
    }

    /// <summary>光标被限制在小于虚拟桌面的矩形内。单屏独占全屏时会等于屏幕，判不出来，故只作辅助证据。</summary>
    private static bool ReadCursorClipped()
    {
        try
        {
            if (!NativeMethods.GetClipCursor(out var clip)) return false;
            VirtualScreen.GetBounds(out var left, out var top, out var width, out var height);
            return clip.Left > left
                   || clip.Top > top
                   || clip.Right < left + width
                   || clip.Bottom < top + height;
        }
        catch
        {
            return false;
        }
    }

    private static bool ReadCloaked(IntPtr hwnd)
    {
        try
        {
            // S_OK(0) 且 cloaked != 0 才算被遮蔽；老系统不支持该属性时按可见处理
            return NativeMethods.DwmGetWindowAttribute(
                       hwnd, NativeMethods.DWMWA_CLOAKED, out var cloaked, sizeof(int)) == 0
                   && cloaked != 0;
        }
        catch
        {
            return false;
        }
    }

    private static string ReadClassName(IntPtr hwnd)
    {
        try
        {
            var buffer = new StringBuilder(256);
            var length = NativeMethods.GetClassName(hwnd, buffer, buffer.Capacity);
            return length > 0 ? buffer.ToString(0, length) : "";
        }
        catch
        {
            return "";
        }
    }

    private static string ReadProcessName(uint pid)
    {
        var now = Environment.TickCount64;
        if (ProcessNameCache.TryGetValue((int)pid, out var cached) && now - cached.Tick < ProcessNameCacheMs)
            return cached.Name;

        var name = QueryProcessName(pid);
        if (ProcessNameCache.Count > ProcessNameCacheLimit) ProcessNameCache.Clear();
        ProcessNameCache[(int)pid] = (name, now);
        return name;
    }

    private static string QueryProcessName(uint pid)
    {
        var handle = NativeMethods.OpenProcess(NativeMethods.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (handle == IntPtr.Zero) return "";
        try
        {
            var buffer = new StringBuilder(1024);
            uint size = (uint)buffer.Capacity;
            if (!NativeMethods.QueryFullProcessImageName(handle, 0, buffer, ref size)) return "";
            return GameModeClassifier.Normalize(buffer.ToString(0, (int)Math.Min(size, (uint)buffer.Capacity)));
        }
        catch
        {
            return "";
        }
        finally
        {
            _ = NativeMethods.CloseHandle(handle);
        }
    }
}
