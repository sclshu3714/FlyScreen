using FlyScreen.Ui.Appearance;
using FlyScreen.Ui.Theme;

namespace FlyScreen.Ui.Maui;

/// <summary>兼容旧名：转发到 <see cref="ThemeService"/>。</summary>
public static class ThemeBridge
{
    public static ApplicationTheme Current => ThemeService.Current;

    public static ThemeTokens CurrentTokens => ThemePalette.Get(Current);

    public static IReadOnlyDictionary<string, string> GetColorMap(ApplicationTheme theme = ApplicationTheme.Light) =>
        ThemeService.GetColorMap(theme);

    public static void Apply(ApplicationTheme theme) =>
        ThemeService.Apply(theme, _ => { });
}
