using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace FlyScreen.Views.Pages;

/// <summary>
/// 页视图：只负责本页结构与呈现；事件转发给主窗口的既有逻辑，后续按页迁入页视图模型。
/// </summary>
public partial class SecurityPageView : Grid
{
    private FlyScreen.MainWindow? Host => System.Windows.Window.GetWindow(this) as FlyScreen.MainWindow;

    public SecurityPageView()
    {
        InitializeComponent();
    }
    private void SecurityHelp_Click(object sender, RoutedEventArgs e)
        => FlyScreen.Helpers.PageHintHelp.Show(SecurityHelpPopup, SecurityHelpBody, SecurityHintText?.Text, SecuritySyncHintText?.Text);
    private void NewKey_Click(object sender, RoutedEventArgs e) => Host?.NewKey_Click(sender, e);
    private void SyncKey_Click(object sender, RoutedEventArgs e) => Host?.SyncKey_Click(sender, e);
    private void CopyKey_Click(object sender, RoutedEventArgs e) => Host?.CopyKey_Click(sender, e);
}



