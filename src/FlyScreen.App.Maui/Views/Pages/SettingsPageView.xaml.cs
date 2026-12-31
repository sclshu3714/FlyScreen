using FlyScreen.AppMaui.Helpers;
using FlyScreen.AppMaui.Services;
using FlyScreen.Helpers;
using FlyScreen.Helpers.Localization;
using FlyScreen.Services;
using FlyScreen.Ui.Maui;

namespace FlyScreen.AppMaui.Views.Pages;

/// <summary>
/// 设置页外壳：胶囊导航宿主与三个子页。设置子页在本页（基础设置、键盘快捷键、系统设置），
/// 高级页、安全页由 MainPage 运行时挂入。
/// </summary>
public partial class SettingsPageView : Grid
{
    private MainPage? Host => this.FindMainPage();
    private MauiAppHost? Services => Host?.Services;
    private bool _subPagesMounted;
    private string _subPage = "settings";

    public SettingsPageView()
    {
        InitializeComponent();
    }

    /// <summary>当前子页：settings（设置）/ advanced（高级）/ secure（安全）。</summary>
    internal string SettingsSubPage => _subPage;

    internal sealed record ThemeListItem(string Id, string Display);

    /// <summary>把高级、安全两个页视图挂进本页宿主（各只挂一次）。</summary>
    internal void MountSettingsSubPages(View advancedPage, View securePage)
    {
        if (_subPagesMounted) return;
        advancedPage.IsVisible = true;
        securePage.IsVisible = true;
        SettingsAdvancedHost.Content = advancedPage;
        SettingsSecureHost.Content = securePage;
        _subPagesMounted = true;
        ApplySettingsSubPageChrome();
    }

    /// <summary>切换设置页内的子页：settings / advanced / secure。</summary>
    internal void ShowSettingsSubPage(string page)
    {
        _subPage = page is "secure" or "advanced" ? page : "settings";
        ApplySettingsSubPageChrome();
        Host?.OnSettingsSubPageShown(_subPage);
    }

    private void ApplySettingsSubPageChrome()
    {
        SettingsGeneralHost.IsVisible = _subPage == "settings";
        SettingsAdvancedHost.IsVisible = _subPage == "advanced";
        SettingsSecureHost.IsVisible = _subPage == "secure";
    }

    /// <summary>当前主题 Id（选择器优先，其次全局当前主题）。</summary>
    internal string SelectedThemeId =>
        ThemePicker.SelectedItem is ThemeListItem ti ? ti.Id : MauiThemeService.Current;

    internal void BindThemePicker(string? selectedId)
    {
        var items = MauiThemeService.Options
            .Select(t => new ThemeListItem(t.Id, Loc.T(t.DisplayLocKey)))
            .ToList();
        ThemePicker.ItemsSource = items;
        ThemePicker.SelectedItem = items.FirstOrDefault(i =>
                                       string.Equals(i.Id, selectedId, StringComparison.OrdinalIgnoreCase))
                                   ?? items.FirstOrDefault();
    }

    internal void RefreshThemePickerLabels()
    {
        var id = ThemePicker.SelectedItem is ThemeListItem cur ? cur.Id : MauiThemeService.Current;
        BindThemePicker(id);
    }

    internal void ThemePicker_SelectedIndexChanged(object? sender, EventArgs e)
        => RefreshWallpaperUi();

    internal void RefreshWallpaperUi()
    {
        if (WallpaperPanel == null || WallpaperPathText == null) return;
        var themeId = ThemePicker.SelectedItem is ThemeListItem ti ? ti.Id : MauiThemeService.Current;
        WallpaperPanel.IsVisible = MauiThemeService.SupportsWallpaper(themeId);
        var name = UiWallpaperStore.DisplayName(Services!.Settings.UiWallpaperPath);
        WallpaperPathText.Text = string.IsNullOrEmpty(name) ? Loc.T("Sys.WallpaperNone") : name;
        SettingsGeneralRoot?.InvalidateMeasure();
    }

    internal async void WallpaperPick_Clicked(object? sender, EventArgs e)
    {
        try
        {
            string? path;
#if WINDOWS
            path = await MainThread.InvokeOnMainThreadAsync(() =>
                Platforms.Windows.Win32PathPicker.PickSingleFile(
                    title: Loc.T("Sys.Wallpaper"),
                    filter: "图片 (*.jpg;*.jpeg;*.png;*.bmp;*.webp)\0*.jpg;*.jpeg;*.png;*.bmp;*.webp\0所有文件 (*.*)\0*.*\0\0"));
#else
            var result = await FilePicker.Default.PickAsync(new PickOptions
            {
                PickerTitle = Loc.T("Sys.Wallpaper"),
                FileTypes = new FilePickerFileType(new Dictionary<DevicePlatform, IEnumerable<string>>
                {
                    [DevicePlatform.Android] = ["image/*"],
                    [DevicePlatform.iOS] = ["public.image"],
                    [DevicePlatform.MacCatalyst] = ["public.image"]
                })
            });
            path = result?.FullPath;
#endif
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                return;
            var rel = UiWallpaperStore.Import(path, out var err);
            if (rel == null)
            {
                Host!.SetStatusText(string.Format(Loc.T("Sys.WallpaperImportFail"), err ?? ""));
                return;
            }

            Services!.Settings.UiWallpaperPath = rel;
            Services!.Settings.UiWallpaperCleared = false;
            Services!.Settings.Save();
            RefreshWallpaperUi();
            var themeId = ThemePicker.SelectedItem is ThemeListItem ti
                ? ti.Id
                : MauiThemeService.Current;
            if (MauiThemeService.SupportsWallpaper(themeId))
                Host!.ApplyTheme(themeId, Services!.Settings.UiWallpaperPath);
        }
        catch (Exception ex)
        {
            Host!.SetStatusText(string.Format(Loc.T("Sys.WallpaperImportFail"), ex.Message));
        }
    }

    internal void WallpaperClear_Clicked(object? sender, EventArgs e)
    {
        Services!.Settings.UiWallpaperPath = "";
        Services!.Settings.UiWallpaperCleared = true;
        UiWallpaperStore.ClearFiles();
        Services!.Settings.Save();
        RefreshWallpaperUi();
        var themeId = ThemePicker.SelectedItem is ThemeListItem ti
            ? ti.Id
            : MauiThemeService.Current;
        Host!.ApplyTheme(themeId, null);
    }

    internal void RefreshSettingsRadioChrome()
        => MauiThemeService.RefreshRadioButtonsInVisualTree(this);

    /// <summary>窄屏快捷键单列，宽屏两列。</summary>
    internal void ApplyHotkeyPlacement(bool compact)
    {
        if (HotKeysGrid == null) return;
        if (compact)
        {
            HotKeysGrid.ColumnDefinitions = new ColumnDefinitionCollection
            {
                new(GridLength.Auto),
                new(GridLength.Star)
            };
            HotKeysGrid.RowDefinitions = new RowDefinitionCollection
            {
                new(GridLength.Auto),
                new(GridLength.Auto),
                new(GridLength.Auto),
                new(GridLength.Auto)
            };
            Grid.SetRow(HotSettingsLabel, 0);
            Grid.SetColumn(HotSettingsLabel, 0);
            Grid.SetRow(HotkeySettingsEntry, 0);
            Grid.SetColumn(HotkeySettingsEntry, 1);
            Grid.SetRow(HotReconnectLabel, 1);
            Grid.SetColumn(HotReconnectLabel, 0);
            Grid.SetRow(HotkeyReconnectEntry, 1);
            Grid.SetColumn(HotkeyReconnectEntry, 1);
            Grid.SetRow(HotExitLabel, 2);
            Grid.SetColumn(HotExitLabel, 0);
            Grid.SetRow(HotkeyExitEntry, 2);
            Grid.SetColumn(HotkeyExitEntry, 1);
            Grid.SetRow(HotLockLabel, 3);
            Grid.SetColumn(HotLockLabel, 0);
            Grid.SetRow(HotkeyLockEntry, 3);
            Grid.SetColumn(HotkeyLockEntry, 1);
        }
        else
        {
            HotKeysGrid.ColumnDefinitions = new ColumnDefinitionCollection
            {
                new(GridLength.Auto),
                new(GridLength.Star),
                new(new GridLength(12)),
                new(GridLength.Auto),
                new(GridLength.Star)
            };
            HotKeysGrid.RowDefinitions = new RowDefinitionCollection
            {
                new(GridLength.Auto),
                new(GridLength.Auto)
            };
            Grid.SetRow(HotSettingsLabel, 0);
            Grid.SetColumn(HotSettingsLabel, 0);
            Grid.SetRow(HotkeySettingsEntry, 0);
            Grid.SetColumn(HotkeySettingsEntry, 1);
            Grid.SetRow(HotReconnectLabel, 0);
            Grid.SetColumn(HotReconnectLabel, 3);
            Grid.SetRow(HotkeyReconnectEntry, 0);
            Grid.SetColumn(HotkeyReconnectEntry, 4);
            Grid.SetRow(HotExitLabel, 1);
            Grid.SetColumn(HotExitLabel, 0);
            Grid.SetRow(HotkeyExitEntry, 1);
            Grid.SetColumn(HotkeyExitEntry, 1);
            Grid.SetRow(HotLockLabel, 1);
            Grid.SetColumn(HotLockLabel, 3);
            Grid.SetRow(HotkeyLockEntry, 1);
            Grid.SetColumn(HotkeyLockEntry, 4);
        }
        HotSwitchRow?.InvalidateMeasure();
        HotCard?.InvalidateMeasure();
        SettingsGeneralRoot?.InvalidateMeasure();
    }
}
