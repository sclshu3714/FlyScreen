using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace FlyScreen.Views.Pages;

/// <summary>
/// 页视图：只负责本页结构与呈现；事件转发给主窗口的既有逻辑，后续按页迁入页视图模型。
/// </summary>
public partial class ToolsPageView : Grid
{
    private FlyScreen.MainWindow? Host => System.Windows.Window.GetWindow(this) as FlyScreen.MainWindow;

    public ToolsPageView()
    {
        InitializeComponent();
    }
    private void ToolsHelp_Click(object sender, RoutedEventArgs e)
        => FlyScreen.Helpers.PageHintHelp.Show(ToolsHelpPopup, ToolsHelpBody, ToolsHintText?.Text);
    private void ToolsImport_Click(object sender, RoutedEventArgs e) => Host?.ToolsImport_Click(sender, e);
    private void ToolsCatalogHost_SizeChanged(object sender, SizeChangedEventArgs e) => Host?.ToolsCatalogHost_SizeChanged(sender, e);
    private void ToolCard_MouseLeftButtonDown(object sender, MouseButtonEventArgs e) => Host?.ToolCard_MouseLeftButtonDown(sender, e);
    private void ToolCard_MouseLeftButtonUp(object sender, MouseButtonEventArgs e) => Host?.ToolCard_MouseLeftButtonUp(sender, e);
    private void ToolCard_MouseMove(object sender, System.Windows.Input.MouseEventArgs e) => Host?.ToolCard_MouseMove(sender, e);
    private void ToolCard_MouseEnter(object sender, System.Windows.Input.MouseEventArgs e) => Host?.ToolCard_MouseEnter(sender, e);
    private void ToolCard_MouseLeave(object sender, System.Windows.Input.MouseEventArgs e) => Host?.ToolCard_MouseLeave(sender, e);
    private void ToolCardMore_Click(object sender, RoutedEventArgs e) => Host?.ToolCardMore_Click(sender, e);
    private void ToolCardMore_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e) => Host?.ToolCardMore_PreviewMouseLeftButtonDown(sender, e);
}



