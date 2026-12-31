using System.Windows;
using System.Windows.Controls;

namespace FlyScreen.Views.Pages;

/// <summary>
/// 设置页外壳：胶囊导航宿主与三个子页。设置子页在本页（基础设置、键盘快捷键、系统设置），
/// 高级页、安全页由主窗口运行时挂入。
/// </summary>
public partial class SettingsPageView : Grid
{
    private FlyScreen.MainWindow? Host => System.Windows.Window.GetWindow(this) as FlyScreen.MainWindow;
    private bool _subPagesMounted;
    private string _subPage = "settings";

    public SettingsPageView()
    {
        InitializeComponent();
    }

    /// <summary>当前子页：settings（设置）/ advanced（高级）/ secure（安全）。</summary>
    internal string SettingsSubPage => _subPage;

    /// <summary>把高级、安全两个页视图挂进本页宿主（各只挂一次）。</summary>
    internal void MountSettingsSubPages(FrameworkElement advancedPage, FrameworkElement securePage)
    {
        if (_subPagesMounted) return;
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
        SettingsGeneralHost.Visibility = _subPage == "settings" ? Visibility.Visible : Visibility.Collapsed;
        SettingsAdvancedHost.Visibility = _subPage == "advanced" ? Visibility.Visible : Visibility.Collapsed;
        SettingsSecureHost.Visibility = _subPage == "secure" ? Visibility.Visible : Visibility.Collapsed;
    }

    private void WallpaperPick_Click(object sender, RoutedEventArgs e) => Host?.WallpaperPick_Click(sender, e);
    private void WallpaperClear_Click(object sender, RoutedEventArgs e) => Host?.WallpaperClear_Click(sender, e);
}
