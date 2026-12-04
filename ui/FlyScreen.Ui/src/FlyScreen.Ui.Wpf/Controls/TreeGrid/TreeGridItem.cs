using System.Collections;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace FlyScreen.Ui.Controls;

/// <summary>TreeGrid 节点：Header + Values（按 Headers.Group 取值）。</summary>
[TemplatePart(Name = "PART_Cells", Type = typeof(Panel))]
public class TreeGridItem : HeaderedItemsControl
{
    static TreeGridItem()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(TreeGridItem),
            new FrameworkPropertyMetadata(typeof(TreeGridItem)));
    }

    public static readonly DependencyProperty ValuesProperty =
        DependencyProperty.Register(nameof(Values), typeof(IDictionary), typeof(TreeGridItem),
            new FrameworkPropertyMetadata(null, (d, _) => ((TreeGridItem)d).RebuildCells()));

    public static readonly DependencyProperty IsExpandedProperty =
        DependencyProperty.Register(nameof(IsExpanded), typeof(bool), typeof(TreeGridItem),
            new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));

    private Panel? _cells;

    public IDictionary? Values
    {
        get => (IDictionary?)GetValue(ValuesProperty);
        set => SetValue(ValuesProperty, value);
    }

    public bool IsExpanded
    {
        get => (bool)GetValue(IsExpandedProperty);
        set => SetValue(IsExpandedProperty, value);
    }

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        _cells = GetTemplateChild("PART_Cells") as Panel;
        RebuildCells();
    }

    protected override DependencyObject GetContainerForItemOverride() => new TreeGridItem();

    protected override bool IsItemItsOwnContainerOverride(object item) => item is TreeGridItem;

    private void RebuildCells()
    {
        if (_cells is null) return;
        _cells.Children.Clear();

        var tree = FindTreeGrid();
        if (tree?.Headers is null) return;

        foreach (var header in tree.Headers)
        {
            object? value = null;
            if (!string.IsNullOrEmpty(header.Group) && Values is not null && Values.Contains(header.Group))
                value = Values[header.Group];

            _cells.Children.Add(new TextBlock
            {
                Text = value?.ToString() ?? string.Empty,
                Width = header.Width,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(0, 0, 8, 0)
            });
        }
    }

    private TreeGrid? FindTreeGrid()
    {
        DependencyObject? current = this;
        while (current is not null)
        {
            if (current is TreeGrid tree) return tree;
            current = VisualTreeHelper.GetParent(current) ?? LogicalTreeHelper.GetParent(current);
        }
        return null;
    }
}
