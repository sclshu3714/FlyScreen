using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Input;
using Avalonia.VisualTree;

namespace FlyScreen.DesktopUi.Views.Pages;

/// <summary>
/// 页视图：只负责本页结构与呈现，事件转给主窗口既有逻辑，后续按页迁入页视图模型。
/// </summary>
public partial class LogPageView : Grid
{
    public LogPageView()
    {
        InitializeComponent();
    }

    private FlyScreen.DesktopUi.MainWindow? Host => this.FindAncestorOfType<FlyScreen.DesktopUi.MainWindow>();
    private void LogHelp_Click(object? sender, RoutedEventArgs e)
        => FlyScreen.DesktopUi.Helpers.PageHintHelp.Show(LogHelpPopup, LogHelpBody, LogHintText?.Text);
    private void LogFilter_Changed(object? sender, SelectionChangedEventArgs e) => Host?.LogFilter_Changed(sender, e);
    private void LogList_KeyDown(object? sender, KeyEventArgs e) => Host?.LogList_KeyDown(sender, e);
}
