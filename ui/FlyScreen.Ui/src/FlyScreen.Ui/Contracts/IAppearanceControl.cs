using FlyScreen.Ui.Appearance;

namespace FlyScreen.Ui.Contracts;

/// <summary>带 ControlAppearance 的控件契约，对标 WPF-UI IAppearanceControl。</summary>
public interface IAppearanceControl
{
    ControlAppearance Appearance { get; set; }
}

/// <summary>可设置图标的控件契约，对标 WPF-UI IIconControl。</summary>
public interface IIconControl
{
    object? Icon { get; set; }
}

/// <summary>随主题变化的控件契约。</summary>
public interface IThemeControl
{
    ApplicationTheme CurrentTheme { get; }
}
