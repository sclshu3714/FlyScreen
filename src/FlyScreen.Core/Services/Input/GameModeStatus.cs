namespace FlyScreen.Services.Input;

/// <summary>
/// 游戏模式的进程内运行状态（哪台机器只有一份输入路由，静态快照足够）。
/// 界面只读这里，不必为它扩展各端平台服务接口；回调可能在输入线程，订阅方自行切线程。
/// </summary>
public static class GameModeStatus
{
    private static int _active;
    private static volatile string _process = "";

    /// <summary>当前是否处于游戏模式（穿边跨屏已暂停、钩子已摘除）。</summary>
    public static bool Active => Volatile.Read(ref _active) != 0;

    /// <summary>最近判定的前台进程名（小写、无 .exe）。</summary>
    public static string ProcessName => _process;

    public static event Action? Changed;

    /// <summary>由输入路由在状态变化时写入。</summary>
    public static void Publish(bool active, string? processName)
    {
        var name = processName ?? "";
        var changed = Active != active || !string.Equals(_process, name, StringComparison.Ordinal);
        Volatile.Write(ref _active, active ? 1 : 0);
        _process = name;
        if (!changed) return;
        try { Changed?.Invoke(); }
        catch { /* 订阅方异常不能打断输入线程 */ }
    }

    public static void Reset() => Publish(false, "");
}
