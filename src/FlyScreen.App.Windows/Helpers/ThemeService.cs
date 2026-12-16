using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using FlyScreen.Native;
using FlyScreen.Services;
using FlyScreen.Ui.Appearance;
using FlyScreen.Ui.Theme;
using FlyScreen.Ui.Themes;
using UiThemeService = FlyScreen.Ui.Themes.ThemeService;
using Media = System.Windows.Media;
using WpfControls = System.Windows.Controls;
using WpfImage = System.Windows.Controls.Image;
using WpfBorder = System.Windows.Controls.Border;

namespace FlyScreen.Helpers;

/// <summary>
/// 界面主题：按 <see cref="ThemePalette"/> 已注册主题覆写资源画刷，配合 DynamicResource 即时生效。
/// </summary>
public static class ThemeService
{
    // 业务主题 id 仍是 Light / Dark / Custom；着色与令牌全部来自控件库 FlyScreen.Ui
    // （Custom 对应控件库 ApplicationTheme.Wallpaper）。
    public const string Light = "Light";
    public const string Dark = "Dark";
    public const string Custom = "Custom";

    public static string Current { get; private set; } = Light;

    // 上次真正刷过资源树的目标（主题 + 壁纸）。同目标再 Apply 只做壁纸层同步，
    // 避免每次「应用」都遍历整棵可视化树并让整窗重排版。
    private static string? _appliedKey;
    private static WeakReference<FrameworkElement>? _appliedRoot;

    // 壁纸解码缓存：路径 → (文件时间, 长度, 已冻结位图)。每次应用都重新解码 4K 图会卡住 UI 线程。
    private static readonly Dictionary<string, (DateTime WriteTime, long Length, Media.ImageSource Bitmap)> WallpaperCache
        = new(StringComparer.OrdinalIgnoreCase);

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

    /// <summary>是否支持主界面背景图（仅 Custom / Wallpaper 主题）。</summary>
    public static bool SupportsWallpaper(string? theme) => ResolveTheme(theme) == ApplicationTheme.Wallpaper;

    /// <summary>主题下拉项（业务主题 id + 本地化键）。</summary>
    public sealed record ThemeOption(string Id, string DisplayLocKey);

    public static readonly IReadOnlyList<ThemeOption> Options = new[]
    {
        new ThemeOption(Light, "Sys.StyleLight"),
        new ThemeOption(Dark, "Sys.StyleDark"),
        new ThemeOption(Custom, "Sys.StyleCustom")
    };

    public static void Apply(string? theme, FrameworkElement? root = null, string? wallpaperPath = null, bool force = false)
    {
        var appTheme = ResolveTheme(theme);
        Current = ThemeId(appTheme);

        var resolvedWallpaper = UiWallpaperStore.ResolveExisting(wallpaperPath);
        var applyKey = Current + "|" + (resolvedWallpaper ?? "");

        // 主题与壁纸都没变：跳过整树资源重写与 Invalidate（「应用」最大的一笔开销）
        if (!force && root != null
            && string.Equals(applyKey, _appliedKey, StringComparison.Ordinal)
            && _appliedRoot != null && _appliedRoot.TryGetTarget(out var appliedRoot)
            && ReferenceEquals(appliedRoot, root))
        {
            ApplyWallpaper(root, appTheme, appTheme == ApplicationTheme.Wallpaper, wallpaperPath, root.Resources);
            return;
        }

        // ① 先走控件库主题服务：切换 ThemesDictionary（Colors.* 的 Color/StaticResource 令牌）
        //    并重写 AccentBrush / TextPrimaryBrush 等库控件真正消费的 Color+Brush 双键，
        //    否则库控件会一直停在浅色（此前只写了现网别名键，深色下文字与底色对不上）。
        UiThemeService.Apply(appTheme, root);

        WpfDialogTheme.ActiveTheme = appTheme;
        if (Application.Current?.Resources is { } appRd)
            appRd[WpfDialogTheme.ThemeIdResourceKey] = Current;
        var dark = appTheme == ApplicationTheme.Dark;
        var map = ThemePalette.ToColorMap(appTheme);

        root ??= Application.Current?.MainWindow;
        if (root == null) return;

        var rd = root.Resources;
        foreach (var (key, hex) in map)
            Set(rd, key, hex);
        // 主窗 Resources 内若还有 Merged 色板副本，一并改色
        SyncDictionary(rd, map);

        OverrideSystemColorsOn(rd, dark);
        SyncAppThemeBrushes(map);
        // 工具面板等会再合并一份 WpfTheme；只改 App 顶层会导致滚动条仍用浅色令牌
        SyncVisualTreeResources(root, map);

        if (root is Window win)
        {
            // 自定义无壁纸时用实心浅色衬底，避免半透明色板衬系统黑底
            if (appTheme == ApplicationTheme.Wallpaper && UiWallpaperStore.ResolveExisting(wallpaperPath) == null)
                win.Background = new Media.SolidColorBrush(Media.Color.FromRgb(0xF7, 0xF8, 0xFA));
            else if (appTheme == ApplicationTheme.Wallpaper)
                win.Background = Media.Brushes.Transparent;
            else
                win.Background = BrushOf(rd, "WinBg");
            win.Foreground = BrushOf(rd, "Text");
            ApplyNativeTitleBar(win, dark);
            win.Dispatcher.BeginInvoke(() => OverrideListSystemColors(win, rd), DispatcherPriority.Loaded);
            OverrideListSystemColors(win, rd);
        }

        ApplyWallpaper(root, appTheme, appTheme == ApplicationTheme.Wallpaper, wallpaperPath, rd);

        root.InvalidateVisual();
        root.InvalidateArrange();

        _appliedKey = applyKey;
        _appliedRoot = new WeakReference<FrameworkElement>(root);
    }

    /// <summary>按 路径+时间戳+长度 缓存已冻结的壁纸位图，避免每次应用都同步解码整图。</summary>
    private static Media.ImageSource? LoadWallpaperCached(string path)
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists) return null;

            if (WallpaperCache.TryGetValue(path, out var cached)
                && cached.WriteTime == info.LastWriteTimeUtc
                && cached.Length == info.Length)
                return cached.Bitmap;

            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.UriSource = new Uri(path, UriKind.Absolute);
            bmp.EndInit();
            bmp.Freeze();

            WallpaperCache[path] = (info.LastWriteTimeUtc, info.Length, bmp);
            return bmp;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>仅 SupportsWallpaper 主题铺图；淡色/深色必清壁纸层。标题/外框跟 PaneBg/WinBg（可含 Alpha）。</summary>
    private static void ApplyWallpaper(
        FrameworkElement root, ApplicationTheme appTheme, bool supportsWallpaper, string? wallpaperPath, ResourceDictionary rd)
    {
        var image = FindName<WpfImage>(root, "WallpaperImage");
        var scrim = FindName<WpfBorder>(root, "WallpaperScrim");
        var outer = FindName<WpfBorder>(root, "WindowOuterBorder");
        var title = FindName<WpfBorder>(root, "AppTitleBar");
        var winBg = BrushOf(rd, "WinBg");
        var paneBg = BrushOf(rd, "PaneBg");
        var path = supportsWallpaper ? UiWallpaperStore.ResolveExisting(wallpaperPath) : null;

        // 把壁纸同步给控件库：由其按亮度重算高对比文字色（Custom 主题才有意义）
        UiThemeService.SetWallpaper(path);

        // 控件库 FluentWindow 自带壁纸层与描边，走官方接口而非端内手绘层
        if (root is FlyScreen.Ui.Controls.FluentWindow fluent)
        {
            Media.ImageSource? wallpaper = path != null ? LoadWallpaperCached(path) : null;

            fluent.WallpaperSource = wallpaper;
            fluent.ApplyThemeChrome(appTheme, wallpaper);
            if (FindName<System.Windows.Controls.Control>(fluent, "AppTitleBar") is { } bar)
                bar.Background = wallpaper != null ? paneBg : winBg;
            return;
        }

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
                    image.Visibility = Visibility.Visible;
                }
                if (scrim != null) scrim.Visibility = Visibility.Visible;
                // 外框透明让壁纸铺满；标题用半透明 PaneBg，不再盖实心 WinBg
                if (outer != null) outer.Background = Media.Brushes.Transparent;
                if (title != null) title.Background = paneBg;
            }
            else
            {
                ClearWallpaperVisual(image, scrim, outer, title, winBg);
            }
        }
        else
        {
            ClearWallpaperVisual(image, scrim, outer, title, winBg);
            // 自定义无图：外框/标题仍用半透明色板（下有浅色窗衬底）
            if (supportsWallpaper)
            {
                if (outer != null) outer.Background = winBg;
                if (title != null) title.Background = paneBg;
            }
        }
    }

    private static void ClearWallpaperVisual(
        WpfImage? image, WpfBorder? scrim, WpfBorder? outer, WpfBorder? title, Media.Brush solidWinBg)
    {
        if (image != null)
        {
            image.Source = null;
            image.Visibility = Visibility.Collapsed;
        }
        if (scrim != null) scrim.Visibility = Visibility.Collapsed;
        if (outer != null) outer.Background = solidWinBg;
        if (title != null) title.Background = solidWinBg;
    }

    private static T? FindName<T>(FrameworkElement root, string name) where T : class
    {
        if (root.FindName(name) is T typed) return typed;
        if (root is Window { Content: FrameworkElement content } && content.FindName(name) is T nested)
            return nested;
        return null;
    }

    /// <summary>工具工作区等延迟加载的子树：同步其自带 WpfTheme 色板（滚动条 ScrollThumb* 等）。</summary>
    public static void SyncSubtree(FrameworkElement? root)
    {
        if (root is null) return;
        var map = ThemePalette.ToColorMap(ResolveTheme(Current));
        SyncVisualTreeResources(root, map);
        if (Application.Current?.MainWindow is { } main)
            OverrideListSystemColors(root, main.Resources);
        root.InvalidateVisual();
    }

    private static void ApplyNativeTitleBar(Window window, bool dark)
    {
        void Apply()
        {
            try
            {
                var helper = new WindowInteropHelper(window);
                var hwnd = helper.Handle;
                if (hwnd == IntPtr.Zero)
                    hwnd = helper.EnsureHandle();
                NativeMethods.ApplyTitleBarTheme(hwnd, dark);
            }
            catch
            {
                // 旧系统无 DWM 属性时忽略
            }
        }

        Apply();
        window.Dispatcher.BeginInvoke(Apply, DispatcherPriority.Loaded);
        window.Dispatcher.BeginInvoke(Apply, DispatcherPriority.ContextIdle);
        window.Dispatcher.BeginInvoke(Apply, DispatcherPriority.ApplicationIdle);
        if (!window.IsLoaded)
        {
            void OnLoaded(object sender, RoutedEventArgs e)
            {
                window.Loaded -= OnLoaded;
                Apply();
                window.Dispatcher.BeginInvoke(Apply, DispatcherPriority.ContextIdle);
            }

            window.Loaded += OnLoaded;
        }

        void OnRendered(object? sender, EventArgs e)
        {
            window.ContentRendered -= OnRendered;
            Apply();
        }

        window.ContentRendered += OnRendered;
    }

    private static void OverrideSystemColorsOn(ResourceDictionary rd, bool dark)
    {
        var windowBg = BrushOf(rd, "ListBg");
        var text = BrushOf(rd, "Text");
        var control = BrushOf(rd, "CardBg");
        var highlight = BrushOf(rd, "BlueSoft");
        rd[System.Windows.SystemColors.WindowBrushKey] = windowBg;
        rd[System.Windows.SystemColors.WindowTextBrushKey] = text;
        rd[System.Windows.SystemColors.ControlBrushKey] = control;
        rd[System.Windows.SystemColors.ControlTextBrushKey] = text;
        rd[System.Windows.SystemColors.HighlightBrushKey] = highlight;
        rd[System.Windows.SystemColors.HighlightTextBrushKey] = text;
        rd[System.Windows.SystemColors.InactiveSelectionHighlightBrushKey] = highlight;
        _ = dark;
    }

    private static void OverrideListSystemColors(DependencyObject root, ResourceDictionary theme)
    {
        var windowBg = BrushOf(theme, "ListBg");
        var text = BrushOf(theme, "Text");
        var highlight = BrushOf(theme, "BlueSoft");
        var control = BrushOf(theme, "CardBg");

        void Patch(WpfControls.Control fe)
        {
            fe.Resources[System.Windows.SystemColors.WindowBrushKey] = windowBg;
            fe.Resources[System.Windows.SystemColors.WindowTextBrushKey] = text;
            fe.Resources[System.Windows.SystemColors.ControlBrushKey] = control;
            fe.Resources[System.Windows.SystemColors.ControlTextBrushKey] = text;
            fe.Resources[System.Windows.SystemColors.HighlightBrushKey] = highlight;
            fe.Resources[System.Windows.SystemColors.HighlightTextBrushKey] = text;
            fe.Resources[System.Windows.SystemColors.InactiveSelectionHighlightBrushKey] = highlight;
            fe.Background = windowBg;
            fe.Foreground = text;
        }

        foreach (var lv in FindVisualChildren<WpfControls.ListView>(root))
            Patch(lv);
        foreach (var lb in FindVisualChildren<WpfControls.ListBox>(root))
            Patch(lb);
    }

    private static IEnumerable<T> FindVisualChildren<T>(DependencyObject parent) where T : DependencyObject
    {
        if (parent == null) yield break;
        var count = Media.VisualTreeHelper.GetChildrenCount(parent);
        for (var i = 0; i < count; i++)
        {
            var child = Media.VisualTreeHelper.GetChild(parent, i);
            if (child is T typed) yield return typed;
            foreach (var nested in FindVisualChildren<T>(child))
                yield return nested;
        }
    }

    /// <summary>
    /// 子对话框：自定义主题须用实心表面，否则半透明色板会透出主窗内容。
    /// 只改子窗资源，不把实心色写回 Application（以免冲掉主窗壁纸主题）。
    /// </summary>
    public static void ApplyToChildWindow(Window child)
    {
        var appTheme = ResolveTheme(Current);
        WpfDialogTheme.ActiveTheme = appTheme;
        var dark = appTheme == ApplicationTheme.Dark;
        var map = ThemePalette.ToColorMap(ThemePalette.ForDialog(appTheme));

        var rd = child.Resources;
        foreach (var (key, hex) in map)
        {
            Set(rd, key, hex);
            // 库控件样式一律吃 “令牌名 + Brush” 双键，弹窗要覆盖成实心色
            Set(rd, key + "Brush", hex);
        }
        SyncDictionary(rd, map);
        OverrideSystemColorsOn(rd, dark);
        SyncVisualTreeResources(child, map);

        // 弹窗始终实心衬底（无壁纸层）
        child.Background = BrushOf(rd, "WinBg");
        child.Foreground = BrushOf(rd, "Text");
        ApplyNativeTitleBar(child, dark);
        child.Dispatcher.BeginInvoke(() => OverrideListSystemColors(child, rd), DispatcherPriority.Loaded);
        OverrideListSystemColors(child, rd);
        child.InvalidateVisual();
        child.InvalidateArrange();
    }

    private static void SyncAppThemeBrushes(IReadOnlyDictionary<string, string> map)
    {
        var app = Application.Current?.Resources;
        if (app == null) return;
        foreach (var (key, hex) in map)
            Set(app, key, hex);
        SyncDictionary(app, map);
    }

    private static void SyncVisualTreeResources(DependencyObject root, IReadOnlyDictionary<string, string> map)
    {
        if (root is FrameworkElement { Resources: { } rd } && HasThemeKeys(rd, map))
            SyncDictionary(rd, map);

        var count = Media.VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
            SyncVisualTreeResources(Media.VisualTreeHelper.GetChild(root, i), map);
    }

    private static bool HasThemeKeys(ResourceDictionary rd, IReadOnlyDictionary<string, string> map)
    {
        foreach (var merged in rd.MergedDictionaries)
        {
            if (merged is not null && HasThemeKeys(merged, map))
                return true;
        }

        foreach (var key in map.Keys)
        {
            if (rd.Contains(key))
                return true;
        }

        return false;
    }

    /// <summary>只改写字典里已有的主题键（含 MergedDictionaries），避免工具侧残留浅色 ScrollThumb。</summary>
    private static void SyncDictionary(ResourceDictionary rd, IReadOnlyDictionary<string, string> map)
    {
        foreach (var merged in rd.MergedDictionaries)
        {
            if (merged is not null)
                SyncDictionary(merged, map);
        }

        foreach (var (key, hex) in map)
        {
            if (!rd.Contains(key)) continue;
            Set(rd, key, hex);
        }
    }

    private static void Set(ResourceDictionary rd, string key, string hex)
    {
        var color = (Media.Color)Media.ColorConverter.ConvertFromString(hex)!;
        if (rd[key] is Media.SolidColorBrush brush)
        {
            if (brush.IsFrozen)
                brush = brush.Clone();
            brush.Color = color;
            rd[key] = brush;
            return;
        }

        rd[key] = new Media.SolidColorBrush(color);
    }

    private static Media.Brush BrushOf(ResourceDictionary rd, string key)
        => rd[key] as Media.Brush ?? Media.Brushes.Transparent;
}
