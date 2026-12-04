using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;

namespace FlyScreen.Ui.Avalonia.Controls;

/// <summary>Avalonia TreeView：对标 HC 展开/缩进/选中。</summary>
public class TreeView : global::Avalonia.Controls.TreeView
{
    public static readonly new StyledProperty<CornerRadius> CornerRadiusProperty =
        AvaloniaProperty.Register<TreeView, CornerRadius>(nameof(CornerRadius), new CornerRadius(4));

    public new CornerRadius CornerRadius
    {
        get => GetValue(CornerRadiusProperty);
        set => SetValue(CornerRadiusProperty, value);
    }

    protected override Control CreateContainerForItemOverride(object? item, int index, object? recycleKey) =>
        new TreeViewItem();

    protected override bool NeedsContainerOverride(object? item, int index, out object? recycleKey)
    {
        recycleKey = null;
        return item is not TreeViewItem;
    }
}

public class TreeViewItem : global::Avalonia.Controls.TreeViewItem
{
    public static readonly StyledProperty<object?> IconProperty =
        AvaloniaProperty.Register<TreeViewItem, object?>(nameof(Icon));

    public object? Icon
    {
        get => GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }

    protected override Control CreateContainerForItemOverride(object? item, int index, object? recycleKey) =>
        new TreeViewItem();

    protected override bool NeedsContainerOverride(object? item, int index, out object? recycleKey)
    {
        recycleKey = null;
        return item is not TreeViewItem;
    }
}
