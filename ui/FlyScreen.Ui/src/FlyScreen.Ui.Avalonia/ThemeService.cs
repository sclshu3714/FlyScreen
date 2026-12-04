using Avalonia;
using Avalonia.Media;
using Avalonia.Styling;
using FlyScreen.Ui.Appearance;
using FlyScreen.Ui.Theme;

namespace FlyScreen.Ui.Avalonia;

/// <summary>Avalonia 主题服务：将 Core 令牌写入 Application 资源。</summary>
public static class ThemeService
{
    public static ApplicationTheme Current { get; private set; } = ApplicationTheme.Light;

    public static void Apply(ApplicationTheme theme, Application? app = null)
    {
        Current = theme;
        app ??= Application.Current;
        if (app is null) return;

        var tokens = ThemePalette.Get(theme);
        var map = ThemePalette.ToColorMap(tokens);
        foreach (var (key, hex) in map)
        {
            var brush = new SolidColorBrush(Color.Parse(hex));
            app.Resources[$"{key}Brush"] = brush;
            app.Resources[key] = brush;
        }

        app.Resources["Theme.SupportsWallpaper"] = tokens.SupportsWallpaper;
        app.RequestedThemeVariant = theme == ApplicationTheme.Dark
            ? ThemeVariant.Dark
            : ThemeVariant.Light;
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
