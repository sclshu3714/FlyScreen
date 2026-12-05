using System.Collections;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;

namespace FlyScreen.Ui.Controls;

/// <summary>
/// 页签控件：向日葵式 Tab 条；可关闭 / 新增 / 拖拽重排；
/// 可选 Icon；过宽时右侧「更多」浮层，选中溢出项会移到最左。
/// </summary>
[TemplatePart(Name = "PART_AddButton", Type = typeof(System.Windows.Controls.Button))]
[TemplatePart(Name = "PART_MoreButton", Type = typeof(System.Windows.Controls.Button))]
[TemplatePart(Name = "PART_TabStripHost", Type = typeof(FrameworkElement))]
public class TabView : System.Windows.Controls.TabControl
{
    private readonly HashSet<TabViewItem> _containers = new();
    private readonly List<TabViewItem> _overflowItems = new();
    private System.Windows.Controls.Button? _addButton;
    private System.Windows.Controls.Button? _moreButton;
    private FrameworkElement? _tabStripHost;
    private bool _isUpdating;
    private bool _isUpdatingOverflow;
    private bool _overflowScheduled;
    private TabViewItem? _dragItem;
    private Point _dragStart;

    static TabView()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(TabView),
            new FrameworkPropertyMetadata(typeof(TabView)));
    }

    public static readonly DependencyProperty CanAddTabsProperty =
        DependencyProperty.Register(nameof(CanAddTabs), typeof(bool), typeof(TabView),
            new PropertyMetadata(true));

    public static readonly DependencyProperty CanReorderTabsProperty =
        DependencyProperty.Register(nameof(CanReorderTabs), typeof(bool), typeof(TabView),
            new PropertyMetadata(true));

    public static readonly DependencyProperty CloseButtonOverlayModeProperty =
        DependencyProperty.Register(nameof(CloseButtonOverlayMode), typeof(TabViewCloseButtonOverlayMode), typeof(TabView),
            new PropertyMetadata(TabViewCloseButtonOverlayMode.Auto, OnCloseChromeChanged));

    public static readonly DependencyProperty CloseButtonPositionProperty =
        DependencyProperty.Register(nameof(CloseButtonPosition), typeof(TabViewCloseButtonPosition), typeof(TabView),
            new PropertyMetadata(TabViewCloseButtonPosition.Right, OnCloseChromeChanged));

    public bool CanAddTabs
    {
        get => (bool)GetValue(CanAddTabsProperty);
        set => SetValue(CanAddTabsProperty, value);
    }

    public bool CanReorderTabs
    {
        get => (bool)GetValue(CanReorderTabsProperty);
        set => SetValue(CanReorderTabsProperty, value);
    }

    public TabViewCloseButtonOverlayMode CloseButtonOverlayMode
    {
        get => (TabViewCloseButtonOverlayMode)GetValue(CloseButtonOverlayModeProperty);
        set => SetValue(CloseButtonOverlayModeProperty, value);
    }

    public TabViewCloseButtonPosition CloseButtonPosition
    {
        get => (TabViewCloseButtonPosition)GetValue(CloseButtonPositionProperty);
        set => SetValue(CloseButtonPositionProperty, value);
    }

    private static void OnCloseChromeChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TabView view) return;
        foreach (var container in view._containers)
            container.UpdateCloseChrome();
    }

    public event EventHandler<TabViewItemClosingEventArgs>? TabClosing;
    public event EventHandler<TabViewItemAddingEventArgs>? TabAdding;

    public TabView()
    {
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        SizeChanged += (_, _) => ScheduleOverflowUpdate();
        SelectionChanged += (_, _) => ScheduleOverflowUpdate();
        PreviewMouseLeftButtonDown += OnPreviewMouseLeftButtonDown;
        PreviewMouseMove += OnPreviewMouseMove;
        PreviewMouseLeftButtonUp += OnPreviewMouseLeftButtonUp;
    }

    protected override DependencyObject GetContainerForItemOverride() => new TabViewItem();

    protected override bool IsItemItsOwnContainerOverride(object item) => item is TabItem;

    protected override void PrepareContainerForItemOverride(DependencyObject element, object item)
    {
        base.PrepareContainerForItemOverride(element, item);
        if (element is TabViewItem container)
        {
            _containers.Add(container);
            AttachContainer(container);
            ScheduleOverflowUpdate();
        }
    }

    protected override void ClearContainerForItemOverride(DependencyObject element, object item)
    {
        if (element is TabViewItem container)
        {
            container.CloseRequested -= OnTabCloseRequested;
            _containers.Remove(container);
            ScheduleOverflowUpdate();
        }

        base.ClearContainerForItemOverride(element, item);
    }

    public override void OnApplyTemplate()
    {
        DetachAddButton();
        DetachMoreButton();
        if (_tabStripHost is not null)
            _tabStripHost.SizeChanged -= OnTabStripHostSizeChanged;

        base.OnApplyTemplate();
        _addButton = GetTemplateChild("PART_AddButton") as System.Windows.Controls.Button;
        _moreButton = GetTemplateChild("PART_MoreButton") as System.Windows.Controls.Button;
        _tabStripHost = GetTemplateChild("PART_TabStripHost") as FrameworkElement;
        AttachAddButton();
        AttachMoreButton();
        if (_tabStripHost is not null)
            _tabStripHost.SizeChanged += OnTabStripHostSizeChanged;
        ScheduleOverflowUpdate();
    }

    public void AddTab(object? content = null, string? header = null, object? icon = null)
    {
        if (_isUpdating || !CanAddTabs)
            return;

        _isUpdating = true;
        try
        {
            var args = new TabViewItemAddingEventArgs();
            TabAdding?.Invoke(this, args);
            if (args.Cancel)
                return;

            // 放不下则插到最左（保证可见）；能完整放下则追加到末尾
            var insertAtFront = WouldOverflowWithExtraTab();

            if (ItemsSource is IList sourceList)
            {
                var model = args.Item ?? args.TabItem;
                if (model is null)
                    return;
                if (insertAtFront)
                    sourceList.Insert(0, model);
                else
                    sourceList.Add(model);
                SelectedItem = model;
                return;
            }

            var tab = args.TabItem ?? (args.Item as TabViewItem) ?? new TabViewItem();
            if (content is not null)
                tab.Content = content;
            if (header is not null)
                tab.Header = header;
            else if (tab.Header is null)
                tab.Header = $"Tab {Items.Count + 1}";
            if (icon is not null)
                tab.Icon = icon;

            if (insertAtFront)
                Items.Insert(0, tab);
            else
                Items.Add(tab);
            SelectedItem = tab;
        }
        finally
        {
            _isUpdating = false;
            ScheduleOverflowUpdate();
        }
    }

    /// <summary>估算再加一个页签后是否需要「更多」溢出。</summary>
    private bool WouldOverflowWithExtraTab()
    {
        if (_tabStripHost is null || !IsLoaded)
            return _overflowItems.Count > 0;

        var containers = GetContainersInOrder();
        double total = EstimateNewTabWidth();
        foreach (var c in containers)
        {
            SetTabVisible(c, true);
            total += MeasureTabWidth(c);
        }

        var moreWidth = EstimateMoreButtonWidth();
        var stripWidth = _tabStripHost.ActualWidth;
        if (stripWidth <= 1)
            return _overflowItems.Count > 0;

        var moreShown = _moreButton?.Visibility == Visibility.Visible;
        var availableWithoutMore = moreShown ? stripWidth + moreWidth : stripWidth;
        return total > availableWithoutMore + 0.5;
    }

    private static double EstimateNewTabWidth() => 140;

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        AttachAddButton();
        AttachMoreButton();
        foreach (var c in _containers)
            AttachContainer(c);
        ScheduleOverflowUpdate();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        DetachAddButton();
        DetachMoreButton();
        foreach (var c in _containers)
            c.CloseRequested -= OnTabCloseRequested;
    }

    private void OnTabStripHostSizeChanged(object sender, SizeChangedEventArgs e) => ScheduleOverflowUpdate();

    private void AttachAddButton()
    {
        if (_addButton is null) return;
        _addButton.Click -= OnAddButtonClick;
        _addButton.Click += OnAddButtonClick;
    }

    private void DetachAddButton()
    {
        if (_addButton is null) return;
        _addButton.Click -= OnAddButtonClick;
    }

    private void AttachMoreButton()
    {
        if (_moreButton is null) return;
        _moreButton.Click -= OnMoreButtonClick;
        _moreButton.Click += OnMoreButtonClick;
    }

    private void DetachMoreButton()
    {
        if (_moreButton is null) return;
        _moreButton.Click -= OnMoreButtonClick;
    }

    private void AttachContainer(TabViewItem container)
    {
        container.CloseRequested -= OnTabCloseRequested;
        container.CloseRequested += OnTabCloseRequested;
    }

    private void OnAddButtonClick(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        AddTab();
    }

    private void OnMoreButtonClick(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (_moreButton is null || _overflowItems.Count == 0)
            return;

        var menu = new ContextMenu
        {
            PlacementTarget = _moreButton,
            Placement = PlacementMode.Bottom
        };

        foreach (var item in _overflowItems.ToList())
        {
            var headerText = item.Header?.ToString() ?? "页签";
            var menuItem = new System.Windows.Controls.MenuItem
            {
                Header = headerText,
                Tag = item
            };
            if (item.Icon is not null)
                menuItem.Icon = item.Icon is UIElement ui
                    ? CloneIconVisual(item.Icon)
                    : item.Icon;
            menuItem.Click += OnOverflowMenuItemClick;
            menu.Items.Add(menuItem);
        }

        _moreButton.ContextMenu = menu;
        menu.IsOpen = true;
    }

    private void OnOverflowMenuItemClick(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.MenuItem { Tag: TabViewItem item })
            return;

        // 溢出项：激活并移到最左
        MoveContainerToFront(item);
        SelectContainer(item);
        ScheduleOverflowUpdate();
    }

    private static object? CloneIconVisual(object icon)
    {
        // ContextMenu 不能复用已在可视树中的 UIElement
        if (icon is SymbolIcon symbolIcon)
        {
            return new SymbolIcon(symbolIcon.Symbol)
            {
                FontSize = symbolIcon.FontSize,
                Filled = symbolIcon.Filled,
                Width = symbolIcon.Width,
                Height = symbolIcon.Height,
                Foreground = symbolIcon.Foreground
            };
        }

        return icon is UIElement ? null : icon;
    }

    private void OnTabCloseRequested(object sender, RoutedEventArgs e)
    {
        if (sender is not TabViewItem item)
            return;

        var args = new TabViewItemClosingEventArgs(item);
        TabClosing?.Invoke(this, args);
        if (args.Cancel)
            return;

        if (ItemsSource is IList sourceList)
        {
            var model = ItemContainerGenerator.ItemFromContainer(item);
            if (model is not null && sourceList.Contains(model))
                sourceList.Remove(model);
            ScheduleOverflowUpdate();
            return;
        }

        Items.Remove(item);
        ScheduleOverflowUpdate();
    }

    private void ScheduleOverflowUpdate()
    {
        if (_overflowScheduled || _isUpdatingOverflow)
            return;
        _overflowScheduled = true;
        Dispatcher.BeginInvoke(() =>
        {
            _overflowScheduled = false;
            UpdateTabOverflow();
        }, DispatcherPriority.Background);
    }

    private void UpdateTabOverflow()
    {
        if (!IsLoaded || _tabStripHost is null || _isUpdatingOverflow)
            return;

        _isUpdatingOverflow = true;
        try
        {
            var containers = GetContainersInOrder();
            if (containers.Count == 0)
            {
                _overflowItems.Clear();
                SetMoreVisible(false);
                return;
            }

            // 先全部可见以便测固有宽度（不调用 UpdateLayout，避免 SizeChanged 震荡）
            foreach (var c in containers)
                SetTabVisible(c, true);

            var widths = new double[containers.Count];
            double total = 0;
            for (var i = 0; i < containers.Count; i++)
            {
                widths[i] = MeasureTabWidth(containers[i]);
                total += widths[i];
            }

            var moreWidth = EstimateMoreButtonWidth();
            var stripWidth = _tabStripHost.ActualWidth;
            if (stripWidth <= 1)
            {
                SetMoreVisible(false);
                return;
            }

            // More 与条带并列：当前若已显示 More，条带 ActualWidth 已扣过；还原为「无 More」预算
            var moreShown = _moreButton?.Visibility == Visibility.Visible;
            var availableWithoutMore = moreShown ? stripWidth + moreWidth : stripWidth;

            if (total <= availableWithoutMore + 0.5)
            {
                _overflowItems.Clear();
                for (var i = 0; i < containers.Count; i++)
                    SetTabVisible(containers[i], true);
                SetMoreVisible(false);
                return;
            }

            // 需要 More：用预留后的宽度分配，避免「显示 More ↔ 刚好放得下」来回切换卡死
            var availableWithMore = Math.Max(0, availableWithoutMore - moreWidth);
            ApplyOverflowVisibility(containers, widths, availableWithMore);
            SetMoreVisible(_overflowItems.Count > 0);
        }
        finally
        {
            _isUpdatingOverflow = false;
        }
    }

    private void ApplyOverflowVisibility(IReadOnlyList<TabViewItem> containers, IReadOnlyList<double> widths, double available)
    {
        _overflowItems.Clear();
        double used = 0;
        for (var i = 0; i < containers.Count; i++)
        {
            var c = containers[i];
            var width = widths[i];
            // 至少保证第一个可见，即使略超宽
            if (used + width <= available + 0.5 || used < 0.5)
            {
                SetTabVisible(c, true);
                used += width;
            }
            else
            {
                SetTabVisible(c, false);
                _overflowItems.Add(c);
            }
        }
    }

    private static void SetTabVisible(TabViewItem item, bool visible)
    {
        var next = visible ? Visibility.Visible : Visibility.Collapsed;
        if (item.Visibility != next)
            item.Visibility = next;
    }

    private static double MeasureTabWidth(TabViewItem item)
    {
        item.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        if (item.DesiredSize.Width > 0)
            return item.DesiredSize.Width;
        if (item.ActualWidth > 0)
            return item.ActualWidth;
        return item.MinWidth > 0 ? item.MinWidth : 120;
    }

    private double EstimateMoreButtonWidth()
    {
        if (_moreButton is null)
            return 32;

        var margin = _moreButton.Margin.Left + _moreButton.Margin.Right;
        if (_moreButton.Visibility == Visibility.Visible && _moreButton.ActualWidth > 0)
            return _moreButton.ActualWidth + margin;

        var previous = _moreButton.Visibility;
        // 临时测量固有宽度（Collapsed 时 DesiredSize 常为 0）
        if (previous != Visibility.Visible)
            _moreButton.Visibility = Visibility.Hidden;
        _moreButton.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var width = _moreButton.DesiredSize.Width;
        if (previous != Visibility.Visible)
            _moreButton.Visibility = previous;
        return Math.Max(28, width + margin);
    }

    private void SetMoreVisible(bool visible)
    {
        if (_moreButton is null) return;
        var next = visible ? Visibility.Visible : Visibility.Collapsed;
        if (_moreButton.Visibility != next)
            _moreButton.Visibility = next;
    }

    private List<TabViewItem> GetContainersInOrder()
    {
        var list = new List<TabViewItem>();
        for (var i = 0; i < Items.Count; i++)
        {
            if (ItemContainerGenerator.ContainerFromIndex(i) is TabViewItem container)
                list.Add(container);
            else if (Items[i] is TabViewItem direct)
                list.Add(direct);
        }
        return list;
    }

    private TabViewItem? GetSelectedContainer()
    {
        if (SelectedItem is null) return null;
        if (ItemContainerGenerator.ContainerFromItem(SelectedItem) is TabViewItem container)
            return container;
        return SelectedItem as TabViewItem;
    }

    private void SelectContainer(TabViewItem container)
    {
        var model = ItemContainerGenerator.ItemFromContainer(container);
        SelectedItem = model ?? container;
    }

    private void MoveContainerToFront(TabViewItem container)
    {
        if (ItemsSource is IList sourceList)
        {
            var model = ItemContainerGenerator.ItemFromContainer(container) ?? (object)container;
            var index = sourceList.IndexOf(model);
            if (index <= 0) return;
            sourceList.RemoveAt(index);
            sourceList.Insert(0, model);
            return;
        }

        var oldIndex = Items.IndexOf(container);
        if (oldIndex <= 0) return;
        Items.RemoveAt(oldIndex);
        Items.Insert(0, container);
    }

    private void OnPreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (!CanReorderTabs) return;
        if (FindTabItem(e.OriginalSource as DependencyObject) is not { } item) return;
        if (e.OriginalSource is DependencyObject src && IsCloseButton(src)) return;
        if (item.Visibility != Visibility.Visible) return;

        _dragItem = item;
        _dragStart = e.GetPosition(this);
    }

    private void OnPreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (!CanReorderTabs || _dragItem is null || e.LeftButton != MouseButtonState.Pressed)
            return;

        var pos = e.GetPosition(this);
        if (Math.Abs(pos.X - _dragStart.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(pos.Y - _dragStart.Y) < SystemParameters.MinimumVerticalDragDistance)
            return;

        var target = FindTabItem(e.OriginalSource as DependencyObject);
        if (target is null || ReferenceEquals(target, _dragItem) || target.Visibility != Visibility.Visible)
            return;

        MoveTab(_dragItem, target);
        _dragStart = pos;
        ScheduleOverflowUpdate();
    }

    private void OnPreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e) => _dragItem = null;

    private void MoveTab(TabViewItem from, TabViewItem to)
    {
        if (ItemsSource is IList sourceList)
        {
            var fromModel = ItemContainerGenerator.ItemFromContainer(from);
            var toModel = ItemContainerGenerator.ItemFromContainer(to);
            if (fromModel is null || toModel is null) return;
            var fromIndex = sourceList.IndexOf(fromModel);
            var toIndex = sourceList.IndexOf(toModel);
            if (fromIndex < 0 || toIndex < 0 || fromIndex == toIndex) return;
            sourceList.RemoveAt(fromIndex);
            if (fromIndex < toIndex) toIndex--;
            sourceList.Insert(toIndex, fromModel);
            SelectedItem = fromModel;
            return;
        }

        var oldIndex = Items.IndexOf(from);
        var newIndex = Items.IndexOf(to);
        if (oldIndex < 0 || newIndex < 0 || oldIndex == newIndex) return;
        Items.RemoveAt(oldIndex);
        if (oldIndex < newIndex) newIndex--;
        Items.Insert(newIndex, from);
        SelectedItem = from;
    }

    private static TabViewItem? FindTabItem(DependencyObject? current)
    {
        while (current is not null)
        {
            if (current is TabViewItem item) return item;
            current = System.Windows.Media.VisualTreeHelper.GetParent(current);
        }
        return null;
    }

    private static bool IsCloseButton(DependencyObject current)
    {
        while (current is not null)
        {
            if (current is System.Windows.Controls.Button { Name: "PART_CloseButton" })
                return true;
            current = System.Windows.Media.VisualTreeHelper.GetParent(current);
        }
        return false;
    }
}
