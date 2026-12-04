using System.Collections;
using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;

namespace FlyScreen.Ui.Controls;

/// <summary>
/// 数据表格：主题样式 + 左右固定列（左走原生 FrozenColumnCount；右为固定条带）。
/// 分页：客户端切片；模板内 PART_PaginationBar（与 ListView 一致）。
/// </summary>
[TemplatePart(Name = "PART_RightFrozenHost", Type = typeof(FrameworkElement))]
[TemplatePart(Name = "PART_PaginationBar", Type = typeof(PaginationBar))]
[StyleTypedProperty(Property = nameof(CheckBoxColumnElementStyle), StyleTargetType = typeof(System.Windows.Controls.CheckBox))]
[StyleTypedProperty(Property = nameof(CheckBoxColumnEditingElementStyle), StyleTargetType = typeof(System.Windows.Controls.CheckBox))]
[StyleTypedProperty(Property = nameof(ComboBoxColumnElementStyle), StyleTargetType = typeof(System.Windows.Controls.ComboBox))]
[StyleTypedProperty(Property = nameof(ComboBoxColumnEditingElementStyle), StyleTargetType = typeof(System.Windows.Controls.ComboBox))]
[StyleTypedProperty(Property = nameof(TextColumnElementStyle), StyleTargetType = typeof(System.Windows.Controls.TextBlock))]
[StyleTypedProperty(Property = nameof(TextColumnEditingElementStyle), StyleTargetType = typeof(System.Windows.Controls.TextBox))]
public class DataGrid : System.Windows.Controls.DataGrid
{
    private System.Windows.Controls.DataGrid? _rightGrid;
    private ScrollViewer? _mainScroll;
    private ScrollViewer? _rightScroll;
    private bool _syncingVertical;
    private readonly ListPagingHost _paging;

    static DataGrid()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(DataGrid),
            new FrameworkPropertyMetadata(typeof(DataGrid)));
    }

    public static readonly DependencyProperty LeftFrozenColumnCountProperty =
        DependencyProperty.Register(nameof(LeftFrozenColumnCount), typeof(int), typeof(DataGrid),
            new FrameworkPropertyMetadata(0, OnLeftFrozenChanged));

    public static readonly DependencyProperty RightFrozenColumnCountProperty =
        DependencyProperty.Register(nameof(RightFrozenColumnCount), typeof(int), typeof(DataGrid),
            new FrameworkPropertyMetadata(0, OnRightFrozenChanged));

    public static readonly DependencyProperty CheckBoxColumnElementStyleProperty =
        DependencyProperty.Register(nameof(CheckBoxColumnElementStyle), typeof(Style), typeof(DataGrid));

    public static readonly DependencyProperty CheckBoxColumnEditingElementStyleProperty =
        DependencyProperty.Register(nameof(CheckBoxColumnEditingElementStyle), typeof(Style), typeof(DataGrid));

    public static readonly DependencyProperty ComboBoxColumnElementStyleProperty =
        DependencyProperty.Register(nameof(ComboBoxColumnElementStyle), typeof(Style), typeof(DataGrid));

    public static readonly DependencyProperty ComboBoxColumnEditingElementStyleProperty =
        DependencyProperty.Register(nameof(ComboBoxColumnEditingElementStyle), typeof(Style), typeof(DataGrid));

    public static readonly DependencyProperty TextColumnElementStyleProperty =
        DependencyProperty.Register(nameof(TextColumnElementStyle), typeof(Style), typeof(DataGrid));

    public static readonly DependencyProperty TextColumnEditingElementStyleProperty =
        DependencyProperty.Register(nameof(TextColumnEditingElementStyle), typeof(Style), typeof(DataGrid));

    public static readonly DependencyProperty IsPagingEnabledProperty =
        DependencyProperty.Register(nameof(IsPagingEnabled), typeof(bool), typeof(DataGrid),
            new FrameworkPropertyMetadata(false, OnPagingChanged));

    public static readonly DependencyProperty PageSizeProperty =
        DependencyProperty.Register(nameof(PageSize), typeof(int), typeof(DataGrid),
            new FrameworkPropertyMetadata(10, OnPagingChanged));

    public static readonly DependencyProperty PageIndexProperty =
        DependencyProperty.Register(nameof(PageIndex), typeof(int), typeof(DataGrid),
            new FrameworkPropertyMetadata(1, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnPagingChanged));

    public static readonly DependencyProperty PageCountProperty =
        DependencyProperty.Register(nameof(PageCount), typeof(int), typeof(DataGrid),
            new FrameworkPropertyMetadata(1));

    public static readonly DependencyProperty TotalCountProperty =
        DependencyProperty.Register(nameof(TotalCount), typeof(int), typeof(DataGrid),
            new FrameworkPropertyMetadata(0));

    /// <summary>可选外挂分页条；未设置时使用模板 PART_PaginationBar。</summary>
    public static readonly DependencyProperty PaginationBarProperty =
        DependencyProperty.Register(nameof(PaginationBar), typeof(PaginationBar), typeof(DataGrid),
            new FrameworkPropertyMetadata(null, OnPaginationBarChanged));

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

    public Style? CheckBoxColumnElementStyle
    {
        get => (Style?)GetValue(CheckBoxColumnElementStyleProperty);
        set => SetValue(CheckBoxColumnElementStyleProperty, value);
    }

    public Style? CheckBoxColumnEditingElementStyle
    {
        get => (Style?)GetValue(CheckBoxColumnEditingElementStyleProperty);
        set => SetValue(CheckBoxColumnEditingElementStyleProperty, value);
    }

    public Style? ComboBoxColumnElementStyle
    {
        get => (Style?)GetValue(ComboBoxColumnElementStyleProperty);
        set => SetValue(ComboBoxColumnElementStyleProperty, value);
    }

    public Style? ComboBoxColumnEditingElementStyle
    {
        get => (Style?)GetValue(ComboBoxColumnEditingElementStyleProperty);
        set => SetValue(ComboBoxColumnEditingElementStyleProperty, value);
    }

    public Style? TextColumnElementStyle
    {
        get => (Style?)GetValue(TextColumnElementStyleProperty);
        set => SetValue(TextColumnElementStyleProperty, value);
    }

    public Style? TextColumnEditingElementStyle
    {
        get => (Style?)GetValue(TextColumnEditingElementStyleProperty);
        set => SetValue(TextColumnEditingElementStyleProperty, value);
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

    public PaginationBar? PaginationBar
    {
        get => (PaginationBar?)GetValue(PaginationBarProperty);
        set => SetValue(PaginationBarProperty, value);
    }

    public DataGrid()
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
    }

    protected override void OnInitialized(EventArgs e)
    {
        Columns.CollectionChanged += OnColumnsChanged;
        RefreshColumnPresentation();
        ApplyLeftFrozen();
        base.OnInitialized(e);
    }

    protected override void OnItemsSourceChanged(IEnumerable oldValue, IEnumerable newValue)
    {
        base.OnItemsSourceChanged(oldValue, newValue);
        _paging.OnExternalItemsSourceChanged(newValue);
        // Auto 对齐依赖行类型（数值靠右），数据源就绪后再刷一次
        Dispatcher.BeginInvoke(RefreshColumnPresentation, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private static void OnPagingChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is DataGrid g)
            g._paging.Refresh();
    }

    private static void OnPaginationBarChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not DataGrid g) return;
        g.WirePager();
        g._paging.Refresh();
    }

    private void WirePager()
    {
        var pager = PaginationBar ?? GetTemplateChild("PART_PaginationBar") as PaginationBar;
        _paging.AttachPager(pager);
    }

    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property == GridLinesVisibilityProperty && _rightGrid is not null)
            _rightGrid.GridLinesVisibility = GridLinesVisibility;
    }

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        WirePager();
        _paging.Refresh();
        Dispatcher.BeginInvoke(ApplyRightFrozenLayout, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseLeftButtonDown(e);
        if (RowDetailsVisibilityMode != DataGridRowDetailsVisibilityMode.Collapsed)
            return;

        DependencyObject? src = e.OriginalSource as DependencyObject;
        while (src is not null)
        {
            if (src is DataGridRowHeader)
            {
                var row = ItemsControl.ContainerFromElement(this, src) as DataGridRow
                          ?? FindVisualParent<DataGridRow>(src);
                if (row is not null)
                {
                    row.DetailsVisibility = row.DetailsVisibility == Visibility.Visible
                        ? Visibility.Collapsed
                        : Visibility.Visible;
                    e.Handled = true;
                }

                return;
            }

            if (src is DataGridCell or DataGridColumnHeader)
                return;
            src = VisualTreeHelper.GetParent(src);
        }
    }

    private static T? FindVisualParent<T>(DependencyObject? child) where T : DependencyObject
    {
        while (child is not null)
        {
            if (child is T match) return match;
            child = VisualTreeHelper.GetParent(child);
        }

        return null;
    }

    private static void OnLeftFrozenChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is DataGrid g)
            g.ApplyLeftFrozen();
    }

    private static void OnRightFrozenChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is DataGrid g)
            g.ApplyRightFrozenLayout();
    }

    private void ApplyLeftFrozen()
    {
        var split = FrozenColumns.Split(Columns.Count, LeftFrozenColumnCount, RightFrozenColumnCount);
        FrozenColumnCount = split.LeftCount;
    }

    private void ApplyRightFrozenLayout()
    {
        ApplyLeftFrozen();
        RestoreAllColumnVisibility();

        var split = FrozenColumns.Split(Columns.Count, LeftFrozenColumnCount, RightFrozenColumnCount);
        if (split.RightCount <= 0)
        {
            DetachRightGrid();
            return;
        }

        // 主表隐藏右固定列（由右侧条带显示）；横滚仍是 DataGrid 自带底栏条
        for (var i = split.RightStart; i < split.RightStart + split.RightCount && i < Columns.Count; i++)
            Columns[i].Visibility = Visibility.Collapsed;

        EnsureRightGrid(split);
    }

    private void RestoreAllColumnVisibility()
    {
        foreach (var c in Columns)
            c.Visibility = Visibility.Visible;
    }

    private void EnsureRightGrid(FrozenColumnSplit split)
    {
        if (_rightGrid is null)
        {
            _rightGrid = new System.Windows.Controls.DataGrid
            {
                AutoGenerateColumns = false,
                CanUserAddRows = false,
                HeadersVisibility = DataGridHeadersVisibility.Column,
                SelectionUnit = DataGridSelectionUnit.FullRow,
                IsReadOnly = true,
                RowHeight = RowHeight,
                ColumnHeaderHeight = ColumnHeaderHeight,
                BorderThickness = new Thickness(1, 0, 0, 0),
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
                GridLinesVisibility = GridLinesVisibility,
                Background = Background,
                Foreground = Foreground,
                RowBackground = RowBackground,
                AlternatingRowBackground = AlternatingRowBackground,
                ColumnHeaderStyle = ColumnHeaderStyle,
                CellStyle = CellStyle,
                RowStyle = RowStyle
            };
            _rightGrid.SetBinding(ItemsSourceProperty, new Binding(nameof(ItemsSource)) { Source = this });
        }

        _rightGrid.GridLinesVisibility = GridLinesVisibility;
        _rightGrid.Columns.Clear();
        for (var i = split.RightStart; i < split.RightStart + split.RightCount && i < Columns.Count; i++)
        {
            var src = Columns[i];
            var clone = CloneColumn(src);
            DataGridColumnAssist.SetHeaderAlignment(clone, DataGridColumnAssist.GetHeaderAlignment(src));
            DataGridColumnAssist.SetContentAlignment(clone, DataGridColumnAssist.GetContentAlignment(src));
            _rightGrid.Columns.Add(clone);
        }

        AttachRightGridToVisualTree();
        HookVerticalSync();
        if (_rightGrid is not null)
            DataGridColumnAssist.ApplyAll(_rightGrid);
    }

    private static DataGridColumn CloneColumn(DataGridColumn src)
    {
        Binding? CloneBinding(BindingBase? bb) =>
            bb is Binding b && b.Path is not null ? new Binding(b.Path.Path) : null;

        return src switch
        {
            DataGridCheckBoxColumn check => new DataGridCheckBoxColumn
            {
                Header = check.Header,
                Binding = CloneBinding(check.Binding),
                Width = check.Width,
                IsReadOnly = true
            },
            DataGridComboBoxColumn combo => new DataGridTextColumn
            {
                Header = combo.Header,
                Binding = CloneBinding(combo.SelectedItemBinding ?? combo.SelectedValueBinding),
                Width = combo.Width,
                IsReadOnly = true
            },
            DataGridBoundColumn bound => new DataGridTextColumn
            {
                Header = bound.Header,
                Binding = CloneBinding(bound.Binding),
                Width = bound.Width,
                IsReadOnly = true
            },
            _ => new DataGridTextColumn
            {
                Header = src.Header,
                Width = src.Width,
                IsReadOnly = true
            }
        };
    }

    private Grid? _rightWrap;
    private double _savedWidth = double.NaN;
    private double _savedHeight = double.NaN;

    private void AttachRightGridToVisualTree()
    {
        if (_rightGrid is null) return;

        if (_rightWrap is not null)
        {
            if (!_rightWrap.Children.Contains(_rightGrid))
            {
                Grid.SetColumn(_rightGrid, 1);
                _rightWrap.Children.Add(_rightGrid);
            }

            return;
        }

        _rightWrap = new Grid
        {
            Name = "PART_DataGridFrozenWrap",
            HorizontalAlignment = HorizontalAlignment,
            VerticalAlignment = VerticalAlignment
        };
        _rightWrap.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _rightWrap.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        // 外层包一层固定宽高，避免主表 Width + 右条带把预览区撑出「外层」横条
        _savedWidth = Width;
        _savedHeight = Height;
        if (!double.IsNaN(_savedWidth))
        {
            _rightWrap.Width = _savedWidth;
            Width = double.NaN;
        }

        if (!double.IsNaN(_savedHeight))
        {
            _rightWrap.Height = _savedHeight;
            Height = double.NaN;
        }

        HorizontalAlignment = HorizontalAlignment.Stretch;
        VerticalAlignment = VerticalAlignment.Stretch;
        Grid.SetColumn(this, 0);
        Grid.SetColumn(_rightGrid, 1);

        if (!TryReplaceInParent(_rightWrap, moveSelfIntoWrap: true))
        {
            // 尚无父级时延后
            Dispatcher.BeginInvoke(() =>
            {
                if (_rightWrap is null || _rightGrid is null) return;
                if (_rightWrap.Parent is not null) return;
                TryReplaceInParent(_rightWrap, moveSelfIntoWrap: true);
            }, System.Windows.Threading.DispatcherPriority.Loaded);
        }
    }

    private bool TryReplaceInParent(Grid wrap, bool moveSelfIntoWrap)
    {
        if (_rightGrid is null) return false;

        switch (Parent)
        {
            case Panel panel:
            {
                var index = panel.Children.IndexOf(this);
                if (index < 0) return false;
                panel.Children.Remove(this);
                if (moveSelfIntoWrap)
                {
                    wrap.Children.Clear();
                    wrap.Children.Add(this);
                    wrap.Children.Add(_rightGrid);
                }

                panel.Children.Insert(index, wrap);
                return true;
            }
            case ContentPresenter cp:
                if (moveSelfIntoWrap)
                {
                    wrap.Children.Clear();
                    wrap.Children.Add(this);
                    wrap.Children.Add(_rightGrid);
                }

                cp.Content = wrap;
                return true;
            case Decorator decorator when ReferenceEquals(decorator.Child, this):
                if (moveSelfIntoWrap)
                {
                    wrap.Children.Clear();
                    wrap.Children.Add(this);
                    wrap.Children.Add(_rightGrid);
                }

                decorator.Child = wrap;
                return true;
            default:
                return false;
        }
    }

    private void DetachRightGrid()
    {
        if (_rightWrap is null)
        {
            UnhookVerticalSync();
            return;
        }

        if (_rightGrid is not null && _rightWrap.Children.Contains(_rightGrid))
            _rightWrap.Children.Remove(_rightGrid);

        if (_rightWrap.Children.Contains(this))
            _rightWrap.Children.Remove(this);

        if (!double.IsNaN(_savedWidth))
            Width = _savedWidth;
        if (!double.IsNaN(_savedHeight))
            Height = _savedHeight;
        _savedWidth = double.NaN;
        _savedHeight = double.NaN;

        switch (_rightWrap.Parent)
        {
            case Panel panel:
            {
                var index = panel.Children.IndexOf(_rightWrap);
                if (index >= 0)
                {
                    panel.Children.RemoveAt(index);
                    panel.Children.Insert(index, this);
                }

                break;
            }
            case ContentPresenter cp when ReferenceEquals(cp.Content, _rightWrap):
                cp.Content = this;
                break;
            case Decorator decorator when ReferenceEquals(decorator.Child, _rightWrap):
                decorator.Child = this;
                break;
        }

        _rightWrap = null;
        UnhookVerticalSync();
    }

    private void HookVerticalSync()
    {
        UnhookVerticalSync();
        _mainScroll = FindScrollViewer(this);
        _rightScroll = _rightGrid is null ? null : FindScrollViewer(_rightGrid);
        if (_mainScroll is not null)
            _mainScroll.ScrollChanged += OnMainScrollChanged;
        if (_rightScroll is not null)
            _rightScroll.ScrollChanged += OnRightScrollChanged;
    }

    private void UnhookVerticalSync()
    {
        if (_mainScroll is not null)
            _mainScroll.ScrollChanged -= OnMainScrollChanged;
        if (_rightScroll is not null)
            _rightScroll.ScrollChanged -= OnRightScrollChanged;
        _mainScroll = null;
        _rightScroll = null;
    }

    private void OnMainScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (_syncingVertical || _rightScroll is null || e.VerticalChange == 0) return;
        _syncingVertical = true;
        _rightScroll.ScrollToVerticalOffset(_mainScroll!.VerticalOffset);
        _syncingVertical = false;
    }

    private void OnRightScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (_syncingVertical || _mainScroll is null || e.VerticalChange == 0) return;
        _syncingVertical = true;
        _mainScroll.ScrollToVerticalOffset(_rightScroll!.VerticalOffset);
        _syncingVertical = false;
    }

    private static ScrollViewer? FindScrollViewer(DependencyObject root)
    {
        if (root is ScrollViewer sv) return sv;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            var found = FindScrollViewer(child);
            if (found is not null) return found;
        }

        return null;
    }

    private void OnColumnsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        RefreshColumnPresentation();
        ApplyLeftFrozen();
        ApplyRightFrozenLayout();
    }

    private void RefreshColumnPresentation() =>
        DataGridColumnAssist.ApplyAll(this);
}
