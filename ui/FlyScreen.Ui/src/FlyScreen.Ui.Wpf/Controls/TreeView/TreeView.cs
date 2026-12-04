using System.Windows;

namespace FlyScreen.Ui.Controls;

/// <summary>树形列表；严格 HandyControl TreeView 结构。</summary>
public class TreeView : System.Windows.Controls.TreeView
{
    static TreeView()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(TreeView),
            new FrameworkPropertyMetadata(typeof(TreeView)));
    }

    public static readonly DependencyProperty CornerRadiusProperty =
        DependencyProperty.Register(nameof(CornerRadius), typeof(CornerRadius), typeof(TreeView),
            new FrameworkPropertyMetadata(new CornerRadius(4)));

    public CornerRadius CornerRadius
    {
        get => (CornerRadius)GetValue(CornerRadiusProperty);
        set => SetValue(CornerRadiusProperty, value);
    }

    protected override DependencyObject GetContainerForItemOverride() => new TreeViewItem();

    protected override bool IsItemItsOwnContainerOverride(object item) => item is TreeViewItem;
}
