using Avalonia;
using Avalonia.Media;
using Avalonia.Styling;
using FlyScreen.Ui.Appearance;
using FlyScreen.Ui.Avalonia.Controls;
using FlyScreen.Ui.Theme;
using Thickness = Avalonia.Thickness;
using CornerRadius = Avalonia.CornerRadius;

namespace FlyScreen.Ui.Avalonia;

/// <summary>Avalonia 主题服务：将 Core 令牌写入 Application 资源。</summary>
public static class ThemeService
{
    public static ApplicationTheme Current { get; private set; } = ApplicationTheme.Light;

    /// <summary>主题切换后触发；代码绘制的列表行需据此刷新刷子。</summary>
    public static event EventHandler<ApplicationTheme>? Changed;

    public static void Apply(ApplicationTheme theme, Application? app = null)
    {
        Current = theme;
        app ??= Application.Current;
        if (app is null) return;

        var tokens = ThemePalette.Get(theme);
        var map = ThemePalette.ToColorMap(theme);
        foreach (var (key, hex) in map)
        {
            var brush = new SolidColorBrush(Color.Parse(hex));
            app.Resources[$"{key}Brush"] = brush;
            app.Resources[key] = brush;
        }

        AvaloniaIcon.RegisterToApplication();
        app.Resources["Space.Xs"] = ThemeMetrics.SpaceXs;
        app.Resources["Space.Sm"] = ThemeMetrics.SpaceSm;
        app.Resources["Space.Md"] = ThemeMetrics.SpaceMd;
        app.Resources["Space.Lg"] = ThemeMetrics.SpaceLg;
        app.Resources["Control.Height"] = ThemeMetrics.ControlHeight;
        app.Resources["Button.MinWidth"] = ThemeMetrics.ButtonMinWidth;

        // ListView / GridView 语义刷（与 WPF Colors.*.xaml 同名）
        void Alias(string name, string sourceKey)
        {
            if (app.Resources.TryGetValue($"{sourceKey}Brush", out var b) && b is IBrush brush)
                app.Resources[name] = brush;
        }

        Alias("ListViewHeaderBackgroundBrush", "Layer");
        Alias("ListViewHeaderHoverBrush", "ControlFillHover");
        Alias("ListViewRowHoverBrush", "ControlFillHover");
        Alias("ListViewRowSelectedBrush", "AccentLight");
        Alias("ListViewGridLineBrush", "StrokeSecondary");
        Alias("ListViewHeaderForegroundBrush", "TextPrimary");

        // TabView：条带深 / 激活与内容同色
        Alias("TabViewStripBackgroundBrush", "Background");
        Alias("TabViewContentBackgroundBrush", "CardBackground");
        Alias("TabViewItemInactiveBrush", "ControlFillPressed");
        Alias("TabViewItemActiveBrush", "CardBackground");
        Alias("TabViewItemHoverBrush", "ControlFillHover");
        Alias("TabViewSeparatorBrush", "StrokeSecondary");
        Alias("TabViewChromeHoverBrush", "ControlFillHover");
        Alias("TabViewIconBrush", "TextSecondary");
        Alias("TabViewHeaderForegroundBrush", "TextPrimary");
        Alias("TabViewCloseHoverBrush", "ControlFillPressed");

        // 现网 Theme 兼容别名已在 ToColorMap（Blue/CardBg…）写入 key + keyBrush
        app.Resources["PlaybackAccentBrush"] = new SolidColorBrush(Color.Parse("#00D4C8"));
        app.Resources["PlaybackTrackBgBrush"] = new SolidColorBrush(Color.Parse("#66FFFFFF"));

        app.Resources["CornerRadiusSmall"] = new CornerRadius(4);
        app.Resources["CornerRadiusMedium"] = new CornerRadius(8);
        app.Resources["ControlHeight"] = 34d;
        app.Resources["ListViewCellPadding"] = new Thickness(12, 8, 12, 8);

        app.Resources["Theme.SupportsWallpaper"] = tokens.SupportsWallpaper;
        app.RequestedThemeVariant = theme == ApplicationTheme.Dark
            ? ThemeVariant.Dark
            : ThemeVariant.Light;

        Changed?.Invoke(null, theme);
    }

    public static void Toggle(Application? app = null)
    {
        var next = Current switch
        {
            ApplicationTheme.Light => ApplicationTheme.Dark,
            ApplicationTheme.Dark => ApplicationTheme.Wallpaper,
            _ => ApplicationTheme.Light
        };
        Apply(next, app);
    }
}
