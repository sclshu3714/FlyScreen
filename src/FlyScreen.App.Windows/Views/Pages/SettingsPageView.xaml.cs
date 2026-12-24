using System.Windows;
using System.Windows.Controls;

namespace FlyScreen.Views.Pages;

/// <summary>
/// 设置页外壳：只放胶囊导航宿主与两个子页宿主；高级页、安全页由主窗口运行时挂入，
/// 按子页切换显示（高级 / 安全），侧栏不再单列这两个页。
/// </summary>
public partial class SettingsPageView : Grid
{
    private FlyScreen.MainWindow? Host => System.Windows.Window.GetWindow(this) as FlyScreen.MainWindow;
    private bool _subPagesMounted;
    private string _subPage = "advanced";

    public SettingsPageView()
    {
        InitializeComponent();
    }

    /// <summary>当前子页：advanced（高级）/ secure（安全）。</summary>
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

    /// <summary>切换设置页内的子页：advanced（高级）/ secure（安全）。</summary>
    internal void ShowSettingsSubPage(string page)
    {
        _subPage = page is "secure" ? "secure" : "advanced";
        ApplySettingsSubPageChrome();
        Host?.OnSettingsSubPageShown(_subPage);
    }

    private void ApplySettingsSubPageChrome()
    {
        SettingsAdvancedHost.Visibility = _subPage == "advanced" ? Visibility.Visible : Visibility.Collapsed;
        SettingsSecureHost.Visibility = _subPage == "secure" ? Visibility.Visible : Visibility.Collapsed;
    }
}
