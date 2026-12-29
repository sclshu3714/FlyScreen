using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace FlyScreen.Views.Pages;

/// <summary>
/// 页视图：只负责本页结构与呈现；事件转发给主窗口的既有逻辑，后续按页迁入页视图模型。
/// </summary>
public partial class LayoutPageView : Grid
{
    private FlyScreen.MainWindow? Host => System.Windows.Window.GetWindow(this) as FlyScreen.MainWindow;

    public LayoutPageView()
    {
        InitializeComponent();
    }
    private void LayoutHelp_Click(object sender, RoutedEventArgs e)
        => FlyScreen.Helpers.PageHintHelp.Show(LayoutHelpPopup, LayoutHelpBody, LayoutHintText?.Text);
    private void LayoutSegOne_Click(object sender, RoutedEventArgs e) => Host?.LayoutSegOne_Click(sender, e);
    private void LayoutSegTwo_Click(object sender, RoutedEventArgs e) => Host?.LayoutSegTwo_Click(sender, e);
    private void AddMachine_Click(object sender, RoutedEventArgs e) => Host?.AddMachine_Click(sender, e);
    private void RemoveSelectedMachine_Click(object sender, RoutedEventArgs e) => Host?.RemoveSelectedMachine_Click(sender, e);
    private void Reconnect_Click(object sender, RoutedEventArgs e) => Host?.Reconnect_Click(sender, e);
    private void Matrix_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e) => Host?.Matrix_PreviewMouseLeftButtonDown(sender, e);
    private void Matrix_PreviewMouseMove(object sender, System.Windows.Input.MouseEventArgs e) => Host?.Matrix_PreviewMouseMove(sender, e);
    private void Matrix_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e) => Host?.Matrix_PreviewMouseLeftButtonUp(sender, e);
    private void SlotCard_MouseLeftButtonDown(object sender, MouseButtonEventArgs e) => Host?.SlotCard_MouseLeftButtonDown(sender, e);

    private void Matrix_LostMouseCapture(object sender, System.Windows.Input.MouseEventArgs e) => Host?.Matrix_LostMouseCapture(sender, e);
}
