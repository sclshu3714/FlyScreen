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
    private void HelpDoc_Click(object? sender, RoutedEventArgs e) => Host?.HelpDoc_Click(sender, e);
    private void HelpUpdate_Click(object? sender, RoutedEventArgs e) => Host?.HelpUpdate_Click(sender, e);
    private void HelpDiag_Click(object? sender, RoutedEventArgs e) => Host?.HelpDiag_Click(sender, e);
    private void HelpWolCheckFix_Click(object? sender, RoutedEventArgs e) => Host?.HelpWolCheckFix_Click(sender, e);
    private void HelpResetService_Click(object? sender, RoutedEventArgs e) => Host?.HelpResetService_Click(sender, e);
}
