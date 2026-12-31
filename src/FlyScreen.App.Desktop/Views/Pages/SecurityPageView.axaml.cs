using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Input;
using Avalonia.VisualTree;

namespace FlyScreen.DesktopUi.Views.Pages;

/// <summary>
/// 页视图：只负责本页结构与呈现，事件转给主窗口既有逻辑，后续按页迁入页视图模型。
/// </summary>
public partial class SecurityPageView : Grid
{
    public SecurityPageView()
    {
        InitializeComponent();
    }

    private FlyScreen.DesktopUi.MainWindow? Host => this.FindAncestorOfType<FlyScreen.DesktopUi.MainWindow>();
    private void SecurityHelp_Click(object? sender, RoutedEventArgs e)
        => FlyScreen.DesktopUi.Helpers.PageHintHelp.Show(SecurityHelpPopup, SecurityHelpBody, SecurityHintText?.Text, SecuritySyncHintText?.Text);
    private void NewKey_Click(object? sender, RoutedEventArgs e) => Host?.NewKey_Click(sender, e);
    private void SyncKey_Click(object? sender, RoutedEventArgs e) => Host?.SyncKey_Click(sender, e);
    private void CopyKey_Click(object? sender, RoutedEventArgs e) => Host?.CopyKey_Click(sender, e);
}
