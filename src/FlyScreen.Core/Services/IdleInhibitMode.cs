namespace FlyScreen.Services;

/// <summary>
/// 本机空闲抑制强度。
/// 睡眠/休眠无法在断线后可靠唤醒，因此有存活对端时至少保持 <see cref="SystemOnly"/>。
/// </summary>
public enum IdleInhibitMode
{
    /// <summary>不抑制。无存活对端时使用，允许空闲睡眠与息屏。</summary>
    Off = 0,

    /// <summary>阻止空闲睡眠和休眠，允许显示器熄灭。</summary>
    SystemOnly = 1,

    /// <summary>阻止空闲睡眠、休眠，并阻止屏保与息屏。</summary>
    SystemAndDisplay = 2,
}
