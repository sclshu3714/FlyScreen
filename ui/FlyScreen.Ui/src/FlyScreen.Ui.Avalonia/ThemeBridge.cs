using FlyScreen.Ui.Appearance;
using FlyScreen.Ui.Theme;

namespace FlyScreen.Ui.Avalonia;

/// <summary>
/// Avalonia 主题挂接骨架。后续将令牌映射到 Avalonia ResourceDictionary。
/// </summary>
public static class ThemeBridge
{
    public static ApplicationTheme Current { get; private set; } = ApplicationTheme.Light;

    public static ThemeTokens CurrentTokens => ThemePalette.Get(Current);

    public static IReadOnlyDictionary<string, string> GetColorMap(ApplicationTheme theme = ApplicationTheme.Light) =>
        ThemePalette.ToColorMap(ThemePalette.Get(theme));

    public static void Apply(ApplicationTheme theme) => Current = theme;
}
