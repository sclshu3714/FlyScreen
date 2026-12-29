using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Input;
using Avalonia.VisualTree;

namespace FlyScreen.DesktopUi.Views.Pages;

/// <summary>
/// 页视图：只负责本页结构与呈现，事件转给主窗口既有逻辑，后续按页迁入页视图模型。
/// </summary>
public partial class LayoutPageView : Grid
{
    public LayoutPageView()
    {
        InitializeComponent();
    }

    private FlyScreen.DesktopUi.MainWindow? Host => this.FindAncestorOfType<FlyScreen.DesktopUi.MainWindow>();
    private void LayoutHelp_Click(object? sender, RoutedEventArgs e)
        => FlyScreen.DesktopUi.Helpers.PageHintHelp.Show(LayoutHelpPopup, LayoutHelpBody, LayoutHintText?.Text);
    private void LayoutSegOne_Click(object? sender, RoutedEventArgs e) => Host?.LayoutSegOne_Click(sender, e);
    private void LayoutSegTwo_Click(object? sender, RoutedEventArgs e) => Host?.LayoutSegTwo_Click(sender, e);
    private void AddMachine_Click(object? sender, RoutedEventArgs e) => Host?.AddMachine_Click(sender, e);
    private void RemoveSelectedMachine_Click(object? sender, RoutedEventArgs e) => Host?.RemoveSelectedMachine_Click(sender, e);
    private void Reconnect_Click(object? sender, RoutedEventArgs e) => Host?.Reconnect_Click(sender, e);
    private void SlotCard_PointerPressed(object? sender, PointerPressedEventArgs e) => Host?.SlotCard_PointerPressed(sender, e);
    private void SlotCard_PointerMoved(object? sender, PointerEventArgs e) => Host?.SlotCard_PointerMoved(sender, e);
    private void SlotCard_PointerReleased(object? sender, PointerReleasedEventArgs e) => Host?.SlotCard_PointerReleased(sender, e);
    private void SlotCard_PointerCaptureLost(object? sender, PointerCaptureLostEventArgs e) => Host?.SlotCard_PointerCaptureLost(sender, e);
    private void RemoteShadowMenu_Click(object? sender, RoutedEventArgs e) => Host?.RemoteShadowMenu_Click(sender, e);
    private void SlotRetryConnect_Click(object? sender, RoutedEventArgs e) => Host?.SlotRetryConnect_Click(sender, e);
}
