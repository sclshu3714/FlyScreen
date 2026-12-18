using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace FlyScreen.Views.Pages;

/// <summary>
/// 页视图：只负责本页结构与呈现；事件转发给主窗口的既有逻辑，后续按页迁入页视图模型。
/// </summary>
public partial class HelpPageView : Grid
{
    private FlyScreen.MainWindow? Host => System.Windows.Window.GetWindow(this) as FlyScreen.MainWindow;

    public HelpPageView()
    {
        InitializeComponent();
    }
    private void HelpDoc_Click(object sender, RoutedEventArgs e) => Host?.HelpDoc_Click(sender, e);
    private void HelpUpdate_Click(object sender, RoutedEventArgs e) => Host?.HelpUpdate_Click(sender, e);
    private void HelpDiag_Click(object sender, RoutedEventArgs e) => Host?.HelpDiag_Click(sender, e);
    private void HelpWolCheckFix_Click(object sender, RoutedEventArgs e) => Host?.HelpWolCheckFix_Click(sender, e);
    private void HelpResetService_Click(object sender, RoutedEventArgs e) => Host?.HelpResetService_Click(sender, e);
}



