using System.Collections;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Markup;
using System.Windows.Media;
using Brush = System.Windows.Media.Brush;

namespace FlyScreen.Ui.Controls;

/// <summary>TreeGrid 行：展开树 + 多列；中间列跟随父级 HorizontalOffset。</summary>
[ContentProperty(nameof(Items))]
[TemplatePart(Name = "PART_RowHost", Type = typeof(FrozenColumnsHost))]
[TemplatePart(Name = "PART_Expander", Type = typeof(ToggleButton))]
public class TreeGridItem : HeaderedItemsControl
{
    private FrozenColumnsHost? _rowHost;

    static TreeGridItem()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(TreeGridItem),
            new FrameworkPropertyMetadata(typeof(TreeGridItem)));
    }

    public static readonly DependencyProperty IsExpandedProperty =
        DependencyProperty.Register(nameof(IsExpanded), typeof(bool), typeof(TreeGridItem),
            new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));

    public static readonly DependencyProperty IconProperty =
        DependencyProperty.Register(nameof(Icon), typeof(object), typeof(TreeGridItem));

    public static readonly DependencyProperty ValuesProperty =
        DependencyProperty.Register(nameof(Values), typeof(IDictionary), typeof(TreeGridItem),
            new PropertyMetadata(null, OnValuesChanged));

    public bool IsExpanded
    {
        get => (bool)GetValue(IsExpandedProperty);
        set => SetValue(IsExpandedProperty, value);
    }

    public object? Icon
    {
        get => GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }

    public IDictionary? Values
    {
        get => (IDictionary?)GetValue(ValuesProperty);
        set => SetValue(ValuesProperty, value);
    }

    protected override DependencyObject GetContainerForItemOverride() => new TreeGridItem();

    protected override bool IsItemItsOwnContainerOverride(object item) => item is TreeGridItem;

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        _rowHost = GetTemplateChild("PART_RowHost") as FrozenColumnsHost;
        if (_rowHost is not null)
        {
            var tree = FindTreeGrid();
            if (tree is not null)
            {
                _rowHost.SetBinding(FrozenColumnsHost.HorizontalOffsetProperty, new Binding(nameof(TreeGrid.HorizontalOffset))
                {
                    Source = tree,
                    Mode = BindingMode.OneWay
                });
                _rowHost.ShowHorizontalScrollBar = false;
            }
        }

        RebuildCells();
    }

    protected override void OnHeaderChanged(object oldHeader, object newHeader)
    {
        base.OnHeaderChanged(oldHeader, newHeader);
        RebuildCells();
    }

    private static void OnValuesChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is TreeGridItem item)
            item.RebuildCells();
    }

    private TreeGrid? FindTreeGrid()
    {
        DependencyObject? p = this;
        while (p is not null)
        {
            if (p is TreeGrid tg) return tg;
            p = VisualTreeHelper.GetParent(p) ?? LogicalTreeHelper.GetParent(p);
        }

        return null;
    }

    internal void RefreshFrozenCells() => RebuildCells();

    private void RebuildCells()
    {
        if (_rowHost is null) return;
        var tree = FindTreeGrid();
        var headers = tree?.Headers;
        if (tree is null || headers is null || headers.Count == 0)
        {
            _rowHost.LeftContent = null;
            _rowHost.MiddleContent = BuildHeaderOnly();
            _rowHost.RightContent = null;
            return;
        }

        var split = tree.GetSplit();
        double WidthOf(object h) => h is TreeGridHeader th ? (th.Width > 0 ? th.Width : 120) : 120;
        string GroupOf(object h) => h is TreeGridHeader th
            ? (string.IsNullOrEmpty(th.Group) ? th.Title.Trim().ToLowerInvariant() : th.Group)
            : string.Empty;

        var lines = tree.GridLinesVisibility;
        FrameworkElement Build(int start, int count) =>
            FrozenColumnCells.BuildValueStrip(
                headers,
                Values,
                start,
                count,
                GroupOf,
                WidthOf,
                firstColumnHeaderContent: start == 0 ? BuildFirstCell() : null,
                gridLines: lines);

        _rowHost.LeftContent = split.LeftCount > 0 ? Build(0, split.LeftCount) : null;
        _rowHost.MiddleContent = split.MiddleCount > 0
            ? Build(split.MiddleStart, split.MiddleCount)
            : (split.LeftCount == 0 && split.RightCount == 0 ? BuildHeaderOnly() : null);
        _rowHost.RightContent = split.RightCount > 0 ? Build(split.RightStart, split.RightCount) : null;
        _rowHost.ExtentWidth = FrozenColumnCells.SumWidths(headers, split.MiddleStart, split.MiddleCount, WidthOf);
        _rowHost.ApplySectionDividers(
            FrozenColumnCells.ShowsVertical(lines),
            split.LeftCount > 0,
            split.MiddleCount > 0,
            split.RightCount > 0);

        if (FrozenColumnCells.ShowsHorizontal(lines))
        {
            BorderBrush = TryFindResource("StrokeSecondaryBrush") as Brush
                          ?? System.Windows.Media.Brushes.Gray;
            BorderThickness = new Thickness(0, 0, 0, 1);
            Margin = new Thickness(0);
        }
        else
            BorderThickness = new Thickness(0);
    }

    private FrameworkElement BuildFirstCell()
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        // expander is in template outside; here only header text for column 0 when Values used
        panel.Children.Add(new ContentPresenter
        {
            Content = Header,
            VerticalAlignment = VerticalAlignment.Center
        });
        return panel;
    }

    private FrameworkElement BuildHeaderOnly() => new ContentPresenter
    {
        Content = Header,
        VerticalAlignment = VerticalAlignment.Center
    };
}
