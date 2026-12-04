namespace FlyScreen.Ui.Controls;

/// <summary>TabView 关闭页签事件参数。</summary>
public sealed class TabViewItemClosingEventArgs : EventArgs
{
    public TabViewItemClosingEventArgs(TabViewItem item) => Item = item;

    public TabViewItem Item { get; }

    public bool Cancel { get; set; }
}
