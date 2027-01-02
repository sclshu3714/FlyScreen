namespace FlyScreen.Services.Input;

/// <summary>
/// 显示拓扑刚变时，系统会挪动光标并可能把它甩到屏幕边缘。
/// 这段时间忽略贴边穿边，避免被控机把拓扑抖动当成「鼠标回到对端」。
/// </summary>
public static class EdgeCrossSuppress
{
    public const int DefaultMs = 5000;

    private static long _untilTick;

    public static bool IsActive => Environment.TickCount64 < Volatile.Read(ref _untilTick);

    public static void SuppressFor(int milliseconds = DefaultMs)
    {
        var until = Environment.TickCount64 + Math.Max(0, milliseconds);
        while (true)
        {
            var current = Volatile.Read(ref _untilTick);
            if (until <= current) return;
            if (Interlocked.CompareExchange(ref _untilTick, until, current) == current)
                return;
        }
    }
}
