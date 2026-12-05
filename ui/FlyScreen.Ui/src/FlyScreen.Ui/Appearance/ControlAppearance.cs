namespace FlyScreen.Ui.Appearance;

/// <summary>控件强调色外观，对标 WPF-UI ControlAppearance；含业务 Soft* 扩展。</summary>
public enum ControlAppearance
{
    Primary,
    Secondary,
    Info,
    Success,
    Caution,
    Danger,
    Light,
    Dark,
    Transparent,
    /// <summary>浅蓝底 + 蓝描边 + 蓝字（对标现网 SoftBlueBtn）。</summary>
    SoftPrimary,
    /// <summary>浅黄底 + 警示描边 + 警示字（对标现网 SoftWarnBtn）。</summary>
    SoftCaution
}
