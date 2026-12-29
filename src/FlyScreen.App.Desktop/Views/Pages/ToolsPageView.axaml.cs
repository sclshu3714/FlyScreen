using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Input;
using Avalonia.VisualTree;

namespace FlyScreen.DesktopUi.Views.Pages;

/// <summary>
/// 页视图：只负责本页结构与呈现，事件转给主窗口既有逻辑，后续按页迁入页视图模型。
/// </summary>
public partial class ToolsPageView : Grid
{
    public ToolsPageView()
    {
        InitializeComponent();
    }

    private FlyScreen.DesktopUi.MainWindow? Host => this.FindAncestorOfType<FlyScreen.DesktopUi.MainWindow>();
    private void ToolsHelp_Click(object? sender, RoutedEventArgs e)
        => FlyScreen.DesktopUi.Helpers.PageHintHelp.Show(ToolsHelpPopup, ToolsHelpBody, ToolsHintText?.Text);
    private void ToolsImport_Click(object? sender, RoutedEventArgs e) => Host?.ToolsImport_Click(sender, e);
    private void ToolsCatalogHost_SizeChanged(object? sender, SizeChangedEventArgs e) => Host?.ToolsCatalogHost_SizeChanged(sender, e);
    private void ToolCard_PointerPressed(object? sender, PointerPressedEventArgs e) => Host?.ToolCard_PointerPressed(sender, e);
    private void ToolCard_PointerEntered(object? sender, PointerEventArgs e) => Host?.ToolCard_PointerEntered(sender, e);
    private void ToolCard_PointerExited(object? sender, PointerEventArgs e) => Host?.ToolCard_PointerExited(sender, e);
    private void ToolCardMore_Click(object? sender, RoutedEventArgs e) => Host?.ToolCardMore_Click(sender, e);
}
