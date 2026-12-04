using System.Windows;

namespace FlyScreen.Ui.Controls;

/// <summary>
/// 虚拟化面板辅助（简化预取：默认上下各多 1 行；可按 <see cref="System.Windows.Controls.VirtualizingPanel.CacheLength"/> 扩展）。
/// </summary>
public static class VirtualizingPanelHelpers
{
    public static (double BeforePx, double AfterPx) GetCachePixels(DependencyObject owner, double rowHeight)
    {
        _ = owner;
        return (rowHeight, rowHeight);
    }
}