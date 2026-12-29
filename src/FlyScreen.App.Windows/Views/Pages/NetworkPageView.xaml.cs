using System.Collections;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using FlyScreen.Models;

namespace FlyScreen.Views.Pages;

/// <summary>
/// 页视图：只负责本页结构与呈现；事件转发给主窗口的既有逻辑，后续按页迁入页视图模型。
/// </summary>
public partial class NetworkPageView : Grid
{
    private FlyScreen.MainWindow? Host => System.Windows.Window.GetWindow(this) as FlyScreen.MainWindow;
    private bool _syncingDeviceColumns;

    public NetworkPageView()
    {
        InitializeComponent();
        Loaded += (_, _) => SyncDeviceListColumns();
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible) SyncDeviceListColumns();
        };
        SizeChanged += (_, _) => SyncDeviceListColumns();
    }

    /// <summary>类型列按当前表头与通道标签实测，表头与各行共用同一宽度。</summary>
    public void SyncDeviceListColumns()
    {
        if (_syncingDeviceColumns) return;
        _syncingDeviceColumns = true;
        try
        {
            ApplyMeasuredKindWidth();
        }
        finally
        {
            _syncingDeviceColumns = false;
        }

        Dispatcher.BeginInvoke(() =>
        {
            if (_syncingDeviceColumns) return;
            _syncingDeviceColumns = true;
            try
            {
                ApplyMeasuredKindWidth();
                if (DeviceInventoryList?.Items.Count > 0
                    && VisualTreeHelper.GetChildrenCount(DeviceInventoryList) == 0)
                {
                    Dispatcher.BeginInvoke(SyncDeviceListColumns, DispatcherPriority.ContextIdle);
                }
            }
            finally
            {
                _syncingDeviceColumns = false;
            }
        }, DispatcherPriority.Loaded);
    }

    void ApplyMeasuredKindWidth()
        => ApplyDeviceKindColumnWidth(MeasureDeviceKindColumnWidth());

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

        // 标签右边距 12，再留测量余量
        return Math.Ceiling(max) + 12 + 8;
    }

    double MeasureKindText(string? text)
    {
        if (string.IsNullOrEmpty(text)) return 0;
        var probe = new TextBlock
        {
            Text = text,
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            FontFamily = DevColKind?.FontFamily ?? new System.Windows.Media.FontFamily("Microsoft YaHei UI"),
            TextWrapping = TextWrapping.NoWrap
        };
        probe.Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));
        return probe.DesiredSize.Width;
    }

    void ApplyDeviceKindColumnWidth(double width)
    {
        var len = new GridLength(width);
        if (DevListHeaderGrid is { ColumnDefinitions.Count: > 1 })
            DevListHeaderGrid.ColumnDefinitions[1].Width = len;
        ApplyKindWidth(DeviceInventoryList, len);
    }

    static void ApplyKindWidth(DependencyObject? node, GridLength len)
    {
        if (node is null) return;
        if (node is Grid grid)
        {
            if (grid.ColumnDefinitions.Count == 5)
                grid.ColumnDefinitions[1].Width = len;
            else if (IsChannelGrid(grid))
                grid.ColumnDefinitions[0].Width = len;
        }

        var count = VisualTreeHelper.GetChildrenCount(node);
        for (var i = 0; i < count; i++)
            ApplyKindWidth(VisualTreeHelper.GetChild(node, i), len);
    }

    static bool IsChannelGrid(Grid grid)
        => grid.ColumnDefinitions.Count == 3
           && grid.ColumnDefinitions[1].Width.IsStar
           && grid.ColumnDefinitions[2].Width.IsStar;

    private void AddEndpoint_Click(object sender, RoutedEventArgs e) => Host?.AddEndpoint_Click(sender, e);
    private void RefreshNics_Click(object sender, RoutedEventArgs e) => Host?.RefreshNics_Click(sender, e);
    private void TestEndpoint_Click(object sender, RoutedEventArgs e) => Host?.TestEndpoint_Click(sender, e);
    private void WakeEndpoint_Click(object sender, RoutedEventArgs e) => Host?.WakeEndpoint_Click(sender, e);
    private void DeleteEndpoint_Click(object sender, RoutedEventArgs e) => Host?.DeleteEndpoint_Click(sender, e);
    private void RelayNode_Changed(object sender, RoutedEventArgs e) => Host?.RelayNode_Changed(sender, e);
    private void RefreshDiscovery_Click(object sender, RoutedEventArgs e) => Host?.RefreshDiscovery_Click(sender, e);
    private void ConnConfigHelp_Click(object sender, RoutedEventArgs e)
        => FlyScreen.Helpers.PageHintHelp.Show(ConnConfigHelpPopup, ConnConfigHelpBody, ConnConfigHintText?.Text);
    private void DiscoveryHelp_Click(object sender, RoutedEventArgs e)
        => FlyScreen.Helpers.PageHintHelp.Show(DiscoveryHelpPopup, DiscoveryHelpBody, DiscoveryHintText?.Text);
    private void DevFilter_Click(object sender, RoutedEventArgs e) => Host?.DevFilter_Click(sender, e);
    private void DevicePrimaryAction_Click(object sender, RoutedEventArgs e) => Host?.DevicePrimaryAction_Click(sender, e);
    private void DeviceSecondaryAction_Click(object sender, RoutedEventArgs e) => Host?.DeviceSecondaryAction_Click(sender, e);
    private void DeviceWake_Click(object sender, RoutedEventArgs e) => Host?.DeviceWake_Click(sender, e);
}
