using System.Windows;
using System.Windows.Controls;
using FlyScreen.Ui.Appearance;

namespace FlyScreen.Ui.Controls;

/// <summary>
/// 分段切换条（对标现网 SegBtn / SegBtnActive）。
/// </summary>
public class SegmentedControl : ItemsControl
{
    static SegmentedControl()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(SegmentedControl),
            new FrameworkPropertyMetadata(typeof(SegmentedControl)));
    }

    public static readonly DependencyProperty SelectedIndexProperty =
        DependencyProperty.Register(nameof(SelectedIndex), typeof(int), typeof(SegmentedControl),
            new FrameworkPropertyMetadata(-1, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnSelectedIndexChanged));

    public static readonly DependencyProperty SelectedItemProperty =
        DependencyProperty.Register(nameof(SelectedItem), typeof(object), typeof(SegmentedControl),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnSelectedItemChanged));

    public static readonly RoutedEvent SelectionChangedEvent = EventManager.RegisterRoutedEvent(
        nameof(SelectionChanged), RoutingStrategy.Bubble, typeof(SelectionChangedEventHandler), typeof(SegmentedControl));

    public int SelectedIndex
    {
        get => (int)GetValue(SelectedIndexProperty);
        set => SetValue(SelectedIndexProperty, value);
    }

    public object? SelectedItem
    {
        get => GetValue(SelectedItemProperty);
        set => SetValue(SelectedItemProperty, value);
    }

    public event SelectionChangedEventHandler SelectionChanged
    {
        add => AddHandler(SelectionChangedEvent, value);
        remove => RemoveHandler(SelectionChangedEvent, value);
    }

    protected override DependencyObject GetContainerForItemOverride()
        => new SegmentedControlItem();

    protected override bool IsItemItsOwnContainerOverride(object item)
        => item is SegmentedControlItem;

    protected override void PrepareContainerForItemOverride(DependencyObject element, object item)
    {
        base.PrepareContainerForItemOverride(element, item);
        if (element is not SegmentedControlItem seg)
            return;

        seg.Click -= OnItemClick;
        seg.Click += OnItemClick;
        if (seg.Content is null && item is not SegmentedControlItem)
            seg.Content = item;
        RefreshItem(seg, ItemContainerGenerator.IndexFromContainer(seg) == SelectedIndex);
    }

    protected override void ClearContainerForItemOverride(DependencyObject element, object item)
    {
        if (element is SegmentedControlItem seg)
            seg.Click -= OnItemClick;
        base.ClearContainerForItemOverride(element, item);
    }

    private void OnItemClick(object sender, RoutedEventArgs e)
    {
        if (sender is not SegmentedControlItem item)
            return;
        var index = ItemContainerGenerator.IndexFromContainer(item);
        if (index >= 0)
            SelectedIndex = index;
    }

    private void SyncSelectionFromIndex(int oldIndex)
    {
        object? selected = null;
        for (var i = 0; i < Items.Count; i++)
        {
            if (ItemContainerGenerator.ContainerFromIndex(i) is not SegmentedControlItem container)
                continue;
            var active = i == SelectedIndex;
            RefreshItem(container, active);
            if (active)
                selected = Items[i] is SegmentedControlItem sci ? sci.Content : Items[i];
        }

        if (!Equals(SelectedItem, selected))
            SetCurrentValue(SelectedItemProperty, selected);

        var removed = oldIndex >= 0 && oldIndex < Items.Count
            ? new[] { Items[oldIndex]! }
            : Array.Empty<object>();
        var added = SelectedIndex >= 0 && SelectedIndex < Items.Count
            ? new[] { Items[SelectedIndex]! }
            : Array.Empty<object>();
        RaiseEvent(new SelectionChangedEventArgs(SelectionChangedEvent, removed, added));
    }

    private static void RefreshItem(SegmentedControlItem item, bool selected)
    {
        item.IsSelected = selected;
        item.Appearance = selected ? ControlAppearance.SoftPrimary : ControlAppearance.Secondary;
    }

    private static void OnSelectedIndexChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is SegmentedControl control)
            control.SyncSelectionFromIndex((int)e.OldValue);
    }

    private static void OnSelectedItemChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not SegmentedControl control)
            return;

        var index = -1;
        for (var i = 0; i < control.Items.Count; i++)
        {
            var entry = control.Items[i];
            if (Equals(entry, e.NewValue) ||
                (entry is SegmentedControlItem sci && Equals(sci.Content, e.NewValue)))
            {
                index = i;
                break;
            }
        }

        if (index >= 0 && control.SelectedIndex != index)
            control.SelectedIndex = index;
    }
}

/// <summary>分段项：选中 SoftPrimary，未选中 Secondary。</summary>
public class SegmentedControlItem : Button
{
    public static readonly DependencyProperty IsSelectedProperty =
        DependencyProperty.Register(nameof(IsSelected), typeof(bool), typeof(SegmentedControlItem),
            new PropertyMetadata(false));

    public bool IsSelected
    {
        get => (bool)GetValue(IsSelectedProperty);
        set => SetValue(IsSelectedProperty, value);
    }

    public SegmentedControlItem()
    {
        MinWidth = 56;
        Height = 32;
        MinHeight = 32;
        Padding = new Thickness(12, 0, 12, 0);
        Margin = new Thickness(0);
        CornerRadius = new CornerRadius(6);
        Appearance = ControlAppearance.Secondary;
        HorizontalContentAlignment = HorizontalAlignment.Center;
        VerticalContentAlignment = VerticalAlignment.Center;
    }
}
