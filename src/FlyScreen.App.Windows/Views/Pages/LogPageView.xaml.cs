using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace FlyScreen.Views.Pages;

/// <summary>
/// 页视图：只负责本页结构与呈现；事件转发给主窗口的既有逻辑，后续按页迁入页视图模型。
/// </summary>
public partial class LogPageView : Grid
{
    private FlyScreen.MainWindow? Host => System.Windows.Window.GetWindow(this) as FlyScreen.MainWindow;

    public LogPageView()
    {
        InitializeComponent();
    }
    private void LogHelp_Click(object sender, RoutedEventArgs e)
        => FlyScreen.Helpers.PageHintHelp.Show(LogHelpPopup, LogHelpBody, LogHintText?.Text);
    private void LogFilter_Changed(object sender, SelectionChangedEventArgs e) => Host?.LogFilter_Changed(sender, e);
    private void LogPrev_Click(object sender, RoutedEventArgs e) => Host?.LogPrev_Click(sender, e);
    private void LogNext_Click(object sender, RoutedEventArgs e) => Host?.LogNext_Click(sender, e);
    private void LogLatest_Click(object sender, RoutedEventArgs e) => Host?.LogLatest_Click(sender, e);
    private void LogDate_Click(object sender, RoutedEventArgs e) => Host?.LogDate_Click(sender, e);
    private void LogDownload_Click(object sender, RoutedEventArgs e) => Host?.LogDownload_Click(sender, e);
    private void LogCopy_Click(object sender, RoutedEventArgs e) => Host?.LogCopy_Click(sender, e);
    private void LogClear_Click(object sender, RoutedEventArgs e) => Host?.LogClear_Click(sender, e);
    private void LogList_ScrollChanged(object sender, ScrollChangedEventArgs e) => Host?.LogList_ScrollChanged(sender, e);

    private void LogCopy_Executed(object sender, ExecutedRoutedEventArgs e) => Host?.LogCopy_Executed(sender, e);
}
