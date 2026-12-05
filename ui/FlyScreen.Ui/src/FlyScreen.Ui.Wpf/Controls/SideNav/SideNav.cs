using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace FlyScreen.Ui.Controls;

/// <summary>
/// 主壳侧栏导航（对标现网 NavBtn / SideNavBtn）。
/// 选中态用 AccentLight，不写 Foreground 到整项，避免彩色图标被洗成单色。
/// </summary>
public class SideNav : ItemsControl
{
    static SideNav()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(SideNav),
            new FrameworkPropertyMetadata(typeof(SideNav)));
    }

    public static readonly DependencyProperty SelectedIndexProperty =
        DependencyProperty.Register(nameof(SelectedIndex), typeof(int), typeof(SideNav),
            new FrameworkPropertyMetadata(-1, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnSelectedIndexChanged));

    public static readonly DependencyProperty SelectedItemProperty =
        DependencyProperty.Register(nameof(SelectedItem), typeof(object), typeof(SideNav),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnSelectedItemChanged));

    public static readonly RoutedEvent SelectionChangedEvent = EventManager.RegisterRoutedEvent(
        nameof(SelectionChanged), RoutingStrategy.Bubble, typeof(SelectionChangedEventHandler), typeof(SideNav));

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

    protected override DependencyObject GetContainerForItemOverride() => new SideNavItem();

    protected override bool IsItemItsOwnContainerOverride(object item) => item is SideNavItem;

    protected override void PrepareContainerForItemOverride(DependencyObject element, object item)
    {
        base.PrepareContainerForItemOverride(element, item);
        if (element is not SideNavItem nav)
            return;

        nav.Click -= OnItemClick;
        nav.Click += OnItemClick;
        if (item is SideNavItem source)
        {
            if (nav.Icon is null) nav.Icon = source.Icon;
            if (nav.Header is null) nav.Header = source.Header;
        }
        else if (nav.Header is null && item is not SideNavItem)
            nav.Header = item;

        RefreshItem(nav, ItemContainerGenerator.IndexFromContainer(nav) == SelectedIndex);
    }

    protected override void ClearContainerForItemOverride(DependencyObject element, object item)
    {
        if (element is SideNavItem nav)
            nav.Click -= OnItemClick;
        base.ClearContainerForItemOverride(element, item);
    }

    private void OnItemClick(object sender, RoutedEventArgs e)
    {
        if (sender is not SideNavItem item)
            return;
        var index = ItemContainerGenerator.IndexFromContainer(item);
        if (index >= 0)
            SelectedIndex = index;
    }

    private static void OnSelectedIndexChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var nav = (SideNav)d;
        var index = (int)e.NewValue;
        object? item = null;
        if (index >= 0 && index < nav.Items.Count)
            item = nav.Items[index];

        if (!Equals(nav.SelectedItem, item))
            nav.SetCurrentValue(SelectedItemProperty, item);

        nav.RefreshAll();
        nav.RaiseEvent(new SelectionChangedEventArgs(SelectionChangedEvent,
            e.OldValue is int oi && oi >= 0 && oi < nav.Items.Count ? new[] { nav.Items[oi] } : Array.Empty<object>(),
            item is null ? Array.Empty<object>() : new[] { item }));
    }

    private static void OnSelectedItemChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var nav = (SideNav)d;
        var index = e.NewValue is null ? -1 : nav.Items.IndexOf(e.NewValue);
        if (nav.SelectedIndex != index)
            nav.SetCurrentValue(SelectedIndexProperty, index);
        else
            nav.RefreshAll();
    }

    private void RefreshAll()
    {
        for (var i = 0; i < Items.Count; i++)
        {
            if (ItemContainerGenerator.ContainerFromIndex(i) is SideNavItem item)
                RefreshItem(item, i == SelectedIndex);
        }
    }

    private static void RefreshItem(SideNavItem item, bool selected) => item.IsSelected = selected;
}

/// <summary>侧栏导航项：Icon 槽不绑定 Foreground，彩色 Path/Emoji 保持原色。</summary>
[TemplatePart(Name = "PART_Button", Type = typeof(ButtonBase))]
public class SideNavItem : ContentControl
{
    static SideNavItem()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(SideNavItem),
            new FrameworkPropertyMetadata(typeof(SideNavItem)));
    }

    public static readonly DependencyProperty IconProperty =
        DependencyProperty.Register(nameof(Icon), typeof(object), typeof(SideNavItem));

    public static readonly DependencyProperty HeaderProperty =
        DependencyProperty.Register(nameof(Header), typeof(object), typeof(SideNavItem));

    public static readonly DependencyProperty IsSelectedProperty =
        DependencyProperty.Register(nameof(IsSelected), typeof(bool), typeof(SideNavItem),
            new PropertyMetadata(false));

    public static readonly RoutedEvent ClickEvent = EventManager.RegisterRoutedEvent(
        nameof(Click), RoutingStrategy.Bubble, typeof(RoutedEventHandler), typeof(SideNavItem));

    private ButtonBase? _button;

    public object? Icon
    {
        get => GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }

    public object? Header
    {
        get => GetValue(HeaderProperty);
        set => SetValue(HeaderProperty, value);
    }

    public bool IsSelected
    {
        get => (bool)GetValue(IsSelectedProperty);
        set => SetValue(IsSelectedProperty, value);
    }

    public event RoutedEventHandler Click
    {
        add => AddHandler(ClickEvent, value);
        remove => RemoveHandler(ClickEvent, value);
    }

    public override void OnApplyTemplate()
    {
        if (_button is not null)
            _button.Click -= OnButtonClick;
        base.OnApplyTemplate();
        _button = GetTemplateChild("PART_Button") as ButtonBase;
        if (_button is not null)
            _button.Click += OnButtonClick;
    }

    private void OnButtonClick(object sender, RoutedEventArgs e) =>
        RaiseEvent(new RoutedEventArgs(ClickEvent, this));
}
