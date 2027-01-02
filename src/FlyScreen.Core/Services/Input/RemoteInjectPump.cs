namespace FlyScreen.Services.Input;

/// <summary>
/// 把对端键鼠注入从 TCP 接收循环挪到独立线程。
/// 接收循环里同步 SendInput 会等待低级钩子返回；对端满速转发鼠标时接收停摆，控制会话容易被拆掉。
/// 绝对移动只保留最新坐标；相对位移累加；按键/滚轮保持顺序，且先落地尚未注入的移动。
/// </summary>
public static class RemoteInjectPump
{
    private static readonly object Gate = new();
    private static readonly Queue<Action> Ordered = new();
    private static readonly AutoResetEvent Signal = new(false);
    private static Action? _pendingAbsMove;
    private static Action<int, int>? _pendingRelApply;
    private static int _pendingRelDx;
    private static int _pendingRelDy;
    private static int _started;

    public static void PostAbsoluteMove(Action apply)
    {
        ArgumentNullException.ThrowIfNull(apply);
        EnsureStarted();
        lock (Gate)
        {
            _pendingAbsMove = apply;
            _pendingRelApply = null;
            _pendingRelDx = 0;
            _pendingRelDy = 0;
        }

        Signal.Set();
    }

    public static void PostRelativeMove(int dx, int dy, Action<int, int> apply)
    {
        ArgumentNullException.ThrowIfNull(apply);
        if (dx == 0 && dy == 0) return;
        EnsureStarted();
        lock (Gate)
        {
            _pendingRelDx += dx;
            _pendingRelDy += dy;
            _pendingRelApply = apply;
            _pendingAbsMove = null;
        }

        Signal.Set();
    }

    public static void PostOrdered(Action apply)
    {
        ArgumentNullException.ThrowIfNull(apply);
        EnsureStarted();
        lock (Gate)
        {
            // 先把尚未注入的移动收进有序队列，再排按键/滚轮，避免后到的位移抢到点击前面
            FlushPendingToOrderedLocked();
            Ordered.Enqueue(apply);
        }

        Signal.Set();
    }

    private static void EnsureStarted()
    {
        if (Interlocked.CompareExchange(ref _started, 1, 0) != 0)
            return;

        var t = new Thread(PumpMain)
        {
            IsBackground = true,
            Name = "FlyScreen.RemoteInject",
            Priority = ThreadPriority.AboveNormal
        };
        t.Start();
    }

    private static void PumpMain()
    {
        while (true)
        {
            Signal.WaitOne(8);
            while (TryTake(out var work))
            {
                try { work(); }
                catch
                {
                    // 单次注入失败不能停泵，否则后续键鼠全部卡住
                }
            }
        }
    }

    private static bool TryTake(out Action work)
    {
        lock (Gate)
        {
            if (Ordered.Count > 0)
            {
                work = Ordered.Dequeue();
                return true;
            }

            if (_pendingAbsMove != null)
            {
                work = _pendingAbsMove;
                _pendingAbsMove = null;
                return true;
            }

            if (_pendingRelApply != null && (_pendingRelDx != 0 || _pendingRelDy != 0))
            {
                var dx = _pendingRelDx;
                var dy = _pendingRelDy;
                var apply = _pendingRelApply;
                _pendingRelDx = 0;
                _pendingRelDy = 0;
                work = () => apply(dx, dy);
                return true;
            }
        }

        work = null!;
        return false;
    }

    private static void FlushPendingToOrderedLocked()
    {
        if (_pendingAbsMove != null)
        {
            Ordered.Enqueue(_pendingAbsMove);
            _pendingAbsMove = null;
        }

        if (_pendingRelApply != null && (_pendingRelDx != 0 || _pendingRelDy != 0))
        {
            var dx = _pendingRelDx;
            var dy = _pendingRelDy;
            var apply = _pendingRelApply;
            _pendingRelDx = 0;
            _pendingRelDy = 0;
            Ordered.Enqueue(() => apply(dx, dy));
        }
    }
}
