namespace FlyScreen.Ui.Controls;

/// <summary>TabView 新增页签事件参数。</summary>
public sealed class TabViewItemAddingEventArgs : EventArgs
{
    public object? Item { get; set; }

    public TabViewItem? TabItem { get; set; }

    public bool Cancel { get; set; }
}
