using System.Collections;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FlyScreen.Models;

namespace FlyScreen.DesktopUi.Views.Pages;

/// <summary>
/// 页视图：只负责本页结构与呈现，事件转给主窗口既有逻辑，后续按页迁入页视图模型。
/// </summary>
public partial class NetworkPageView : Grid
{
    private bool _syncingDeviceColumns;

    public NetworkPageView()
    {
        InitializeComponent();
        AttachedToVisualTree += (_, _) => SyncDeviceListColumns();
        PropertyChanged += (_, e) =>
        {
            if (e.Property == IsVisibleProperty && IsVisible)
                SyncDeviceListColumns();
        };
        SizeChanged += (_, _) => SyncDeviceListColumns();
    }

    private FlyScreen.DesktopUi.MainWindow? Host => this.FindAncestorOfType<FlyScreen.DesktopUi.MainWindow>();

    /// <summary>类型列按当前表头与通道标签实测，表头与各行共用同一宽度。</summary>
    public void SyncDeviceListColumns()
    {
        if (_syncingDeviceColumns) return;
        _syncingDeviceColumns = true;
        try
        {
            ApplyDeviceKindColumnWidth(MeasureDeviceKindColumnWidth());
        }
        finally
        {
            _syncingDeviceColumns = false;
        }

        Dispatcher.UIThread.Post(() =>
        {
            if (_syncingDeviceColumns) return;
            _syncingDeviceColumns = true;
            try
            {
                ApplyDeviceKindColumnWidth(MeasureDeviceKindColumnWidth());
                if (DeviceInventoryList?.ItemCount > 0
                    && DeviceInventoryList.GetVisualChildren().Any() == false)
                {
                    Dispatcher.UIThread.Post(SyncDeviceListColumns, DispatcherPriority.Background);
                }
            }
            finally
            {
                _syncingDeviceColumns = false;
            }
        }, DispatcherPriority.Loaded);
    }

    double MeasureDeviceKindColumnWidth()
    {
        double max = MeasureKindText(DevColKind?.Text);
        if (DeviceInventoryList?.ItemsSource is IEnumerable items)
        {
            foreach (var obj in items)
            {
                if (obj is not DeviceInventoryItem item) continue;
                foreach (var row in item.ChannelRows)
                    max = Math.Max(max, MeasureKindText(row.KindLabel));
            }
        }

        return Math.Ceiling(max) + 12 + 8;
    }

    static double MeasureKindText(string? text)
    {
        if (string.IsNullOrEmpty(text)) return 0;
        var probe = new TextBlock
        {
            Text = text,
            FontSize = 12,
            FontWeight = FontWeight.SemiBold,
            TextWrapping = TextWrapping.NoWrap
        };
        probe.Measure(Size.Infinity);
        return probe.DesiredSize.Width;
    }

    void ApplyDeviceKindColumnWidth(double width)
    {
        var len = new GridLength(width);
        if (DevListHeaderGrid is { ColumnDefinitions.Count: > 1 })
            DevListHeaderGrid.ColumnDefinitions[1].Width = len;
        ApplyKindWidth(DeviceInventoryList, len);
    }

    static void ApplyKindWidth(Visual? node, GridLength len)
    {
        if (node is null) return;
        if (node is Avalonia.Controls.Grid grid)
        {
            if (grid.ColumnDefinitions.Count == 5)
                grid.ColumnDefinitions[1].Width = len;
            else if (IsChannelGrid(grid))
                grid.ColumnDefinitions[0].Width = len;
        }

        foreach (var child in node.GetVisualChildren())
            ApplyKindWidth(child, len);
    }

    static bool IsChannelGrid(Avalonia.Controls.Grid grid)
        => grid.ColumnDefinitions.Count == 3
           && grid.ColumnDefinitions[1].Width.IsStar
           && grid.ColumnDefinitions[2].Width.IsStar;

    private void AddEndpoint_Click(object? sender, RoutedEventArgs e) => Host?.AddEndpoint_Click(sender, e);
    private void RefreshNics_Click(object? sender, RoutedEventArgs e) => Host?.RefreshNics_Click(sender, e);
    private void TestEndpoint_Click(object? sender, RoutedEventArgs e) => Host?.TestEndpoint_Click(sender, e);
    private void WakeEndpoint_Click(object? sender, RoutedEventArgs e) => Host?.WakeEndpoint_Click(sender, e);
    private void DeleteEndpoint_Click(object? sender, RoutedEventArgs e) => Host?.DeleteEndpoint_Click(sender, e);
    private void RelayNode_Changed(object? sender, RoutedEventArgs e) => Host?.RelayNode_Changed(sender, e);
    private void RefreshDiscovery_Click(object? sender, RoutedEventArgs e) => Host?.RefreshDiscovery_Click(sender, e);
    private void ConnConfigHelp_Click(object? sender, RoutedEventArgs e)
        => FlyScreen.DesktopUi.Helpers.PageHintHelp.Show(ConnConfigHelpPopup, ConnConfigHelpBody, ConnConfigHintText?.Text);
    private void DiscoveryHelp_Click(object? sender, RoutedEventArgs e)
        => FlyScreen.DesktopUi.Helpers.PageHintHelp.Show(DiscoveryHelpPopup, DiscoveryHelpBody, DiscoveryHintText?.Text);
    private void DevFilter_Click(object? sender, RoutedEventArgs e) => Host?.DevFilter_Click(sender, e);
    private void DevicePrimaryAction_Click(object? sender, RoutedEventArgs e) => Host?.DevicePrimaryAction_Click(sender, e);
    private void DeviceSecondaryAction_Click(object? sender, RoutedEventArgs e) => Host?.DeviceSecondaryAction_Click(sender, e);
    private void DeviceWake_Click(object? sender, RoutedEventArgs e) => Host?.DeviceWake_Click(sender, e);
}
