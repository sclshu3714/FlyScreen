using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Text;

#pragma warning disable CA1416 // 仅 Windows 穿屏拖文件调用，入口已判断操作系统

namespace FlyScreen.Mac.Input;

/// <summary>
/// Windows 上穿边拖文件：靠近屏幕外缘时读资源管理器当前选中路径。
/// 调试器会把短命 STA 线程显示成已退出，所以读路径的线程一直活着。
/// </summary>
internal static class WindowsShellDragPaths
{
    private const int ShellReadDelayMs = 160;
    public const int EdgePathWaitMs = 1800;

    private static readonly object Gate = new();
    private static readonly object StaGate = new();
    private static readonly ConcurrentQueue<Action> StaJobs = new();
    private static readonly AutoResetEvent StaKick = new(false);
    private static string[] _snapshot = [];
    private static int _generation;
    private static int _prefetchQueued;
    private static long _buttonDownTick;
    private static IntPtr _sourceHwnd;
    private static Thread? _sta;

    public static void NoteButtonDown()
    {
        if (GetCursorPos(out var pt))
            NoteButtonDown(pt.X, pt.Y);
        else
            NoteButtonDownAt(GetForegroundWindow());
    }

    public static void NoteButtonDown(int x, int y)
        => NoteButtonDownAt(WindowFromPoint(new POINT { X = x, Y = y }));

    private static void NoteButtonDownAt(IntPtr hwnd)
    {
        Volatile.Write(ref _buttonDownTick, Environment.TickCount64);
        _sourceHwnd = hwnd != IntPtr.Zero ? hwnd : GetForegroundWindow();
        // 新的一次按下必须重新读选中项：清掉上一次残留快照并使在途 STA 读取失效，
        // 避免吞掉左键抬起、快照未清时本次拖拽沿用上次选中/复制的文件。
        Interlocked.Increment(ref _generation);
        lock (Gate) _snapshot = [];
        PrefetchIfNeeded();
    }

    public static void NoteButtonUp()
    {
        Interlocked.Increment(ref _generation);
        Interlocked.Exchange(ref _prefetchQueued, 0);
        // 松开后必须再按下；避免吞掉 LBUTTONUP 后 GetAsyncKeyState 粘滞导致二次穿边复制
        Volatile.Write(ref _buttonDownTick, 0);
        _sourceHwnd = IntPtr.Zero;
        lock (Gate) _snapshot = [];
    }

    public static void PrefetchIfNeeded()
    {
        var downTick = Volatile.Read(ref _buttonDownTick);
        if (downTick == 0) return;

        lock (Gate)
        {
            if (_snapshot.Length > 0) return;
        }

        if (Interlocked.CompareExchange(ref _prefetchQueued, 1, 0) != 0)
            return;

        var generation = Volatile.Read(ref _generation);
        var foreground = SourceWindow();

        PostSta(() =>
        {
            try
            {
                var wait = (int)(ShellReadDelayMs - (Environment.TickCount64 - downTick));
                if (wait is > 0 and < 500)
                    Thread.Sleep(wait);
                if (generation != Volatile.Read(ref _generation))
                    return;
                if (Volatile.Read(ref _buttonDownTick) == 0)
                    return;
                if (!IsShellFolder(foreground))
                    return;
                if (TryReadShell(foreground, out var paths)
                    && generation == Volatile.Read(ref _generation)
                    && Volatile.Read(ref _buttonDownTick) != 0
                    && paths.Length > 0)
                {
                    lock (Gate) _snapshot = paths;
                }
            }
            catch
            {
                // 穿边时 TryGet 再扫一次
            }
            finally
            {
                Interlocked.Exchange(ref _prefetchQueued, 0);
            }
        });
    }

    public static bool TryGet(out string[] paths)
    {
        if (Volatile.Read(ref _buttonDownTick) == 0)
        {
            paths = [];
            return false;
        }

        lock (Gate)
        {
            if (_snapshot.Length > 0)
            {
                paths = _snapshot.ToArray();
                return true;
            }
        }

        PrefetchIfNeeded();
        paths = [];
        return false;
    }

    public static string[] CaptureForOffer()
    {
        if (Volatile.Read(ref _buttonDownTick) == 0)
            NoteButtonDown();

        var deadline = Environment.TickCount64 + EdgePathWaitMs;
        while (Environment.TickCount64 < deadline)
        {
            if (TryGet(out var paths) && paths.Length > 0)
                return paths;
            Thread.Sleep(40);
        }

        return TryGet(out var last) ? last : [];
    }

    private static void PostSta(Action work)
    {
        EnsureSta();
        StaJobs.Enqueue(work);
        StaKick.Set();
    }

    private static void EnsureSta()
    {
        if (Volatile.Read(ref _sta) != null) return;
        lock (StaGate)
        {
            if (_sta != null) return;
            _sta = new Thread(StaLoop)
            {
                IsBackground = true,
                Name = "FlyScreen.EdgeDragPaths"
            };
            _sta.SetApartmentState(ApartmentState.STA);
            _sta.Start();
        }
    }

    private static void StaLoop()
    {
        while (true)
        {
            StaKick.WaitOne();
            while (StaJobs.TryDequeue(out var work))
            {
                try { work(); }
                catch { /* 预读失败 */ }
            }
        }
    }

    private static IntPtr SourceWindow()
    {
        var recorded = _sourceHwnd;
        if (recorded != IntPtr.Zero && IsShellFolder(recorded))
            return recorded;
        return GetForegroundWindow();
    }

    private static bool TryReadShell(IntPtr foreground, out string[] paths)
        => WindowsShellExplorer.TryGetSelectedPaths(foreground, out paths);

    private static bool IsShellFolder(IntPtr hwnd)
    {
        var buf = new StringBuilder(64);
        for (var h = hwnd; h != IntPtr.Zero; h = GetParent(h))
        {
            buf.Clear();
            if (GetClassName(h, buf, buf.Capacity) == 0) continue;
            if (buf.ToString() is "CabinetWClass" or "ExploreWClass" or "Progman" or "WorkerW" or "SHELLDLL_DefView")
                return true;
        }

        return false;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern IntPtr GetParent(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT pt);

    [DllImport("user32.dll")]
    private static extern IntPtr WindowFromPoint(POINT pt);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hwnd, StringBuilder name, int count);

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }
}
