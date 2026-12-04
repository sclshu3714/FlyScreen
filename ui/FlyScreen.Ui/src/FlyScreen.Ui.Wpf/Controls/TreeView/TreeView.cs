using System.Windows;
using System.Windows.Controls;

namespace FlyScreen.Ui.Controls;

/// <summary>树形列表；项容器为 <see cref="TreeViewItem"/>。</summary>
public class TreeView : System.Windows.Controls.TreeView
{
    static TreeView()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(TreeView),
            new FrameworkPropertyMetadata(typeof(TreeView)));
    }

    protected override DependencyObject GetContainerForItemOverride() => new TreeViewItem();

    protected override bool IsItemItsOwnContainerOverride(object item) => item is TreeViewItem;
}