using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace FlyScreen.Ui.Controls;

/// <summary>树节点：可选图标、主题化展开与选中。</summary>
[TemplatePart(Name = "PART_Expander", Type = typeof(ToggleButton))]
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
}