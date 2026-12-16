using FlyScreen.Services;
using FlyScreen.Ui.Appearance;
using FlyScreen.Ui.Theme;
using FlyScreen.Ui.Maui;
using DialogShell = FlyScreen.Ui.Maui.Controls.DialogShell;

namespace FlyScreen.AppMaui.Helpers;

/// <summary>
/// MAUI 界面主题：色值/令牌来自控件库 <see cref="ThemePalette"/>，按已注册主题覆写 Colors 资源键；
/// Win 上同步 RequestedTheme / 标题栏，并强制刷新 RadioButton 前景。
/// </summary>
public static class MauiThemeService
{
    // 业务主题 id 仍是 Light / Dark / Custom；Custom 对应控件库 ApplicationTheme.Wallpaper
    public const string Light = "Light";
    public const string Dark = "Dark";
    public const string Custom = "Custom";

    public static string Current { get; private set; } = Light;

    // 上次真正刷过的目标（主题 + 壁纸 + 页面）：同目标再 Apply 直接返回，
    // 不再重复刷 Radio/Button/Picker 与标题栏（每次「应用」都会连带抖动主线程）。
    private static string? _appliedKey;
    private static WeakReference<Page>? _appliedPage;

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

    public static void Apply(string? theme, Page? page = null, string? wallpaperPath = null, bool force = false)
    {
        var appTheme = ResolveTheme(theme);
        Current = ThemeId(appTheme);
        var dark = appTheme == ApplicationTheme.Dark;
        var supportsWallpaper = appTheme == ApplicationTheme.Wallpaper;

        var target = page ?? TryGetMainPage();
        var applyKey = Current + "|" + (supportsWallpaper ? UiWallpaperStore.ResolveExisting(wallpaperPath) ?? "" : "");
        if (!force && target != null
            && string.Equals(applyKey, _appliedKey, StringComparison.Ordinal)
            && _appliedPage != null && _appliedPage.TryGetTarget(out var appliedPage)
            && ReferenceEquals(appliedPage, target))
            return;

        var app = Application.Current;
        if (app != null)
            app.UserAppTheme = dark ? AppTheme.Dark : AppTheme.Light;

        // 控件库主题服务：写入全局色板（含 ListView / TabView 别名）
        ThemeService.Apply(appTheme, map => ApplyColors(app?.Resources, map));

        page ??= TryGetMainPage();
        var winBg = ColorOf("WinBg");
        var resolved = supportsWallpaper ? UiWallpaperStore.ResolveExisting(wallpaperPath) : null;
        if (page != null)
        {
            if (resolved != null)
                page.BackgroundColor = Colors.Transparent;
            else if (supportsWallpaper)
                // 自定义无图：实心浅色衬底，半透明侧栏/卡片才不会衬黑
                page.BackgroundColor = Color.FromArgb("#F7F8FA");
            else if (winBg is { } bg)
                page.BackgroundColor = bg;
        }

        if (page is IWallpaperHost host)
            host.ApplyWallpaper(resolved);

        MauiScrollChrome.Apply(dark);
#if WINDOWS
        Platforms.Windows.MauiWindowChrome.ApplyTheme(dark, translucent: supportsWallpaper);
#endif

        MauiRadioTheme.RefreshAll(page);
        RefreshButtonChrome(page);
        RefreshPickerChrome(page);
        if (page != null)
        {
            var translucent = supportsWallpaper;
            MainThread.BeginInvokeOnMainThread(() =>
            {
                MauiRadioTheme.RefreshAll(page);
                RefreshButtonChrome(page);
                RefreshPickerChrome(page);
#if WINDOWS
                Platforms.Windows.MauiWindowChrome.ApplyTheme(dark, translucent: translucent);
#endif
            });
            _ = page.Dispatcher.DispatchAsync(async () =>
            {
                await Task.Delay(50);
                MauiRadioTheme.RefreshAll(page);
                RefreshButtonChrome(page);
                RefreshPickerChrome(page);
#if WINDOWS
                Platforms.Windows.MauiWindowChrome.ApplyTheme(dark, translucent: translucent);
#endif
                await Task.Delay(150);
                MauiRadioTheme.RefreshAll(page);
                RefreshButtonChrome(page);
                RefreshPickerChrome(page);
#if WINDOWS
                Platforms.Windows.MauiWindowChrome.ApplyTheme(dark, translucent: translucent);
#endif
            });
        }

        _appliedKey = applyKey;
        if (target != null)
            _appliedPage = new WeakReference<Page>(target);
    }

    /// <summary>遮罩弹层：ForDialog 实心 + 壳外全透明。</summary>
    public static void PrepareOverlayPage(ContentPage page)
    {
        ApplyToDialog(page);
        DialogShell.PrepareOverlayPage(page, ResolveTheme(Current));
    }

    /// <summary>
    /// 模态页/子页：自定义主题半透明色只给主页透壁纸；弹层用实心表面，避免透出下层页面。
    /// MAUI 的 DynamicResource 常落到 Application，故除写 Page.Resources 外还强制覆写视觉树本地背景。
    /// </summary>
    public static void ApplyToDialog(Page page)
    {
        var map = ThemePalette.ToColorMap(ThemePalette.ForDialog(ResolveTheme(Current)));
        ApplyColors(page.Resources, map);
        var winBg = Color.FromArgb(map["WinBg"]);
        page.BackgroundColor = winBg;
        if (page.Parent is NavigationPage nav)
        {
            nav.BackgroundColor = winBg;
            ApplyColors(nav.Resources, map);
        }

        ForceOpaqueSurfaces(page, map);
        RefreshButtonChrome(page);
        MauiRadioTheme.RefreshAll(page);

        // 视觉树未就绪时再刷一次，避免首帧仍吃到 Application 半透明 CardBg
        _ = page.Dispatcher.DispatchAsync(async () =>
        {
            await Task.Yield();
            ForceOpaqueSurfaces(page, map);
            if (page.Parent is NavigationPage nav2)
                nav2.BackgroundColor = winBg;
            RefreshButtonChrome(page);
            MauiRadioTheme.RefreshAll(page);
            await Task.Delay(50);
            ForceOpaqueSurfaces(page, map);
        });
    }

    /// <summary>窄屏抽屉菜单：自定义壁纸主题下用实心侧栏，避免透出主内容。</summary>
    public static void ApplyDrawerSurface(View drawer, bool opaque)
    {
        if (!opaque || !SupportsWallpaper(Current))
        {
            drawer.ClearValue(VisualElement.BackgroundColorProperty);
            return;
        }

        var map = ThemePalette.ToColorMap(ThemePalette.ForDialog(ResolveTheme(Current)));
        var pane = Color.FromArgb(map["PaneBg"]);
        drawer.BackgroundColor = pane;
    }

    /// <summary>把控件库色板（HEX 字典）写入资源字典（Color + ColorBrush 双键）。</summary>
    public static void ApplyColors(ResourceDictionary? resources, IReadOnlyDictionary<string, string> map)
    {
        if (resources is null) return;
        foreach (var (key, hex) in map)
        {
            var color = Color.FromArgb(hex);
            resources[key] = color;
            resources[$"{key}Brush"] = color;
        }
    }

    private static void ForceOpaqueSurfaces(Element root, IReadOnlyDictionary<string, string> map)
    {
        var winBg = Color.FromArgb(map["WinBg"]);
        var cardBg = Color.FromArgb(map["CardBg"]);
        var subtleBg = Color.FromArgb(map["SubtleBg"]);
        var paneBg = Color.FromArgb(map["PaneBg"]);
        var listBg = Color.FromArgb(map["ListBg"]);

        void Walk(Element el)
        {
            try
            {
                switch (el)
                {
                    case Border b:
                    {
                        if (TryGetColor(() => b.BackgroundColor) is { } bg && IsTranslucent(bg))
                            b.BackgroundColor = PickSolid(bg, cardBg, subtleBg);
                        break;
                    }
                    case BoxView box:
                    {
                        // 保留遮罩（深色半透明）；浅色半透明托底改实心
                        if (TryGetColor(() => box.Color) is { } bg && IsTranslucent(bg) && !IsDimScrim(bg))
                            box.Color = PickSolid(bg, subtleBg, cardBg);
                        break;
                    }
                    case ScrollView sv:
                    {
                        if (TryGetColor(() => sv.BackgroundColor) is { } bg && IsTranslucent(bg))
                            sv.BackgroundColor = listBg;
                        break;
                    }
                    case CollectionView:
                        // 列表本身保持透明，由外层 Border 托底
                        break;
                    case Grid g:
                    {
                        // 深色半透明 = 弹层遮罩，保留；浅色半透明才改实心
                        if (TryGetColor(() => g.BackgroundColor) is { } bg && IsTranslucent(bg) && !IsDimScrim(bg))
                            g.BackgroundColor = PickSolid(bg, paneBg, winBg);
                        break;
                    }
                    case ContentView content:
                    {
                        // DialogShell 必须保持透明，遮罩由内部 BoxView 绘制
                        if (content is DialogShell)
                            break;
                        if (TryGetColor(() => content.BackgroundColor) is { } bg && IsTranslucent(bg) && !IsDimScrim(bg))
                            content.BackgroundColor = winBg;
                        break;
                    }
                    // 不改 Page.BackgroundColor：遮罩弹层页保持 Transparent
                }
            }
            catch
            {
                // 个别平台控件取色可能抛异常，跳过该节点
            }

            if (el is not IVisualTreeElement tree) return;
            IReadOnlyList<IVisualTreeElement> children;
            try { children = tree.GetVisualChildren(); }
            catch { return; }

            foreach (var child in children)
            {
                if (child is Element e)
                    Walk(e);
            }
        }

        Walk(root);
    }

    private static Color? TryGetColor(Func<Color> read)
    {
        try { return read(); }
        catch { return null; }
    }

    /// <summary>半透明（有颜色但未实心）。null / 全透明 / 实心均返回 false。</summary>
    private static bool IsTranslucent(Color? c)
    {
        if (c is not { } color) return false;
        var a = color.Alpha;
        return a > 0.02f && a < 0.98f;
    }

    private static bool IsDimScrim(Color? c)
    {
        if (c is not { } color) return false;
        var a = color.Alpha;
        return a > 0.02f && a < 0.98f
               && color.Red < 0.25f && color.Green < 0.25f && color.Blue < 0.25f;
    }

    private static Color PickSolid(Color current, Color primary, Color secondary)
    {
        // 偏灰的半透明更像 SubtleBg；偏白更像 CardBg
        var lum = 0.2126f * current.Red + 0.7152f * current.Green + 0.0722f * current.Blue;
        return lum < 0.92f ? secondary : primary;
    }

    public static void RefreshRadioButtonsInVisualTree(Element? root)
        => MauiRadioTheme.RefreshAll(root);

    /// <summary>
    /// 清掉 VisualState 残留的本地 BackgroundColor/TextColor，再进 Normal，
    /// 否则切淡色后「退出」等 NormalBtn 仍可能发黑看不清。
    /// </summary>
    public static void RefreshButtonChrome(Element? root)
    {
        if (root == null) return;
        if (root is Button btn)
        {
            btn.ClearValue(Button.BackgroundColorProperty);
            btn.ClearValue(Button.TextColorProperty);
            btn.ClearValue(Button.BorderColorProperty);
            VisualStateManager.GoToState(btn, "Normal");
        }

        if (root is not IVisualTreeElement tree) return;
        foreach (var child in tree.GetVisualChildren())
        {
            if (child is Element el)
                RefreshButtonChrome(el);
        }
    }

    /// <summary>主题切换后重刷已存在 Picker 的 WinUI 下拉实心底。</summary>
    public static void RefreshPickerChrome(Element? root)
    {
#if WINDOWS
        if (root == null) return;
        if (root is Picker pick && pick.Handler?.PlatformView is { } native)
            MauiPickerChrome.Apply(native);

        if (root is not IVisualTreeElement tree) return;
        foreach (var child in tree.GetVisualChildren())
        {
            if (child is Element el)
                RefreshPickerChrome(el);
        }
#endif
    }

    private static Page? TryGetMainPage()
    {
        var app = Application.Current;
        if (app == null) return null;
        foreach (var window in app.Windows)
        {
            if (window.Page is NavigationPage nav && nav.CurrentPage != null)
                return nav.CurrentPage;
            if (window.Page is Shell shell && shell.CurrentPage != null)
                return shell.CurrentPage;
            if (window.Page != null)
                return window.Page;
        }
        return null;
    }

    private static Color? ColorOf(string key)
    {
        if (Application.Current?.Resources.TryGetValue(key, out var v) == true && v is Color c)
            return c;
        return null;
    }
}

/// <summary>主页实现壁纸层；其它 Page 可忽略。</summary>
public interface IWallpaperHost
{
    void ApplyWallpaper(string? absolutePath);
}