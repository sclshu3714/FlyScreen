using System.Collections;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace FlyScreen.Ui.Controls;

/// <summary>
/// 页签控件：视觉对齐投影播放器（ScreenExtendSinkWindow）向日葵式 Tab 条；
/// 能力对标 WPF-UI TabView（可关闭 / 可新增 / 拖拽重排）。
/// </summary>
[TemplatePart(Name = "PART_AddButton", Type = typeof(System.Windows.Controls.Button))]
public class TabView : System.Windows.Controls.TabControl
{
    private readonly HashSet<TabViewItem> _containers = new();
    private System.Windows.Controls.Button? _addButton;
    private bool _isUpdating;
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

    /// <summary>允许拖拽重排页签。</summary>
    public bool CanReorderTabs
    {
        get => (bool)GetValue(CanReorderTabsProperty);
        set => SetValue(CanReorderTabsProperty, value);
    }

    /// <summary>关闭按钮显示模式（对标 WinUI CloseButtonOverlayMode）。</summary>
    public TabViewCloseButtonOverlayMode CloseButtonOverlayMode
    {
        get => (TabViewCloseButtonOverlayMode)GetValue(CloseButtonOverlayModeProperty);
        set => SetValue(CloseButtonOverlayModeProperty, value);
    }

    /// <summary>关闭按钮在页签内的位置；默认 Right（靠右）。</summary>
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
        }
    }

    protected override void ClearContainerForItemOverride(DependencyObject element, object item)
    {
        if (element is TabViewItem container)
        {
            container.CloseRequested -= OnTabCloseRequested;
            _containers.Remove(container);
        }

        base.ClearContainerForItemOverride(element, item);
    }

    public override void OnApplyTemplate()
    {
        DetachAddButton();
        base.OnApplyTemplate();
        _addButton = GetTemplateChild("PART_AddButton") as System.Windows.Controls.Button;
        AttachAddButton();
    }

    public void AddTab(object? content = null, string? header = null)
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

            if (ItemsSource is IList sourceList)
            {
                var model = args.Item ?? args.TabItem;
                if (model is null)
                    return;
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

            Items.Add(tab);
            SelectedItem = tab;
        }
        finally
        {
            _isUpdating = false;
        }
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        AttachAddButton();
        foreach (var c in _containers)
            AttachContainer(c);
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        DetachAddButton();
        foreach (var c in _containers)
            c.CloseRequested -= OnTabCloseRequested;
    }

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
            return;
        }

        Items.Remove(item);
    }

    private void OnPreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (!CanReorderTabs) return;
        if (FindTabItem(e.OriginalSource as DependencyObject) is not { } item) return;
        if (e.OriginalSource is DependencyObject src && IsCloseButton(src)) return;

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
        if (target is null || ReferenceEquals(target, _dragItem))
            return;

        MoveTab(_dragItem, target);
        _dragStart = pos;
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
