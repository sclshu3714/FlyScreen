using FlyScreen.Ui.Appearance;
using FlyScreen.Ui.Theme;

namespace FlyScreen.Ui.Maui;

/// <summary>
/// MAUI 主题服务。宿主将 <see cref="GetColorMap"/> 写入 Application.Resources（Color / SolidColorBrush）。
/// </summary>
public static class ThemeService
{
    public static ApplicationTheme Current { get; private set; } = ApplicationTheme.Light;

    public static event EventHandler<ApplicationTheme>? Changed;

    public static IReadOnlyDictionary<string, string> GetColorMap(ApplicationTheme? theme = null) =>
        ThemePalette.ToColorMap(ThemePalette.Get(theme ?? Current));

    public static void Apply(ApplicationTheme theme, Action<IReadOnlyDictionary<string, string>> applyToResources)
    {
        Current = theme;
        applyToResources(GetColorMap(theme));
        Changed?.Invoke(null, theme);
    }

    public static void Toggle(Action<IReadOnlyDictionary<string, string>> applyToResources) =>
        Apply(Current == ApplicationTheme.Dark ? ApplicationTheme.Light : ApplicationTheme.Dark, applyToResources);
}
