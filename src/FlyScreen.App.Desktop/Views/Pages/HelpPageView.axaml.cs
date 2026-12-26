using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Input;
using Avalonia.VisualTree;

namespace FlyScreen.DesktopUi.Views.Pages;

/// <summary>
/// 页视图：只负责本页结构与呈现，事件转给主窗口既有逻辑，后续按页迁入页视图模型。
/// </summary>
public partial class HelpPageView : Grid
{
    public HelpPageView()
    {
        InitializeComponent();
    }

    private FlyScreen.DesktopUi.MainWindow? Host => this.FindAncestorOfType<FlyScreen.DesktopUi.MainWindow>();

    // ---- 帮助页内的胶囊导航子页（帮助 / 日志 / 关于）----
    private bool _subPagesMounted;

    internal string HelpSubPage { get; private set; } = "help";

    /// <summary>把日志、关于两个页视图挂进本页宿主（各只挂一次）。</summary>
    internal void MountHelpSubPages(Control logPage, Control aboutPage)
    {
        if (_subPagesMounted) return;
        HelpLogHost.Content = logPage;
        HelpAboutHost.Content = aboutPage;
        _subPagesMounted = true;
        ApplyHelpSubPageChrome();
    }

    /// <summary>切换帮助页内的子页：help（帮助文本）/ log（日志）/ about（关于）。</summary>
    internal void ShowHelpSubPage(string page)
    {
        HelpSubPage = page is "log" or "about" ? page : "help";
        ApplyHelpSubPageChrome();
        Host?.OnHelpSubPageShown(HelpSubPage);
    }

    private void ApplyHelpSubPageChrome()
    {
        HelpDocPanel.IsVisible = HelpSubPage == "help";
        HelpLogHost.IsVisible = HelpSubPage == "log";
        HelpAboutHost.IsVisible = HelpSubPage == "about";
    }
    private void HelpDoc_Click(object? sender, RoutedEventArgs e) => Host?.HelpDoc_Click(sender, e);
    private void HelpUpdate_Click(object? sender, RoutedEventArgs e) => Host?.HelpUpdate_Click(sender, e);
    private void HelpDiag_Click(object? sender, RoutedEventArgs e) => Host?.HelpDiag_Click(sender, e);
    private void HelpWolCheckFix_Click(object? sender, RoutedEventArgs e) => Host?.HelpWolCheckFix_Click(sender, e);
    private void HelpResetService_Click(object? sender, RoutedEventArgs e) => Host?.HelpResetService_Click(sender, e);
    private void HelpCopy_Click(object? sender, RoutedEventArgs e) => Host?.HelpCopy_Click(sender, e);
}
