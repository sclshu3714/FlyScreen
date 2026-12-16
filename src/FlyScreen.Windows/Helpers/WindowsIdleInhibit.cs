using System.Runtime.InteropServices;
using FlyScreen.Native;
using FlyScreen.Services;

namespace FlyScreen.Helpers;

/// <summary>
/// Windows 空闲抑制。全部 <c>SetThreadExecutionState</c> 调用固定在同一线程，
/// 以便 <c>ES_CONTINUOUS</c> 能覆盖上一次状态。
/// <see cref="IdleInhibitMode.SystemOnly"/> 只带 <c>ES_SYSTEM_REQUIRED</c>（允许息屏）；
/// <see cref="IdleInhibitMode.SystemAndDisplay"/> 再加 <c>ES_DISPLAY_REQUIRED</c>，并周期性零位移重置屏保计时。
/// </summary>
public static class WindowsIdleInhibit
{
    private const uint EsContinuous = 0x80000000;
    private const uint EsSystemRequired = 0x00000001;
    private const uint EsDisplayRequired = 0x00000002;

    private static readonly object Gate = new();
    private static readonly AutoResetEvent Signal = new(false);
    private static Thread? _thread;
    private static IdleInhibitMode _mode;
    private static int _lastNudgeTick;

    /// <summary>最近一次零位移 SendInput 的产生的 TickCount；供 <see cref="WindowsIdleSource"/> 滤掉自噪声。</summary>
    public static uint LastNudgeTick => unchecked((uint)Volatile.Read(ref _lastNudgeTick));

    public static void SetMode(IdleInhibitMode mode)
    {
        lock (Gate)
        {
            _mode = mode;
            EnsureThread();
        }

        Signal.Set();
    }

    private static void EnsureThread()
    {
        if (_thread is { IsAlive: true }) return;
        _thread = new Thread(Loop)
        {
            IsBackground = true,
            Name = "FlyScreen.IdleInhibit"
        };
        _thread.SetApartmentState(ApartmentState.MTA);
        _thread.Start();
    }

    private static void Loop()
    {
        while (true)
        {
            IdleInhibitMode mode;
            lock (Gate) mode = _mode;
            Apply(mode);
            if (mode == IdleInhibitMode.SystemAndDisplay)
                TryNudgeMouse();
            if (mode == IdleInhibitMode.Off)
                Signal.WaitOne(Timeout.Infinite);
            else
                Signal.WaitOne(TimeSpan.FromSeconds(30));
        }
    }

    private static void Apply(IdleInhibitMode mode)
    {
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

    /// <summary>相对移动 0：重置 LastInput。仅在同时阻止息屏时调用，避免把已允许的息屏计时清掉。</summary>
    private static void TryNudgeMouse()
    {
        try
        {
            // 先记 tick 再注入：让空闲采样能把这次注入识别为自身噪声
            Volatile.Write(ref _lastNudgeTick, unchecked((int)unchecked((uint)Environment.TickCount)));

            var input = new NativeMethods.INPUT
            {
                type = NativeMethods.INPUT_MOUSE,
                U = new NativeMethods.InputUnion
                {
                    mi = new NativeMethods.MOUSEINPUT
                    {
                        dx = 0,
                        dy = 0,
                        mouseData = 0,
                        dwFlags = NativeMethods.MOUSEEVENTF_MOVE,
                        time = 0,
                        dwExtraInfo = IntPtr.Zero
                    }
                }
            };
            NativeMethods.SendInput(1, [input], Marshal.SizeOf<NativeMethods.INPUT>());
        }
        catch
        {
            // ignore
        }
    }

    [DllImport("kernel32.dll")]
    private static extern uint SetThreadExecutionState(uint esFlags);
}
