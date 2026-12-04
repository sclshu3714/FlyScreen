using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace FlyScreen.Ui.Controls;

/// <summary>
/// 树表。HandyControl 无对应控件；视觉对标 HC ListView 卡片行。
/// </summary>
[TemplatePart(Name = "PART_HeaderRow", Type = typeof(Panel))]
public class TreeGrid : ItemsControl
{
    static TreeGrid()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(TreeGrid),
            new FrameworkPropertyMetadata(typeof(TreeGrid)));
    }

    public static readonly DependencyProperty HeadersProperty =
        DependencyProperty.Register(nameof(Headers), typeof(ObservableCollection<TreeGridHeader>), typeof(TreeGrid),
            new FrameworkPropertyMetadata(null, OnHeadersChanged));

    public static readonly DependencyProperty CornerRadiusProperty =
        DependencyProperty.Register(nameof(CornerRadius), typeof(CornerRadius), typeof(TreeGrid),
            new FrameworkPropertyMetadata(new CornerRadius(4)));

    private Panel? _headerRow;

    public ObservableCollection<TreeGridHeader>? Headers
    {
        get => (ObservableCollection<TreeGridHeader>?)GetValue(HeadersProperty);
        set => SetValue(HeadersProperty, value);
    }

    public CornerRadius CornerRadius
    {
        get => (CornerRadius)GetValue(CornerRadiusProperty);
        set => SetValue(CornerRadiusProperty, value);
    }

    public TreeGrid()
    {
        Headers = new ObservableCollection<TreeGridHeader>();
    }

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        _headerRow = GetTemplateChild("PART_HeaderRow") as Panel;
        RebuildHeaderRow();
    }

    protected override DependencyObject GetContainerForItemOverride() => new TreeGridItem();

    protected override bool IsItemItsOwnContainerOverride(object item) => item is TreeGridItem;

    private static void OnHeadersChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var tree = (TreeGrid)d;
        if (e.OldValue is INotifyCollectionChanged oldNotify)
            oldNotify.CollectionChanged -= tree.OnHeadersCollectionChanged;
        if (e.NewValue is INotifyCollectionChanged newNotify)
            newNotify.CollectionChanged += tree.OnHeadersCollectionChanged;
        tree.RebuildHeaderRow();
    }

    private void OnHeadersCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e) =>
        RebuildHeaderRow();

    private void RebuildHeaderRow()
    {
        if (_headerRow is null) return;
        _headerRow.Children.Clear();

        // 与行内 Expander + Header 对齐
        _headerRow.Children.Add(new Border { Width = 22 });
        var headerFg = TryFindResource("ListViewHeaderForegroundBrush") as Brush
                       ?? TryFindResource("TextPrimaryBrush") as Brush;
        _headerRow.Children.Add(new TextBlock
        {
            Text = "名称",
            MinWidth = 120,
            Margin = new Thickness(0, 0, 12, 0),
            VerticalAlignment = VerticalAlignment.Center,
            FontWeight = FontWeights.SemiBold,
            Foreground = headerFg
        });

        if (Headers is null) return;
        foreach (var header in Headers)
        {
            _headerRow.Children.Add(new TextBlock
            {
                Text = header.Title,
                Width = header.Width,
                Margin = new Thickness(0, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center,
                FontWeight = FontWeights.SemiBold,
                Foreground = headerFg
            });
        }
    }
}
