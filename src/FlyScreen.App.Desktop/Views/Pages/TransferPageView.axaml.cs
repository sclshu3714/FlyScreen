using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Input;
using Avalonia.VisualTree;

namespace FlyScreen.DesktopUi.Views.Pages;

/// <summary>
/// 页视图：只负责本页结构与呈现，事件转给主窗口既有逻辑，后续按页迁入页视图模型。
/// </summary>
public partial class TransferPageView : Grid
{
    public TransferPageView()
    {
        InitializeComponent();
    }

    private FlyScreen.DesktopUi.MainWindow? Host => this.FindAncestorOfType<FlyScreen.DesktopUi.MainWindow>();
    private void XferHelp_Click(object? sender, RoutedEventArgs e)
        => FlyScreen.DesktopUi.Helpers.PageHintHelp.Show(XferHelpPopup, XferHelpBody, XferHintText?.Text);
    private void DirectTransfer_Click(object? sender, RoutedEventArgs e) => Host?.DirectTransfer_Click(sender, e);
    private void OpenInbox_Click(object? sender, RoutedEventArgs e) => Host?.OpenInbox_Click(sender, e);
    private void ReceiveClipboardFiles_Click(object? sender, RoutedEventArgs e) => Host?.ReceiveClipboardFiles_Click(sender, e);
    private void ClearTransfers_Click(object? sender, RoutedEventArgs e) => Host?.ClearTransfers_Click(sender, e);
    private void TransferFileName_PointerPressed(object? sender, PointerPressedEventArgs e) => Host?.TransferFileName_PointerPressed(sender, e);
    private void TransferFileName_DoubleTapped(object? sender, TappedEventArgs e) => Host?.TransferFileName_DoubleTapped(sender, e);
    private void DeleteTransfer_Click(object? sender, RoutedEventArgs e) => Host?.DeleteTransfer_Click(sender, e);
    private void RetryTransfer_Click(object? sender, RoutedEventArgs e) => Host?.RetryTransfer_Click(sender, e);
}
