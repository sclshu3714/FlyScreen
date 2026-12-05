using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using FlyScreen.Ui.Appearance;

namespace FlyScreen.Ui.Themes;

/// <summary>
/// 主题附着属性：窗体表面透明度、浮层强制实心、弹窗是否沿用背景图。
/// </summary>
public static class ThemeAssist
{
    /// <summary>
    /// 窗体表面元素的不透明度（仅背景图主题下生效；浮层忽略）。
    /// NaN 表示使用主题默认（不额外改 Opacity）。
    /// </summary>
    public static readonly DependencyProperty SurfaceOpacityProperty =
        DependencyProperty.RegisterAttached(
            "SurfaceOpacity",
            typeof(double),
            typeof(ThemeAssist),
            new PropertyMetadata(double.NaN, OnSurfaceOpacityChanged));

    /// <summary>标记为独立浮层：始终使用实心 PopupBackground，不允许透明。</summary>
    public static readonly DependencyProperty IsFlyoutProperty =
        DependencyProperty.RegisterAttached(
            "IsFlyout",
            typeof(bool),
            typeof(ThemeAssist),
            new PropertyMetadata(false, OnIsFlyoutChanged));

    /// <summary>
    /// 独立弹窗是否使用背景图透明表面。
    /// false（默认）：实心；true：仅 Wallpaper 主题下半透明。
    /// </summary>
    public static readonly DependencyProperty UseWallpaperBackgroundProperty =
        DependencyProperty.RegisterAttached(
            "UseWallpaperBackground",
            typeof(bool),
            typeof(ThemeAssist),
            new PropertyMetadata(false, OnUseWallpaperBackgroundChanged));

    public static double GetSurfaceOpacity(DependencyObject obj) =>
        (double)obj.GetValue(SurfaceOpacityProperty);

    public static void SetSurfaceOpacity(DependencyObject obj, double value) =>
        obj.SetValue(SurfaceOpacityProperty, value);

    public static bool GetIsFlyout(DependencyObject obj) =>
        (bool)obj.GetValue(IsFlyoutProperty);

    public static void SetIsFlyout(DependencyObject obj, bool value) =>
        obj.SetValue(IsFlyoutProperty, value);

    public static bool GetUseWallpaperBackground(DependencyObject obj) =>
        (bool)obj.GetValue(UseWallpaperBackgroundProperty);

    public static void SetUseWallpaperBackground(DependencyObject obj, bool value) =>
        obj.SetValue(UseWallpaperBackgroundProperty, value);

    private static void OnSurfaceOpacityChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not UIElement element) return;
        if (GetIsFlyout(d)) return;

        var opacity = (double)e.NewValue;
        if (double.IsNaN(opacity))
        {
            element.ClearValue(UIElement.OpacityProperty);
            return;
        }

        if (ThemeService.Current == ApplicationTheme.Wallpaper)
            element.Opacity = Math.Clamp(opacity, 0, 1);
        else
            element.ClearValue(UIElement.OpacityProperty);
    }

    private static void OnIsFlyoutChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if ((bool)e.NewValue)
            ApplySolidPopupSurface(d);
    }

    private static void OnUseWallpaperBackgroundChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        ApplyDialogSurface(d, (bool)e.NewValue);
    }

    /// <summary>
    /// 将浮层背景挂到实心 PopupBackgroundBrush（资源引用，随主题切换更新）。
    /// 禁止写入本地 SolidColorBrush，否则会锁死为首次应用时的颜色。
    /// </summary>
    public static void ApplySolidPopupSurface(DependencyObject target)
    {
        const string brushKey = "PopupBackgroundBrush";

        switch (target)
        {
            case Control control:
                control.SetResourceReference(Control.BackgroundProperty, brushKey);
                control.Opacity = 1;
                break;
            case Border border:
                border.SetResourceReference(Border.BackgroundProperty, brushKey);
                border.Opacity = 1;
                break;
            case Panel panel:
                panel.SetResourceReference(Panel.BackgroundProperty, brushKey);
                panel.Opacity = 1;
                break;
            case Popup popup when popup.Child is FrameworkElement fe:
                ApplySolidPopupSurface(fe);
                break;
        }
    }

    /// <summary>按是否使用壁纸为弹窗表面着色（资源引用，随主题切换更新）。</summary>
    public static void ApplyDialogSurface(DependencyObject target, bool useWallpaper)
    {
        var useWallpaperSurface = useWallpaper && ThemeService.Current == ApplicationTheme.Wallpaper;
        var brushKey = useWallpaperSurface ? "CardBackgroundBrush" : "PopupBackgroundBrush";

        switch (target)
        {
            case Control control:
                control.SetResourceReference(Control.BackgroundProperty, brushKey);
                control.Opacity = 1;
                break;
            case Border border:
                border.SetResourceReference(Border.BackgroundProperty, brushKey);
                border.Opacity = 1;
                break;
            case Panel panel:
                panel.SetResourceReference(Panel.BackgroundProperty, brushKey);
                panel.Opacity = 1;
                break;
        }

        if (target is DependencyObject d)
            SetIsFlyout(d, !useWallpaperSurface);
    }
}
