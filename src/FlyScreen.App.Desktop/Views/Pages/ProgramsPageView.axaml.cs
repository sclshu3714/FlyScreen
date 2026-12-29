using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Input;
using Avalonia.VisualTree;

namespace FlyScreen.DesktopUi.Views.Pages;

/// <summary>
/// 页视图：只负责本页结构与呈现，事件转给主窗口既有逻辑，后续按页迁入页视图模型。
/// </summary>
public partial class ProgramsPageView : Grid
{
    public ProgramsPageView()
    {
        InitializeComponent();
    }

    private FlyScreen.DesktopUi.MainWindow? Host => this.FindAncestorOfType<FlyScreen.DesktopUi.MainWindow>();
    private void ProgHelp_Click(object? sender, RoutedEventArgs e)
        => FlyScreen.DesktopUi.Helpers.PageHintHelp.Show(ProgHelpPopup, ProgHelpBody, ProgHintText?.Text);
    private void ProgSelectAll_Changed(object? sender, RoutedEventArgs e) => Host?.ProgSelectAll_Changed(sender, e);
    private void ProgRowStart_Click(object? sender, RoutedEventArgs e) => Host?.ProgRowStart_Click(sender, e);
    private void ProgRowEdit_Click(object? sender, RoutedEventArgs e) => Host?.ProgRowEdit_Click(sender, e);
    private void ProgRowLog_Click(object? sender, RoutedEventArgs e) => Host?.ProgRowLog_Click(sender, e);
    private void ProgRowShare_Click(object? sender, RoutedEventArgs e) => Host?.ProgRowShare_Click(sender, e);
    private void ProgRowSettings_Click(object? sender, RoutedEventArgs e) => Host?.ProgRowSettings_Click(sender, e);
    private void ProgRowDelete_Click(object? sender, RoutedEventArgs e) => Host?.ProgRowDelete_Click(sender, e);
}
