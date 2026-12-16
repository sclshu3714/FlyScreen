using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using FlyScreen.Services;
using FlyScreen.Ui.Appearance;
using FlyScreen.Ui.Theme;

namespace FlyScreen.DesktopUi.Helpers;

/// <summary>
/// Avalonia 界面主题：色值/令牌来自控件库 <see cref="ThemePalette"/>，按已注册主题覆写 WinParity 画刷，
/// 并切换 Fluent RequestedThemeVariant。
/// </summary>
public static class DesktopThemeService
{
    // 业务主题 id 仍是 Light / Dark / Custom；Custom 对应控件库 ApplicationTheme.Wallpaper
    public const string Light = "Light";
    public const string Dark = "Dark";
    public const string Custom = "Custom";

    public static string Current { get; private set; } = Light;

    // 上次真正刷过资源树的目标（主题 + 壁纸 + 窗口），同目标再 Apply 只同步壁纸层
    private static string? _appliedKey;
    private static WeakReference<Window>? _appliedWindow;

    /// <summary>业务主题 id → 控件库主题。</summary>
    public static ApplicationTheme ResolveTheme(string? theme) => theme switch
    {
        Dark => ApplicationTheme.Dark,
        Custom => ApplicationTheme.Wallpaper,
        _ => ApplicationTheme.Light
    };

    /// <summary>控件库主题 → 业务主题 id。</summary>
    public static string ThemeId(ApplicationTheme theme) => theme switch
    {
        ApplicationTheme.Dark => Dark,
        ApplicationTheme.Wallpaper => Custom,
        _ => Light
    };

    public static bool IsDark(string? theme) => ResolveTheme(theme) == ApplicationTheme.Dark;

    /// <summary>是否支持主界面背景图（仅 Custom / Wallpaper）。</summary>
    public static bool SupportsWallpaper(string? theme) => ResolveTheme(theme) == ApplicationTheme.Wallpaper;

    /// <summary>主题下拉项（业务主题 id + 本地化键）。</summary>
    public sealed record ThemeOption(string Id, string DisplayLocKey);

    public static readonly IReadOnlyList<ThemeOption> Options = new[]
    {
        new ThemeOption(Light, "Sys.StyleLight"),
        new ThemeOption(Dark, "Sys.StyleDark"),
        new ThemeOption(Custom, "Sys.StyleCustom")
    };

    public static void Apply(string? theme, Window? window = null, string? wallpaperPath = null, bool force = false)
    {
        var appTheme = ResolveTheme(theme);
        Current = ThemeId(appTheme);
        var dark = appTheme == ApplicationTheme.Dark;
        var supportsWallpaper = appTheme == ApplicationTheme.Wallpaper;

        // 主题与壁纸都没变：只同步壁纸层，跳过资源重写与 Invalidate
        var resolvedWallpaper = UiWallpaperStore.ResolveExisting(wallpaperPath);
        var applyKey = Current + "|" + (resolvedWallpaper ?? "");
        if (!force && window != null
            && string.Equals(applyKey, _appliedKey, StringComparison.Ordinal)
            && _appliedWindow != null && _appliedWindow.TryGetTarget(out var appliedWindow)
            && ReferenceEquals(appliedWindow, window))
        {
            ApplyWallpaper(window, supportsWallpaper, wallpaperPath);
            return;
        }

        var app = Application.Current;
        if (app != null)
            app.RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light;

        // 控件库主题服务：写入 TextPrimaryBrush / AccentBrush 等“令牌 + Brush”双键、
        // 列表别名与尺寸令牌，并把 RequestedThemeVariant 切到对应明暗；
        // 此前只写了现网别名键，库控件取不到 *Brush 资源。
        if (app != null)
            FlyScreen.Ui.Avalonia.ThemeService.Apply(appTheme, app);

        var map = ThemePalette.ToColorMap(appTheme);
        foreach (var (key, hex) in map)
            Set(key, hex);
        // Fluent ComboBox 下拉用独立键；自定义壁纸主题须跟实心 PopupBg
        if (map.TryGetValue("PopupBg", out var popupBg))
            Set("ComboBoxDropDownBackground", popupBg);

        window ??= TryGetMainWindow();
        if (window == null) return;

        window.Foreground = Brush("Text") ?? window.Foreground;
        // 主窗 + 壁纸：衬底透明以透壁纸；子对话框请用 ApplyToChildWindow（实心）
        if (window.Background is not SolidColorBrush { Color.A: 0 })
            window.Background = supportsWallpaper
                ? Brushes.Transparent
                : Brush("WinBg") ?? window.Background;

        ApplyWallpaper(window, supportsWallpaper, wallpaperPath);
        window.InvalidateVisual();

        _appliedKey = applyKey;
        _appliedWindow = new WeakReference<Window>(window);
    }

    /// <summary>壁纸缓存（路径 → 文件时间/长度/位图），避免每次「应用」都重新解码整图。</summary>
    private static readonly Dictionary<string, (DateTime WriteTime, long Length, Bitmap Bitmap)> WallpaperCache
        = new(StringComparer.OrdinalIgnoreCase);

    private static Bitmap? LoadWallpaperCached(string path)
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists) return null;

            if (WallpaperCache.TryGetValue(path, out var cached)
                && cached.WriteTime == info.LastWriteTimeUtc
                && cached.Length == info.Length)
                return cached.Bitmap;

            var bmp = new Bitmap(path);
            WallpaperCache[path] = (info.LastWriteTimeUtc, info.Length, bmp);
            return bmp;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// 子对话框：自定义主题半透明色板只适用于主窗透壁纸；弹窗用实心表面，避免透出主界面。
    /// </summary>
    public static void ApplyToChildWindow(Window window)
    {
        var appTheme = ResolveTheme(Current);
        var map = ThemePalette.ToColorMap(ThemePalette.ForDialog(appTheme));
        var winBg = new SolidColorBrush(Color.Parse(map["WinBg"]));
        var cardBg = new SolidColorBrush(Color.Parse(map["CardBg"]));
        var textBrush = new SolidColorBrush(Color.Parse(map["Text"]));
        foreach (var (key, hex) in map)
        {
            window.Resources[key] = new SolidColorBrush(Color.Parse(hex));
            // 库控件样式引用 “令牌名 + Brush”，弹窗覆盖成实心
            window.Resources[key + "Brush"] = new SolidColorBrush(Color.Parse(hex));
        }
        if (map.TryGetValue("PopupBg", out var popupBg))
            window.Resources["ComboBoxDropDownBackground"] = new SolidColorBrush(Color.Parse(popupBg));

        // Mac/Linux：禁止透明层级，否则 DynamicResource 半透明会透出主窗
        window.TransparencyLevelHint = [WindowTransparencyLevel.None];
        window.Opacity = 1;
        window.Background = winBg;
        window.Foreground = textBrush;
        if (window.FindControl<Border>("WindowFrame") is { } frame)
            frame.Background = winBg;
        if (window.FindControl<Border>("DialogCard") is { } card)
            card.Background = cardBg;
        if (Application.Current != null)
            Application.Current.RequestedThemeVariant = appTheme == ApplicationTheme.Dark ? ThemeVariant.Dark : ThemeVariant.Light;
        window.InvalidateVisual();
    }

    private static void ApplyWallpaper(Window window, bool supportsWallpaper, string? wallpaperPath)
    {
        var image = window.FindControl<Image>("WallpaperImage");
        var scrim = window.FindControl<Border>("WallpaperScrim");
        var clip = window.FindControl<Border>("WindowClip");
        var title = window.FindControl<Border>("ClientTitleBar");
        var winBg = Brush("WinBg");
        var paneBg = Brush("PaneBg");
        var path = supportsWallpaper ? UiWallpaperStore.ResolveExisting(wallpaperPath) : null;
        var underlay = new SolidColorBrush(Color.Parse("#F7F8FA"));

        if (image == null && scrim == null) return;

        if (path != null)
        {
            var bmp = LoadWallpaperCached(path);
            if (bmp != null)
            {
                if (image != null)
                {
                    if (!ReferenceEquals(image.Source, bmp))
                        image.Source = bmp;
                    image.IsVisible = true;
                }
                if (scrim != null) scrim.IsVisible = true;
                if (clip != null) clip.Background = Brushes.Transparent;
                if (title != null) title.Background = paneBg;
            }
            else
            {
                ClearWallpaperVisual(image, scrim, clip, title, winBg);
            }
        }
        else
        {
            ClearWallpaperVisual(image, scrim, clip, title, winBg);
            if (supportsWallpaper)
            {
                // 无图：浅色实心衬底 + 半透明色板
                if (clip != null) clip.Background = underlay;
                if (title != null) title.Background = paneBg ?? underlay;
            }
        }
    }

    private static void ClearWallpaperVisual(
        Image? image, Border? scrim, Border? clip, Border? title, IBrush? solidWinBg)
    {
        if (image != null)
        {
            image.Source = null;
            image.IsVisible = false;
        }
        if (scrim != null) scrim.IsVisible = false;
        if (clip != null && solidWinBg != null)
            clip.Background = solidWinBg;
        if (title != null && solidWinBg != null)
            title.Background = solidWinBg;
    }

    private static Window? TryGetMainWindow()
    {
        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desk)
            return desk.MainWindow;
        return null;
    }

    private static void Set(string key, string hex)
    {
        var app = Application.Current;
        if (app == null) return;

        var color = Color.Parse(hex);

        // 优先原地改色，已绑定的 DynamicResource 会跟着变
        if (TryFindBrush(app, key, out var brush))
        {
            brush.Color = color;
            app.Resources[key] = brush;
            return;
        }

        app.Resources[key] = new SolidColorBrush(color);
    }

    private static bool TryFindBrush(Application app, string key, out SolidColorBrush brush)
    {
        brush = null!;
        if (app.Resources.TryGetResource(key, app.ActualThemeVariant, out var r) && r is SolidColorBrush b)
        {
            brush = b;
            return true;
        }

        if (app.TryGetResource(key, app.ActualThemeVariant, out r) && r is SolidColorBrush b2)
        {
            brush = b2;
            return true;
        }

        return false;
    }

    private static IBrush? Brush(string key)
    {
        var app = Application.Current;
        if (app == null) return null;
        if (app.TryGetResource(key, app.ActualThemeVariant, out var r) && r is IBrush b)
            return b;
        return null;
    }
}
