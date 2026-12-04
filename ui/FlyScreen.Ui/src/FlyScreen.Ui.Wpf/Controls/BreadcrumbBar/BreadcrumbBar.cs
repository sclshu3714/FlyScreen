using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace FlyScreen.Ui.Controls;

/// <summary>面包屑导航，对标 WPF-UI BreadcrumbBar。</summary>
public class BreadcrumbBar : ItemsControl
{
    static BreadcrumbBar()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(BreadcrumbBar),
            new FrameworkPropertyMetadata(typeof(BreadcrumbBar)));
    }

    public BreadcrumbBar()
    {
        ItemsSource = Items;
        Items.CollectionChanged += OnItemsChanged;
    }

    public new ObservableCollection<BreadcrumbBarItem> Items { get; } = new();

    /// <summary>超过该数量时折叠中间项（0=不折叠）。</summary>
    public static readonly DependencyProperty MaxDisplayedItemsProperty =
        DependencyProperty.Register(nameof(MaxDisplayedItems), typeof(int), typeof(BreadcrumbBar),
            new PropertyMetadata(0, OnMaxDisplayedChanged));

    public static readonly RoutedEvent ItemClickedEvent =
        EventManager.RegisterRoutedEvent(nameof(ItemClicked), RoutingStrategy.Bubble,
            typeof(EventHandler<BreadcrumbBarItemClickedEventArgs>), typeof(BreadcrumbBar));

    public int MaxDisplayedItems
    {
        get => (int)GetValue(MaxDisplayedItemsProperty);
        set => SetValue(MaxDisplayedItemsProperty, value);
    }

    public event EventHandler<BreadcrumbBarItemClickedEventArgs> ItemClicked
    {
        add => AddHandler(ItemClickedEvent, value);
        remove => RemoveHandler(ItemClickedEvent, value);
    }

    internal void RaiseItemClicked(BreadcrumbBarItem item)
    {
        var index = Items.IndexOf(item);
        RaiseEvent(new BreadcrumbBarItemClickedEventArgs(ItemClickedEvent, this, item, index));
    }

    private void OnItemsChanged(object? sender, NotifyCollectionChangedEventArgs e) => ApplyTruncation();

    private static void OnMaxDisplayedChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is BreadcrumbBar bar)
            bar.ApplyTruncation();
    }

    private void ApplyTruncation()
    {
        var max = MaxDisplayedItems;
        if (max <= 0 || Items.Count <= max)
        {
            foreach (var item in Items)
                item.Visibility = Visibility.Visible;
            return;
        }

        // 保留首项 + 末尾若干项；中间折叠
        var keepTail = Math.Max(1, max - 1);
        var lastHidden = Items.Count - keepTail - 1;
        for (var i = 0; i < Items.Count; i++)
        {
            Items[i].Visibility = i == 0 || i > lastHidden
                ? Visibility.Visible
                : Visibility.Collapsed;
        }
    }
}

public class BreadcrumbBarItem : Control
{
    static BreadcrumbBarItem()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(BreadcrumbBarItem),
            new FrameworkPropertyMetadata(typeof(BreadcrumbBarItem)));
    }

    public static readonly DependencyProperty ContentProperty =
        DependencyProperty.Register(nameof(Content), typeof(object), typeof(BreadcrumbBarItem));

    public object? Content
    {
        get => GetValue(ContentProperty);
        set => SetValue(ContentProperty, value);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        DependencyObject? current = this;
        while (current is not null)
        {
            current = System.Windows.Media.VisualTreeHelper.GetParent(current);
            if (current is BreadcrumbBar bar)
            {
                bar.RaiseItemClicked(this);
                break;
            }
        }
    }
}

public sealed class BreadcrumbBarItemClickedEventArgs : RoutedEventArgs
{
    public BreadcrumbBarItemClickedEventArgs(RoutedEvent routedEvent, object source, BreadcrumbBarItem item, int index)
        : base(routedEvent, source)
    {
        Item = item;
        Index = index;
    }

    public BreadcrumbBarItem Item { get; }

    public int Index { get; }
}
