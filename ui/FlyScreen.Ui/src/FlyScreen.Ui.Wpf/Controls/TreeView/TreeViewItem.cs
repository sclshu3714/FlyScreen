using System.Windows;

namespace FlyScreen.Ui.Controls;

/// <summary>树节点；Icon 为本地扩展，其余严格 HandyControl。</summary>
public class TreeViewItem : System.Windows.Controls.TreeViewItem
{
    static TreeViewItem()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(TreeViewItem),
            new FrameworkPropertyMetadata(typeof(TreeViewItem)));
    }

    public static readonly DependencyProperty IconProperty =
        DependencyProperty.Register(nameof(Icon), typeof(object), typeof(TreeViewItem));

    public object? Icon
    {
        get => GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }

    protected override DependencyObject GetContainerForItemOverride() => new TreeViewItem();

    protected override bool IsItemItsOwnContainerOverride(object item) => item is TreeViewItem;
}
