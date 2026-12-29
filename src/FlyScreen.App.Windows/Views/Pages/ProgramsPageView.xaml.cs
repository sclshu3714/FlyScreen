using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace FlyScreen.Views.Pages;

/// <summary>
/// 页视图：只负责本页结构与呈现；事件转发给主窗口的既有逻辑，后续按页迁入页视图模型。
/// </summary>
public partial class ProgramsPageView : Grid
{
    private FlyScreen.MainWindow? Host => System.Windows.Window.GetWindow(this) as FlyScreen.MainWindow;

    public ProgramsPageView()
    {
        InitializeComponent();
    }
    private void ProgHelp_Click(object sender, RoutedEventArgs e)
        => FlyScreen.Helpers.PageHintHelp.Show(ProgHelpPopup, ProgHelpBody, ProgHintText?.Text);
    private void ProgAdd_Click(object sender, RoutedEventArgs e) => Host?.ProgAdd_Click(sender, e);
    private void ProgDelete_Click(object sender, RoutedEventArgs e) => Host?.ProgDelete_Click(sender, e);
    private void ProgStart_Click(object sender, RoutedEventArgs e) => Host?.ProgStart_Click(sender, e);
    private void ProgStop_Click(object sender, RoutedEventArgs e) => Host?.ProgStop_Click(sender, e);
    private void ProgList_SizeChanged(object sender, SizeChangedEventArgs e) => Host?.ProgList_SizeChanged(sender, e);
    private void ProgRowStart_Click(object sender, RoutedEventArgs e) => Host?.ProgRowStart_Click(sender, e);
    private void ProgRowEdit_Click(object sender, RoutedEventArgs e) => Host?.ProgRowEdit_Click(sender, e);
    private void ProgRowLog_Click(object sender, RoutedEventArgs e) => Host?.ProgRowLog_Click(sender, e);
    private void ProgRowShare_Click(object sender, RoutedEventArgs e) => Host?.ProgRowShare_Click(sender, e);
    private void ProgRowSettings_Click(object sender, RoutedEventArgs e) => Host?.ProgRowSettings_Click(sender, e);
    private void ProgRowDelete_Click(object sender, RoutedEventArgs e) => Host?.ProgRowDelete_Click(sender, e);
}



