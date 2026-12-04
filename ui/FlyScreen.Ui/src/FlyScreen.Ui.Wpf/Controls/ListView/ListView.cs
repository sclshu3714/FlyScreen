using System.Collections;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;

namespace FlyScreen.Ui.Controls;

/// <summary>
/// 列表视图。Default 对标 HandyControl 卡片列表；GridView 为多列表头/格线/左右固定列。
/// 色板使用 FlyScreen.Ui 主题资源。
/// </summary>
[TemplatePart(Name = "PART_FrozenHeader", Type = typeof(FrozenColumnsHost))]
[TemplatePart(Name = "PART_FrozenHorizontalScrollBar", Type = typeof(ScrollBar))]
public class ListView : System.Windows.Controls.ListView
{
    private DependencyPropertyDescriptor? _viewDescriptor;
    private FrozenColumnsHost? _frozenHeader;
    private ScrollBar? _frozenHBar;
    private readonly ListPagingHost _paging;

    static ListView()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(ListView),
            new FrameworkPropertyMetadata(typeof(ListView)));
    }

    public static readonly DependencyProperty ViewStateProperty =
        DependencyProperty.Register(nameof(ViewState), typeof(ListViewViewState), typeof(ListView),
            new FrameworkPropertyMetadata(ListViewViewState.Default));

    public static readonly DependencyProperty CornerRadiusProperty =
        DependencyProperty.Register(nameof(CornerRadius), typeof(CornerRadius), typeof(ListView),
            new FrameworkPropertyMetadata(new CornerRadius(4)));

    public static readonly DependencyProperty LeftFrozenColumnCountProperty =
        DependencyProperty.Register(nameof(LeftFrozenColumnCount), typeof(int), typeof(ListView),
            new FrameworkPropertyMetadata(0, OnFreezeChanged));

    public static readonly DependencyProperty RightFrozenColumnCountProperty =
        DependencyProperty.Register(nameof(RightFrozenColumnCount), typeof(int), typeof(ListView),
            new FrameworkPropertyMetadata(0, OnFreezeChanged));

    public static readonly DependencyProperty HorizontalOffsetProperty =
        DependencyProperty.Register(nameof(HorizontalOffset), typeof(double), typeof(ListView),
            new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));

    public static readonly DependencyProperty UseFrozenColumnsProperty =
        DependencyProperty.Register(nameof(UseFrozenColumns), typeof(bool), typeof(ListView),
            new FrameworkPropertyMetadata(false));

    public static readonly DependencyProperty GridLinesVisibilityProperty =
        DependencyProperty.Register(nameof(GridLinesVisibility), typeof(GridLinesVisibility), typeof(ListView),
            new FrameworkPropertyMetadata(GridLinesVisibility.Horizontal, OnGridLinesChanged));

    public static readonly DependencyProperty IsPagingEnabledProperty =
        DependencyProperty.Register(nameof(IsPagingEnabled), typeof(bool), typeof(ListView),
            new FrameworkPropertyMetadata(false, OnPagingChanged));

    public static readonly DependencyProperty PageSizeProperty =
        DependencyProperty.Register(nameof(PageSize), typeof(int), typeof(ListView),
            new FrameworkPropertyMetadata(10, OnPagingChanged));

    public static readonly DependencyProperty PageIndexProperty =
        DependencyProperty.Register(nameof(PageIndex), typeof(int), typeof(ListView),
            new FrameworkPropertyMetadata(1, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnPagingChanged));

    public static readonly DependencyProperty PageCountProperty =
        DependencyProperty.Register(nameof(PageCount), typeof(int), typeof(ListView),
            new FrameworkPropertyMetadata(1));

    public static readonly DependencyProperty TotalCountProperty =
        DependencyProperty.Register(nameof(TotalCount), typeof(int), typeof(ListView),
            new FrameworkPropertyMetadata(0));

    public ListViewViewState ViewState
    {
        get => (ListViewViewState)GetValue(ViewStateProperty);
        set => SetValue(ViewStateProperty, value);
    }

    public CornerRadius CornerRadius
    {
        get => (CornerRadius)GetValue(CornerRadiusProperty);
        set => SetValue(CornerRadiusProperty, value);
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

    /// <summary>是否启用固定列布局（左或右计数 &gt; 0 且为 GridView）。</summary>
    public bool UseFrozenColumns
    {
        get => (bool)GetValue(UseFrozenColumnsProperty);
        private set => SetValue(UseFrozenColumnsProperty, value);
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

    public ListView()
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
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    public FrozenColumnSplit GetSplit()
    {
        var count = (View as System.Windows.Controls.GridView)?.Columns.Count ?? 0;
        return FrozenColumns.Split(count, LeftFrozenColumnCount, RightFrozenColumnCount);
    }

    protected override DependencyObject GetContainerForItemOverride() => new ListViewItem();

    protected override bool IsItemItsOwnContainerOverride(object item) => item is ListViewItem;

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        if (_frozenHeader is not null)
            _frozenHeader.ScrollMetricsChanged -= OnFrozenScrollMetricsChanged;

        _frozenHeader = GetTemplateChild("PART_FrozenHeader") as FrozenColumnsHost;
        if (_frozenHeader is not null)
        {
            _frozenHeader.SetBinding(FrozenColumnsHost.HorizontalOffsetProperty, new Binding(nameof(HorizontalOffset))
            {
                Source = this,
                Mode = BindingMode.TwoWay
            });
            _frozenHeader.ScrollMetricsChanged += OnFrozenScrollMetricsChanged;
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
        UpdateViewState();
        RefreshFrozenHeader();
        UpdateUseFrozenColumns();
        _paging.Refresh();
    }

    protected override void OnItemsSourceChanged(IEnumerable oldValue, IEnumerable newValue)
    {
        base.OnItemsSourceChanged(oldValue, newValue);
        _paging.OnExternalItemsSourceChanged(newValue);
    }

    private static void OnPagingChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is ListView lv)
            lv._paging.Refresh();
    }

    internal void RefreshFrozenHeader()
    {
        if (_frozenHeader is null) return;
        if (View is not System.Windows.Controls.GridView gv)
        {
            _frozenHeader.LeftContent = _frozenHeader.MiddleContent = _frozenHeader.RightContent = null;
            _frozenHeader.ExtentWidth = 0;
            SyncFrozenHorizontalScrollBar();
            return;
        }

        var cols = gv.Columns;
        var split = FrozenColumns.Split(cols.Count, LeftFrozenColumnCount, RightFrozenColumnCount);
        var lines = GridLinesVisibility;
        _frozenHeader.LeftContent = split.LeftCount > 0
            ? FrozenColumnCells.BuildGridViewHeaderStrip(cols, 0, split.LeftCount, lines)
            : null;
        _frozenHeader.MiddleContent = split.MiddleCount > 0
            ? FrozenColumnCells.BuildGridViewHeaderStrip(cols, split.MiddleStart, split.MiddleCount, lines)
            : null;
        _frozenHeader.RightContent = split.RightCount > 0
            ? FrozenColumnCells.BuildGridViewHeaderStrip(cols, split.RightStart, split.RightCount, lines)
            : null;
        _frozenHeader.ExtentWidth = FrozenColumnCells.SumWidths(cols, split.MiddleStart, split.MiddleCount,
            c => FrozenColumnCells.ResolveWidth((System.Windows.Controls.GridViewColumn)c));
        _frozenHeader.ShowHorizontalScrollBar = false;
        _frozenHeader.ApplySectionDividers(
            FrozenColumnCells.ShowsVertical(lines),
            split.LeftCount > 0,
            split.MiddleCount > 0,
            split.RightCount > 0);
        SyncFrozenHorizontalScrollBar();
    }

    private void OnFrozenScrollMetricsChanged(object? sender, EventArgs e) => SyncFrozenHorizontalScrollBar();

    private void SyncFrozenHorizontalScrollBar()
    {
        if (_frozenHBar is null || _frozenHeader is null)
            return;

        var scrollable = _frozenHeader.ScrollableWidth;
        _frozenHBar.Minimum = 0;
        _frozenHBar.Maximum = scrollable;
        _frozenHBar.ViewportSize = Math.Max(1, _frozenHeader.ViewportWidth);
        _frozenHBar.Visibility = scrollable > 0.5 ? Visibility.Visible : Visibility.Collapsed;
        if (HorizontalOffset > scrollable)
            SetCurrentValue(HorizontalOffsetProperty, scrollable);
    }

    private void UpdateUseFrozenColumns()
    {
        UseFrozenColumns = View is System.Windows.Controls.GridView
                           && (LeftFrozenColumnCount > 0 || RightFrozenColumnCount > 0);
    }

    private static void OnFreezeChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not ListView lv) return;
        lv.UpdateUseFrozenColumns();
        lv.RefreshFrozenHeader();
        if (lv.View is GridView flyGv)
        {
            flyGv.LeftFrozenColumnCount = lv.LeftFrozenColumnCount;
            flyGv.RightFrozenColumnCount = lv.RightFrozenColumnCount;
        }

        lv.RefreshFrozenRows();
    }

    private static void OnGridLinesChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not ListView lv) return;
        lv.RefreshFrozenHeader();
        lv.RefreshFrozenRows();
    }

    private void RefreshFrozenRows()
    {
        for (var i = 0; i < Items.Count; i++)
        {
            if (ItemContainerGenerator.ContainerFromIndex(i) is ListViewItem row)
                row.RefreshFrozenCells();
        }
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnLoaded;
        _viewDescriptor = DependencyPropertyDescriptor.FromProperty(
            System.Windows.Controls.ListView.ViewProperty,
            typeof(System.Windows.Controls.ListView));
        _viewDescriptor?.AddValueChanged(this, OnViewPropertyChanged);
        UpdateViewState();
        UpdateUseFrozenColumns();
        RefreshFrozenHeader();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        Unloaded -= OnUnloaded;
        _viewDescriptor?.RemoveValueChanged(this, OnViewPropertyChanged);
        _viewDescriptor = null;
    }

    private void OnViewPropertyChanged(object? sender, EventArgs e)
    {
        UpdateViewState();
        UpdateUseFrozenColumns();
        RefreshFrozenHeader();
    }

    private void UpdateViewState()
    {
        var state = View is System.Windows.Controls.GridView
            ? ListViewViewState.GridView
            : ListViewViewState.Default;
        SetCurrentValue(ViewStateProperty, state);
    }
}
