namespace FlyScreen.LockInput;

/// <summary>
/// 注入路由：锁屏或 UAC 等安全桌面且助手可用时走命名管道；否则返回 false 由调用方走本机 SendInput。
/// </summary>
public static class LockScreenInputBridge
{
    /// <summary>设置开启且服务在跑时为 true。</summary>
    public static bool HelperEnabled { get; set; }

    private static long _pipeProbeMs;
    private static bool _pipeAlive;

    /// <summary>助手管道可用。服务已在跑但主程序尚未标上 HelperEnabled 时，锁屏仍要能注入。</summary>
    public static bool HelperPipeReady
    {
        get
        {
            if (HelperEnabled)
                return true;

            var now = Environment.TickCount64;
            if (now < _pipeProbeMs)
                return _pipeAlive;

            _pipeAlive = LockScreenInputClient.TryPing();
            _pipeProbeMs = now + (_pipeAlive ? 1000 : 400);
            return _pipeAlive;
        }
    }

    public static bool ShouldRouteToHelper
    {
        get
        {
            if (!SecureDesktopState.ShouldRouteSecureInput)
                return false;
            // 守护刚装上或主程序先于服务启动时，锁屏仍直接走管道，避免远程点击落在 Default 桌面。
            return HelperPipeReady;
        }
    }

    public static bool TryMoveAbsoluteNormalized(double nx, double ny)
        => ShouldRouteToHelper && LockScreenInputClient.TryMoveAbsoluteNormalized(nx, ny);

    public static bool TryMoveRelative(int dx, int dy)
        => ShouldRouteToHelper && LockScreenInputClient.TryMoveRelative(dx, dy);

    public static bool TryMouseButton(int button, bool down)
        => ShouldRouteToHelper && LockScreenInputClient.TryMouseButton(button, down);

    public static bool TryMouseWheel(int delta, bool horizontal)
        => ShouldRouteToHelper && LockScreenInputClient.TryMouseWheel(delta, horizontal);

    public static bool TryKey(ushort vk, bool down, bool extended)
        => ShouldRouteToHelper && LockScreenInputClient.TryKey(vk, down, extended);

    public static bool TryInsertText(string text)
        => ShouldRouteToHelper && LockScreenInputClient.TryInsertText(text);
}
