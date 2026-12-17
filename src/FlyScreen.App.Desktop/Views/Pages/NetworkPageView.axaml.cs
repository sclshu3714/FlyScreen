using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Input;
using Avalonia.VisualTree;

namespace FlyScreen.DesktopUi.Views.Pages;

/// <summary>
/// 页视图：只负责本页结构与呈现，事件转给主窗口既有逻辑，后续按页迁入页视图模型。
/// </summary>
public partial class NetworkPageView : Grid
{
    public NetworkPageView()
    {
        InitializeComponent();
    }

    private FlyScreen.DesktopUi.MainWindow? Host => this.FindAncestorOfType<FlyScreen.DesktopUi.MainWindow>();
    private void AddEndpoint_Click(object? sender, RoutedEventArgs e) => Host?.AddEndpoint_Click(sender, e);
    private void RefreshNics_Click(object? sender, RoutedEventArgs e) => Host?.RefreshNics_Click(sender, e);
    private void EndpointKind_SelectionChanged(object? sender, SelectionChangedEventArgs e) => Host?.EndpointKind_SelectionChanged(sender, e);
    private void TestEndpoint_Click(object? sender, RoutedEventArgs e) => Host?.TestEndpoint_Click(sender, e);
    private void WakeEndpoint_Click(object? sender, RoutedEventArgs e) => Host?.WakeEndpoint_Click(sender, e);
    private void DeleteEndpoint_Click(object? sender, RoutedEventArgs e) => Host?.DeleteEndpoint_Click(sender, e);
    private void RelayNode_Changed(object? sender, RoutedEventArgs e) => Host?.RelayNode_Changed(sender, e);
    private void RefreshDiscovery_Click(object? sender, RoutedEventArgs e) => Host?.RefreshDiscovery_Click(sender, e);
    private void DevFilter_Click(object? sender, RoutedEventArgs e) => Host?.DevFilter_Click(sender, e);
    private void DevicePrimaryAction_Click(object? sender, RoutedEventArgs e) => Host?.DevicePrimaryAction_Click(sender, e);
    private void DeviceSecondaryAction_Click(object? sender, RoutedEventArgs e) => Host?.DeviceSecondaryAction_Click(sender, e);
}
