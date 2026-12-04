namespace FlyScreen.Ui.Appearance;

/// <summary>应用主题，对标 WPF-UI ApplicationTheme。</summary>
public enum ApplicationTheme
{
    Light,
    Dark,
    /// <summary>
    /// 背景图样式：窗体可自定义壁纸；直接布局在窗体上的表面允许透明；
    /// 独立浮层（下拉面板/菜单等）始终实心；独立弹窗可选是否沿用壁纸透明。
    /// </summary>
    Wallpaper,
    Unknown
}
