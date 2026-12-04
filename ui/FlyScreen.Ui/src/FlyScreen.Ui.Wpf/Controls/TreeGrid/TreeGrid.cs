using System.Collections;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;

namespace FlyScreen.Ui.Controls;

/// <summary>
/// 树形表格：Headers + TreeGridItem；支持左右固定列与控件级横滚。
/// </summary>
[TemplatePart(Name = "PART_FrozenHost", Type = typeof(FrozenColumnsHost))]
[TemplatePart(Name = "PART_FrozenHorizontalScrollBar", Type = typeof(ScrollBar))]
[TemplatePart(Name = "PART_PaginationBar", Type = typeof(PaginationBar))]
[StyleTypedProperty(Property = nameof(ItemContainerStyle), StyleTargetType = typeof(TreeGridItem))]
public class TreeGrid : Selector
{
    private FrozenColumnsHost? _frozenHost;
    private ScrollBar? _frozenHBar;
    private readonly ListPagingHost _paging;

    static TreeGrid()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(TreeGrid),
            new FrameworkPropertyMetadata(typeof(TreeGrid)));
    }

    public static readonly DependencyProperty HeadersProperty =
        DependencyProperty.Register(nameof(Headers), typeof(ObservableCollection<TreeGridHeader>), typeof(TreeGrid),
            new PropertyMetadata(null, OnHeadersPropertyChanged));

    public static readonly DependencyProperty LeftFrozenColumnCountProperty =
        DependencyProperty.Register(nameof(LeftFrozenColumnCount), typeof(int), typeof(TreeGrid),
            new FrameworkPropertyMetadata(0, OnFreezeChanged));

    public static readonly DependencyProperty RightFrozenColumnCountProperty =
        DependencyProperty.Register(nameof(RightFrozenColumnCount), typeof(int), typeof(TreeGrid),
            new FrameworkPropertyMetadata(0, OnFreezeChanged));

    public static readonly DependencyProperty HorizontalOffsetProperty =
        DependencyProperty.Register(nameof(HorizontalOffset), typeof(double), typeof(TreeGrid),
            new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));

    public static readonly DependencyProperty GridLinesVisibilityProperty =
        DependencyProperty.Register(nameof(GridLinesVisibility), typeof(GridLinesVisibility), typeof(TreeGrid),
            new FrameworkPropertyMetadata(GridLinesVisibility.Horizontal, OnGridLinesChanged));

    public static readonly DependencyProperty IsPagingEnabledProperty =
        DependencyProperty.Register(nameof(IsPagingEnabled), typeof(bool), typeof(TreeGrid),
            new FrameworkPropertyMetadata(false, OnPagingChanged));

    public static readonly DependencyProperty PageSizeProperty =
        DependencyProperty.Register(nameof(PageSize), typeof(int), typeof(TreeGrid),
            new FrameworkPropertyMetadata(10, OnPagingChanged));

    public static readonly DependencyProperty PageIndexProperty =
        DependencyProperty.Register(nameof(PageIndex), typeof(int), typeof(TreeGrid),
            new FrameworkPropertyMetadata(1, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnPagingChanged));

    public static readonly DependencyProperty PageCountProperty =
        DependencyProperty.Register(nameof(PageCount), typeof(int), typeof(TreeGrid),
            new FrameworkPropertyMetadata(1));

    public static readonly DependencyProperty TotalCountProperty =
        DependencyProperty.Register(nameof(TotalCount), typeof(int), typeof(TreeGrid),
            new FrameworkPropertyMetadata(0));

    [Bindable(true)]
    public ObservableCollection<TreeGridHeader>? Headers
    {
        get => GetValue(HeadersProperty) as ObservableCollection<TreeGridHeader>;
        set => SetValue(HeadersProperty, value);
    }

    /// <summary>行列分割线：None / Horizontal / Vertical / All。</summary>
    public GridLinesVisibility GridLinesVisibility
    {
        get => (GridLinesVisibility)GetValue(GridLinesVisibilityProperty);
        set => SetValue(GridLinesVisibilityProperty, value);
    }

    public int LeftFrozenColumnCount
    {
        get => (int)GetValue(LeftFrozenColumnCountProperty);
        set => SetValue(LeftFrozenColumnCountProperty, value);
    }

    public int RightFrozenColumnCount
    {
        get => (int)GetValue(RightFrozenColumnCountProperty);
        set => SetValue(RightFrozenColumnCountProperty, value);
    }

    public double HorizontalOffset
    {
        get => (double)GetValue(HorizontalOffsetProperty);
        set => SetValue(HorizontalOffsetProperty, value);
    }

    public bool IsPagingEnabled
    {
        get => (bool)GetValue(IsPagingEnabledProperty);
        set => SetValue(IsPagingEnabledProperty, value);
    }

    public int PageSize
    {
        get => (int)GetValue(PageSizeProperty);
        set => SetValue(PageSizeProperty, value);
    }

    public int PageIndex
    {
        get => (int)GetValue(PageIndexProperty);
        set => SetValue(PageIndexProperty, value);
    }

    public int PageCount
    {
        get => (int)GetValue(PageCountProperty);
        private set => SetValue(PageCountProperty, value);
    }

    public int TotalCount
    {
        get => (int)GetValue(TotalCountProperty);
        private set => SetValue(TotalCountProperty, value);
    }

    public TreeGrid()
    {
        _paging = new ListPagingHost(
            () => IsPagingEnabled,
            () => PageSize,
            () => PageIndex,
            i => SetCurrentValue(PageIndexProperty, i),
            c => SetCurrentValue(PageCountProperty, c),
            t => SetCurrentValue(TotalCountProperty, t),
            src => ItemsSource = src,
            () => ItemsSource);
        Headers = [];
        Headers.CollectionChanged += OnHeadersCollectionChanged;
    }

    public FrozenColumnSplit GetSplit() =>
        FrozenColumns.Split(Headers?.Count ?? 0, LeftFrozenColumnCount, RightFrozenColumnCount);

    protected override DependencyObject GetContainerForItemOverride() => new TreeGridItem();

    protected override bool IsItemItsOwnContainerOverride(object item) => item is TreeGridItem;

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        if (_frozenHost is not null)
            _frozenHost.ScrollMetricsChanged -= OnFrozenScrollMetricsChanged;

        _frozenHost = GetTemplateChild("PART_FrozenHost") as FrozenColumnsHost;
        if (_frozenHost is not null)
        {
            _frozenHost.SetBinding(FrozenColumnsHost.HorizontalOffsetProperty, new Binding(nameof(HorizontalOffset))
            {
                Source = this,
                Mode = BindingMode.TwoWay
            });
            _frozenHost.ScrollMetricsChanged += OnFrozenScrollMetricsChanged;
        }

        _frozenHBar = GetTemplateChild("PART_FrozenHorizontalScrollBar") as ScrollBar;
        if (_frozenHBar is not null)
        {
            _frozenHBar.SetBinding(RangeBase.ValueProperty, new Binding(nameof(HorizontalOffset))
            {
                Source = this,
                Mode = BindingMode.TwoWay
            });
        }

        _paging.AttachPager(GetTemplateChild("PART_PaginationBar") as PaginationBar);
        RefreshFrozenLayout();
        _paging.Refresh();
    }

    protected override void OnItemsSourceChanged(IEnumerable oldValue, IEnumerable newValue)
    {
        base.OnItemsSourceChanged(oldValue, newValue);
        _paging.OnExternalItemsSourceChanged(newValue);
    }

    private static void OnPagingChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is TreeGrid g)
            g._paging.Refresh();
    }

    internal void RefreshFrozenLayout()
    {
        if (_frozenHost is null || Headers is null) return;

        var split = GetSplit();
        double WidthOf(object h) => h is TreeGridHeader th ? (th.Width > 0 ? th.Width : 120) : 120;
        string TitleOf(object h) => h is TreeGridHeader th ? th.Title : string.Empty;

        var lines = GridLinesVisibility;
        _frozenHost.LeftContent = split.LeftCount > 0
            ? FrozenColumnCells.BuildHeaderStrip(Headers, 0, split.LeftCount, TitleOf, WidthOf, lines)
            : null;
        _frozenHost.MiddleContent = split.MiddleCount > 0
            ? FrozenColumnCells.BuildHeaderStrip(Headers, split.MiddleStart, split.MiddleCount, TitleOf, WidthOf, lines)
            : null;
        _frozenHost.RightContent = split.RightCount > 0
            ? FrozenColumnCells.BuildHeaderStrip(Headers, split.RightStart, split.RightCount, TitleOf, WidthOf, lines)
            : null;

        _frozenHost.ExtentWidth = FrozenColumnCells.SumWidths(Headers, split.MiddleStart, split.MiddleCount, WidthOf);
        _frozenHost.ShowHorizontalScrollBar = false;
        _frozenHost.ApplySectionDividers(
            FrozenColumnCells.ShowsVertical(lines),
            split.LeftCount > 0,
            split.MiddleCount > 0,
            split.RightCount > 0);
        SyncFrozenHorizontalScrollBar();
    }

    private void OnFrozenScrollMetricsChanged(object? sender, EventArgs e) => SyncFrozenHorizontalScrollBar();

    private void SyncFrozenHorizontalScrollBar()
    {
        if (_frozenHBar is null || _frozenHost is null)
            return;

        var scrollable = _frozenHost.ScrollableWidth;
        _frozenHBar.Minimum = 0;
        _frozenHBar.Maximum = scrollable;
        _frozenHBar.ViewportSize = Math.Max(1, _frozenHost.ViewportWidth);
        _frozenHBar.Visibility = scrollable > 0.5 ? Visibility.Visible : Visibility.Collapsed;
        if (HorizontalOffset > scrollable)
            SetCurrentValue(HorizontalOffsetProperty, scrollable);
    }

    private static void OnFreezeChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TreeGrid g) return;
        g.RefreshFrozenLayout();
        g.RefreshItemRows();
    }

    private static void OnGridLinesChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TreeGrid g) return;
        g.RefreshFrozenLayout();
        g.RefreshItemRows();
    }

    private void RefreshItemRows()
    {
        for (var i = 0; i < Items.Count; i++)
            RefreshItemRecursive(ItemContainerGenerator.ContainerFromIndex(i) as TreeGridItem);
    }

    private static void RefreshItemRecursive(TreeGridItem? item)
    {
        if (item is null) return;
        item.RefreshFrozenCells();
        for (var i = 0; i < item.Items.Count; i++)
            RefreshItemRecursive(item.ItemContainerGenerator.ContainerFromIndex(i) as TreeGridItem);
    }

    private static void OnHeadersPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TreeGrid g) return;
        if (e.OldValue is ObservableCollection<TreeGridHeader> oldC)
            oldC.CollectionChanged -= g.OnHeadersCollectionChanged;
        if (e.NewValue is ObservableCollection<TreeGridHeader> newC)
            newC.CollectionChanged += g.OnHeadersCollectionChanged;
        g.RefreshFrozenLayout();
    }

    private void OnHeadersCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e) =>
        RefreshFrozenLayout();
}
