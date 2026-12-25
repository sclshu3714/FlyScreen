using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Text;
using FlyScreen.Services;

namespace FlyScreen.Input;

/// <summary>
/// 穿边拖文件时读取本机选中路径（管理员下 Explorer 拖放进不了接收条时的兜底）。
/// <para>
/// 低频：不在每次全局左键按下时起线程；仅在靠近屏幕外缘且按住左键时
/// <see cref="PrefetchIfNeeded"/> / <see cref="TryGet"/> 才读 Shell。
/// 全程复用一条后台 STA，避免调试器刷「FlyScreen.DragPaths 已退出」。
/// </para>
/// </summary>
public static class WindowsDragPaths
{
    /// <summary>给资源管理器留出创建拖影的时间。</summary>
    private const int ShellReadDelayMs = 160;

    /// <summary>贴边后等待 OLE / Shell 快照的最长时间。超时才允许按纯鼠标穿边。</summary>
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
    private static int _loggedGeneration;
    private static int _prefetchMissLogged;

    /// <summary>仅记录按下时刻；不读 Shell、不起线程。</summary>
    public static void NoteButtonDown()
    {
        if (GetCursorPos(out var pt))
            NoteButtonDown(pt.X, pt.Y);
        else
            NoteButtonDownAt(GetForegroundWindow());
    }

    /// <summary>注入或钩子给出屏幕坐标时，按光标下窗口记录按下。</summary>
    public static void NoteButtonDown(int x, int y)
        => NoteButtonDownAt(WindowFromPoint(new POINT { X = x, Y = y }));

    private static void NoteButtonDownAt(IntPtr hwnd)
    {
        Volatile.Write(ref _buttonDownTick, Environment.TickCount64);
        // 记下按下时所在窗口：穿边时前台可能已不是资源管理器，仍要读当初那扇窗口的活动标签。
        _sourceHwnd = hwnd != IntPtr.Zero ? hwnd : GetForegroundWindow();
        // 新的一次按下必须重新读选中项：清掉上一次残留的快照，并让在途 STA 读取失效，
        // 否则穿边吞掉左键抬起、快照未清时，本次拖拽会沿用上次选中/复制的文件。
        Interlocked.Increment(ref _generation);
        Interlocked.Exchange(ref _prefetchMissLogged, 0);
        lock (Gate) _snapshot = [];
        // 同步清掉 OLE 接收条记住的路径；TryGet 优先读它，不清会沿用上次拖放项（如盘符 D:）。
        EdgeFileDragCapture.ClearPaths();
        // 按下后立刻后台预读。穿边判定不能在 TryGet 里同步等 Shell COM。
        PrefetchIfNeeded();
    }

    public static void NoteButtonUp()
    {
        Interlocked.Increment(ref _generation);
        Interlocked.Exchange(ref _prefetchQueued, 0);
        // 松开后必须再 NoteButtonDown，否则 TryGet/Prefetch 一律失败。
        // 穿边放下时会吞掉 LBUTTONUP，GetAsyncKeyState 可能仍报按下，
        // 若此处不清空，回到本机再穿边会把仍选中的项当成新拖拽再次复制。
        Volatile.Write(ref _buttonDownTick, 0);
        _sourceHwnd = IntPtr.Zero;
        lock (Gate) _snapshot = [];
        EdgeFileDragCapture.ClearPaths();
    }

    /// <summary>
    /// 靠近屏幕边缘且按住左键时调用：后台预读选中项，供稍后穿边 <see cref="TryGet"/> 使用。
    /// </summary>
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
                {
                    if (Interlocked.Exchange(ref _prefetchMissLogged, 1) == 0)
                    {
                        try { AppLog.Info("穿边拖放：按下窗口不是资源管理器/桌面，等待 Shell 快照"); } catch { /* ignore */ }
                    }
                    return;
                }

                if (TryReadShell(foreground, out var paths)
                    && generation == Volatile.Read(ref _generation)
                    && Volatile.Read(ref _buttonDownTick) != 0
                    && paths.Length > 0)
                {
                    lock (Gate) _snapshot = paths;
                }
                else if (Interlocked.Exchange(ref _prefetchMissLogged, 1) == 0)
                {
                    try { AppLog.Info("穿边拖放：Shell 预读未拿到选中项"); } catch { /* ignore */ }
                }
            }
            catch
            {
                // 预读失败由穿边时 TryGet 再扫
            }
            finally
            {
                Interlocked.Exchange(ref _prefetchQueued, 0);
            }
        });
    }

    /// <summary>
    /// 取当前拖拽路径。<b>不在调用线程上等 Shell COM</b>：同步扫资源管理器会超过
    /// LowLevelHooksTimeout，钩子被系统摘掉，表现为拖不出本机。
    /// 未就绪时只踢一次后台预读，由调用方在贴边等待窗口内重试。
    /// </summary>
    public static bool TryGet(out string[] paths)
    {
        // 无当前按下会话：禁止读选中项 / 快照，避免松手后二次穿边误触发复制
        if (Volatile.Read(ref _buttonDownTick) == 0)
        {
            paths = [];
            return false;
        }

        if (EdgeFileDragCapture.TryCopyPaths(out paths) && paths.Length > 0)
        {
            LogOnce("OLE 接收条", paths);
            return true;
        }

        lock (Gate)
        {
            if (_snapshot.Length > 0)
            {
                paths = _snapshot.ToArray();
                LogOnce("Shell 快照", paths);
                return true;
            }
        }

        PrefetchIfNeeded();
        paths = [];
        return false;
    }

    /// <summary>
    /// 被控端收到 Pull 时在线程池等待快照。可阻塞，勿在钩子线程调用。
    /// 注入按下若漏记，仍按当前光标补一次按下会话。
    /// </summary>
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

    private static void LogOnce(string source, string[] paths)
    {
        var generation = Volatile.Read(ref _generation);
        if (Interlocked.Exchange(ref _loggedGeneration, generation) == generation)
            return;
        try { AppLog.Info($"穿边拖放：路径来自 {source} [{Format(paths)}]"); } catch { /* ignore */ }
    }

    private static string Format(string[] paths)
        => string.Join(", ", paths.Select(p => $"'{p}'(len={p.Length})"));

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
                catch { /* 调用方超时或预读失败 */ }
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

    private static bool IsShellFolder(IntPtr hwnd)
    {
        var buf = new StringBuilder(64);
        for (var h = hwnd; h != IntPtr.Zero; h = GetParent(h))
        {
            buf.Clear();
            if (GetClassName(h, buf, buf.Capacity) == 0) continue;
            var name = buf.ToString();
            if (name is "CabinetWClass" or "ExploreWClass" or "Progman" or "WorkerW" or "SHELLDLL_DefView")
                return true;
        }

        return false;
    }

    private static bool TryReadShell(IntPtr foreground, out string[] paths)
    {
        paths = [];
        if (!WindowsShellExplorer.TryGetSelectedPaths(foreground, out paths) || paths.Length == 0)
            return false;
        try { AppLog.Info($"穿边拖放：活动标签选中项 [{string.Join(", ", paths.Select(p => $"'{p}'"))}]"); } catch { /* ignore */ }
        return true;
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
