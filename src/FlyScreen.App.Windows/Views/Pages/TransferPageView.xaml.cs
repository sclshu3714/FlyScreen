using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace FlyScreen.Views.Pages;

/// <summary>
/// 页视图：只负责本页结构与呈现；事件转发给主窗口的既有逻辑，后续按页迁入页视图模型。
/// </summary>
public partial class TransferPageView : Grid
{
    private FlyScreen.MainWindow? Host => System.Windows.Window.GetWindow(this) as FlyScreen.MainWindow;

    public TransferPageView()
    {
        InitializeComponent();
    }
    private void XferHelp_Click(object sender, RoutedEventArgs e)
        => FlyScreen.Helpers.PageHintHelp.Show(XferHelpPopup, XferHelpBody, XferHintText?.Text);
    private void DirectTransfer_Click(object sender, RoutedEventArgs e) => Host?.DirectTransfer_Click(sender, e);
    private void OpenInbox_Click(object sender, RoutedEventArgs e) => Host?.OpenInbox_Click(sender, e);
    private void ReceiveClipboardFiles_Click(object sender, RoutedEventArgs e) => Host?.ReceiveClipboardFiles_Click(sender, e);
    private void ClearTransfers_Click(object sender, RoutedEventArgs e) => Host?.ClearTransfers_Click(sender, e);
    private void TransferList_MouseDoubleClick(object sender, MouseButtonEventArgs e) => Host?.TransferList_MouseDoubleClick(sender, e);
    private void TransferList_SizeChanged(object sender, SizeChangedEventArgs e) => Host?.TransferList_SizeChanged(sender, e);
    private void TransferFileName_Click(object sender, MouseButtonEventArgs e) => Host?.TransferFileName_Click(sender, e);
    private void DeleteTransfer_Click(object sender, RoutedEventArgs e) => Host?.DeleteTransfer_Click(sender, e);
    private void RetryTransfer_Click(object sender, RoutedEventArgs e) => Host?.RetryTransfer_Click(sender, e);
}



