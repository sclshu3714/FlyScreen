using FlyScreen.Ui.Appearance;
using FlyScreen.Ui.Theme;

namespace FlyScreen.Ui.Maui;

/// <summary>
/// MAUI 主题服务。宿主将 <see cref="GetColorMap"/> 写入 Application.Resources（Color）。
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
        var map = GetColorMap(theme);
        applyToResources(map);
        ApplyListAliases(map);
        Changed?.Invoke(null, theme);
    }

    public static void Toggle(Action<IReadOnlyDictionary<string, string>> applyToResources)
    {
        var next = Current switch
        {
            ApplicationTheme.Light => ApplicationTheme.Dark,
            ApplicationTheme.Dark => ApplicationTheme.Wallpaper,
            _ => ApplicationTheme.Light
        };
        Apply(next, applyToResources);
    }

    /// <summary>写入 ListView* 语义色（与 WPF/Avalonia 同名）。</summary>
    public static void ApplyListAliases(IReadOnlyDictionary<string, string> map)
    {
        var app = Application.Current;
        if (app?.Resources is null) return;

        void Alias(string name, string sourceKey)
        {
            if (!map.TryGetValue(sourceKey, out var hex)) return;
            var color = Color.FromArgb(hex);
            app.Resources[name] = color;
            app.Resources[$"{name}Brush"] = color;
        }

        Alias("ListViewHeaderBackground", "Layer");
        Alias("ListViewHeaderHover", "ControlFillHover");
        Alias("ListViewRowHover", "ControlFillHover");
        Alias("ListViewRowSelected", "AccentLight");
        Alias("ListViewGridLine", "StrokeSecondary");
        Alias("ListViewHeaderForeground", "TextPrimary");

        // 兼容 *Brush 键名
        Alias("ListViewHeaderBackgroundBrush", "Layer");
        Alias("ListViewHeaderHoverBrush", "ControlFillHover");
        Alias("ListViewRowHoverBrush", "ControlFillHover");
        Alias("ListViewRowSelectedBrush", "AccentLight");
        Alias("ListViewGridLineBrush", "StrokeSecondary");
        Alias("ListViewHeaderForegroundBrush", "TextPrimary");

        // TabView 向日葵条带语义色（随主题令牌）
        Alias("TabViewStripBackground", "FillSecondary");
        Alias("TabViewContentBackground", "Background");
        Alias("TabViewItemInactive", "LayerAlt");
        Alias("TabViewItemActive", "CardBackground");
        Alias("TabViewItemHover", "ControlFillHover");
        Alias("TabViewSeparator", "StrokeSecondary");
        Alias("TabViewChromeHover", "ControlFillHover");
        Alias("TabViewIcon", "TextSecondary");
        Alias("TabViewHeaderForeground", "TextPrimary");
        Alias("TabViewCloseHover", "ControlFillPressed");
    }
}
