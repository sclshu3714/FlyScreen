using System.Windows;
using System.Windows.Media;
using FlyScreen.Ui.Appearance;
using FlyScreen.Ui.Theme;

namespace FlyScreen.Ui.Themes;

/// <summary>
/// 工具/插件弹窗主题：自定义壁纸主题的半透明表面不能直接拷自主窗，
/// 须用 <see cref="ThemePalette.ForDialog"/> 实心色板。
/// </summary>
public static class WpfDialogTheme
{
    public const string ThemeIdResourceKey = "Theme.Id";

    public static ApplicationTheme ActiveTheme { get; set; } = ApplicationTheme.Light;

    public static void ApplyTo(FrameworkElement target, ApplicationTheme? theme = null)
    {
        ArgumentNullException.ThrowIfNull(target);

        theme ??= ResolveTheme();
        var map = new Dictionary<string, string>(ThemePalette.ToColorMap(ThemePalette.ForDialog(theme.Value)), StringComparer.Ordinal);
        foreach (var (key, hex) in ThemePalette.GetSurfaceExtraColors(theme.Value))
            map[key] = hex;

        var rd = target.Resources;
        foreach (var (key, hex) in map)
            rd[key] = new SolidColorBrush(Parse(hex));

        if (target is Window win)
        {
            win.Background = (Brush)rd["WinBg"];
            win.Foreground = (Brush)rd["Text"];
        }
    }

    public static ApplicationTheme ResolveTheme()
    {
        if (Application.Current?.Resources[ThemeIdResourceKey] is string id)
        {
            if (Enum.TryParse<ApplicationTheme>(id, true, out var parsed))
                return parsed;
            if (string.Equals(id, "Custom", StringComparison.OrdinalIgnoreCase))
                return ApplicationTheme.Wallpaper;
        }

        return ThemeService.Current;
    }

    private static Color Parse(string hex)
        => (Color)ColorConverter.ConvertFromString(hex)!;
}
