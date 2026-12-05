using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FlyScreen.Ui.Appearance;
using FlyScreen.Ui.Controls;
using FlyScreen.Ui.Theme;

namespace FlyScreen.Ui.Themes;

/// <summary>运行时主题切换，对标 WPF-UI ApplicationThemeManager。</summary>
public static class ThemeService
{
    public static ApplicationTheme Current { get; private set; } = ApplicationTheme.Light;

    /// <summary>全局壁纸图（背景图主题下 FluentWindow 默认使用）。</summary>
    public static ImageSource? WallpaperImage { get; private set; }

    public static event EventHandler<ApplicationTheme>? Changed;

    /// <summary>
    /// 仅同步 <see cref="Current"/>（如 ThemesDictionary 已通过 XAML 装入色板时），不重写资源。
    /// </summary>
    public static void SyncCurrent(ApplicationTheme theme)
    {
        if (Current == theme)
            return;
        Current = theme;
        if (Application.Current?.Resources is { } appRes)
        {
            var tokens = ThemePalette.Get(theme);
            appRes["Theme.SupportsWallpaper"] = tokens.SupportsWallpaper;
            appRes["Theme.IsWallpaper"] = theme == ApplicationTheme.Wallpaper;
        }
    }

    public static void Apply(ApplicationTheme theme, FrameworkElement? root = null)
    {
        Current = theme;
        WpfDialogTheme.ActiveTheme = theme;
        var tokens = ThemePalette.Get(theme);
        var map = ThemePalette.ToColorMap(theme);
        var dictionaries = EnumerateThemeDictionaries(root);

        foreach (var dict in dictionaries)
        {
            ApplyColors(dict, map);
            ApplyLegacyAliases(dict, map);
        }

        foreach (var dict in dictionaries.OfType<ThemesDictionary>())
            dict.Theme = theme;

        // 写入应用级标志，供样式/浮层绑定
        if (Application.Current?.Resources is { } appRes)
        {
            appRes["Theme.SupportsWallpaper"] = tokens.SupportsWallpaper;
            appRes["Theme.IsWallpaper"] = theme == ApplicationTheme.Wallpaper;
            appRes[WpfDialogTheme.ThemeIdResourceKey] = theme.ToString();
            IconResources.RegisterToApplication();
        }

        RefreshWindows();
        Changed?.Invoke(null, theme);
    }

    /// <summary>设置全局壁纸；在 Wallpaper 主题下立即刷新窗体。</summary>
    public static void SetWallpaper(ImageSource? image)
    {
        WallpaperImage = image;
        RefreshWindows();
    }

    public static void SetWallpaper(Uri uri) =>
        SetWallpaper(new BitmapImage(uri));

    public static void SetWallpaper(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !System.IO.File.Exists(path))
        {
            SetWallpaper((ImageSource?)null);
            return;
        }

        var bmp = new BitmapImage();
        bmp.BeginInit();
        bmp.CacheOption = BitmapCacheOption.OnLoad;
        bmp.UriSource = new Uri(path, UriKind.Absolute);
        bmp.EndInit();
        bmp.Freeze();
        SetWallpaper(bmp);
    }

    public static void Toggle(FrameworkElement? root = null)
    {
        var next = Current switch
        {
            ApplicationTheme.Light => ApplicationTheme.Dark,
            ApplicationTheme.Dark => ApplicationTheme.Wallpaper,
            _ => ApplicationTheme.Light
        };
        Apply(next, root);
    }

    private static void RefreshWindows()
    {
        if (Application.Current is null) return;
        foreach (Window window in Application.Current.Windows)
        {
            if (window is FluentWindow fluent)
            {
                fluent.ApplyThemeChrome(Current, WallpaperImage);
            }
            else
            {
                var map = ThemePalette.ToColorMap(Current);
                window.Background = Current == ApplicationTheme.Wallpaper && WallpaperImage is not null
                    ? Brushes.Transparent
                    : BrushFrom(map["Background"]);
            }
        }
    }

    private static IEnumerable<ResourceDictionary> EnumerateThemeDictionaries(FrameworkElement? root)
    {
        if (Application.Current?.Resources is { } app)
            foreach (var d in Walk(app))
                yield return d;

        if (root?.Resources is { } local)
            foreach (var d in Walk(local))
                yield return d;
    }

    private static IEnumerable<ResourceDictionary> Walk(ResourceDictionary dict)
    {
        yield return dict;
        foreach (var child in dict.MergedDictionaries)
        foreach (var nested in Walk(child))
            yield return nested;
    }

    private static void ApplyColors(ResourceDictionary dict, IReadOnlyDictionary<string, string> map)
    {
        foreach (var (key, hex) in map)
        {
            var colorKey = key.EndsWith("Color", StringComparison.Ordinal) ? key : key + "Color";
            var brushKey = key.EndsWith("Brush", StringComparison.Ordinal) ? key : key + "Brush";
            var color = (Color)ColorConverter.ConvertFromString(hex)!;

            if (dict.Contains(colorKey))
                dict[colorKey] = color;
            if (dict.Contains(brushKey))
            {
                if (dict[brushKey] is SolidColorBrush { IsFrozen: false } mutable)
                    mutable.Color = color;
                else
                    dict[brushKey] = new SolidColorBrush(color);
            }
        }
    }

    /// <summary>写入现网同名色键（Blue / CardBg / …），无 Brush 后缀。</summary>
    private static void ApplyLegacyAliases(ResourceDictionary dict, IReadOnlyDictionary<string, string> map)
    {
        foreach (var key in ThemePalette.LegacyColorKeys)
        {
            if (!map.TryGetValue(key, out var hex))
                continue;
            var color = (Color)ColorConverter.ConvertFromString(hex)!;
            if (dict.Contains(key) && dict[key] is SolidColorBrush { IsFrozen: false } mutable)
                mutable.Color = color;
            else
                dict[key] = new SolidColorBrush(color);
        }
    }

    private static SolidColorBrush BrushFrom(string hex) =>
        new((Color)ColorConverter.ConvertFromString(hex)!);
}
