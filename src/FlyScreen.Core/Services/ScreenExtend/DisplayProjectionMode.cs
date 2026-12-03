namespace FlyScreen.Services.ScreenExtend;

/// <summary>
/// 投影业务方式（网络推流语义）。不再驱动本机 Win+P；
/// Internal 仅用于自建虚拟屏停止时收拢拓扑。
/// </summary>
public enum DisplayProjectionMode
{
    /// <summary>仅电脑屏幕（自建虚拟屏停止时系统侧收拢）</summary>
    Internal = 0,
    /// <summary>复制：采集所选本机物理屏并镜像推流</summary>
    Clone = 1,
    /// <summary>扩展：新建虚拟屏并推流；有真屏时不改系统扩展（物理屏请用复制）</summary>
    Extend = 2,
    /// <summary>仅第二屏幕（已从 UI 移除，旧设置会钳到 Extend）</summary>
    External = 3
}

public static class DisplayProjectionModeInfo
{
    public static string Label(DisplayProjectionMode mode) => mode switch
    {
        DisplayProjectionMode.Internal => "仅电脑屏幕",
        DisplayProjectionMode.Clone => "复制",
        DisplayProjectionMode.Extend => "扩展",
        DisplayProjectionMode.External => "扩展",
        _ => "扩展"
    };

    public static string Description(DisplayProjectionMode mode) => mode switch
    {
        DisplayProjectionMode.Clone => "采集所选本机屏幕并镜像到目标",
        DisplayProjectionMode.Extend => "只建虚拟屏推到目标；有真屏时不改系统扩展（物理屏请用复制）",
        DisplayProjectionMode.Internal => "停止投影",
        _ => "只建虚拟屏推到目标；有真屏时不改系统扩展（物理屏请用复制）"
    };

    /// <summary>弹窗字段标签：标题 - 简短说明。</summary>
    public static string LabeledDescription(string title, DisplayProjectionMode mode)
        => $"{title} - {Description(mode)}";

    /// <summary>设置/旧值钳制：仅保留复制与扩展供业务选择。</summary>
    public static DisplayProjectionMode ClampForPicker(int mode) => mode switch
    {
        1 => DisplayProjectionMode.Clone,
        _ => DisplayProjectionMode.Extend
    };

    public static DisplayProjectionMode Clamp(int mode)
        => mode is >= 0 and <= 3 ? (DisplayProjectionMode)mode : DisplayProjectionMode.Extend;

    /// <summary>弹窗下拉可选方式。</summary>
    public static IReadOnlyList<DisplayProjectionMode> PickerModes { get; } =
    [
        DisplayProjectionMode.Clone,
        DisplayProjectionMode.Extend
    ];

    [Obsolete("改用 PickerModes")]
    public static IReadOnlyList<DisplayProjectionMode> All => PickerModes;
}
