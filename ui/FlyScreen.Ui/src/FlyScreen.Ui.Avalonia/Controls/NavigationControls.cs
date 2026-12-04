using System.Collections.ObjectModel;
using System.Collections.Specialized;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using FlyScreen.Ui.Navigation;

namespace FlyScreen.Ui.Avalonia.Controls;

public enum NavigationViewPaneDisplayMode
{
    Left,
    LeftCompact,
    LeftMinimal,
    Top
}

/// <summary>可折叠导航容器，提供菜单、页脚菜单和内容回退栈。</summary>
public class NavigationView : ContentControl
{
    public static readonly StyledProperty<NavigationViewPaneDisplayMode> PaneDisplayModeProperty =
        AvaloniaProperty.Register<NavigationView, NavigationViewPaneDisplayMode>(nameof(PaneDisplayMode));
    public static readonly StyledProperty<bool> IsPaneOpenProperty =
        AvaloniaProperty.Register<NavigationView, bool>(nameof(IsPaneOpen), true);
    public static readonly StyledProperty<string> PaneTitleProperty =
        AvaloniaProperty.Register<NavigationView, string>(nameof(PaneTitle), string.Empty);
    public static readonly StyledProperty<object?> HeaderProperty =
        AvaloniaProperty.Register<NavigationView, object?>(nameof(Header));
    public static readonly StyledProperty<object?> SelectedItemProperty =
        AvaloniaProperty.Register<NavigationView, object?>(nameof(SelectedItem));
    public static readonly StyledProperty<bool> IsBackEnabledProperty =
        AvaloniaProperty.Register<NavigationView, bool>(nameof(IsBackEnabled), true);
    public static readonly DirectProperty<NavigationView, bool> CanGoBackProperty =
        AvaloniaProperty.RegisterDirect<NavigationView, bool>(nameof(CanGoBack), o => o.CanGoBack);

    private readonly Stack<object?> _backStack = new();
    private bool _canGoBack;

    public NavigationView()
    {
        MenuItems = new ObservableCollection<object>();
        FooterMenuItems = new ObservableCollection<object>();
    }

    public ObservableCollection<object> MenuItems { get; }
    public ObservableCollection<object> FooterMenuItems { get; }
    public NavigationViewPaneDisplayMode PaneDisplayMode { get => GetValue(PaneDisplayModeProperty); set => SetValue(PaneDisplayModeProperty, value); }
    public bool IsPaneOpen { get => GetValue(IsPaneOpenProperty); set => SetValue(IsPaneOpenProperty, value); }
    public string PaneTitle { get => GetValue(PaneTitleProperty); set => SetValue(PaneTitleProperty, value); }
    public object? Header { get => GetValue(HeaderProperty); set => SetValue(HeaderProperty, value); }
    public object? SelectedItem { get => GetValue(SelectedItemProperty); set => SetValue(SelectedItemProperty, value); }
    public bool IsBackEnabled { get => GetValue(IsBackEnabledProperty); set => SetValue(IsBackEnabledProperty, value); }
    public bool CanGoBack { get => _canGoBack; private set => SetAndRaise(CanGoBackProperty, ref _canGoBack, value); }

    public event EventHandler? SelectionChanged;
    public event EventHandler? BackRequested;

    public void Navigate(Type pageType)
    {
        if (Activator.CreateInstance(pageType) is { } page)
            NavigateContent(page);
    }

    public void NavigateContent(object? content)
    {
        if (Content is not null)
            _backStack.Push(Content);
        Content = content;
        CanGoBack = _backStack.Count > 0;
    }

    public bool GoBack()
    {
        if (!IsBackEnabled || _backStack.Count == 0) return false;
        Content = _backStack.Pop();
        CanGoBack = _backStack.Count > 0;
        BackRequested?.Invoke(this, EventArgs.Empty);
        return true;
    }

    public void ClearBackStack()
    {
        _backStack.Clear();
        CanGoBack = false;
    }

    internal void Select(NavigationViewItem item)
    {
        foreach (var other in MenuItems.Concat(FooterMenuItems).OfType<NavigationViewItem>())
            other.IsSelected = ReferenceEquals(other, item);
        SelectedItem = item;
        if (item.TargetPageType is { } pageType) Navigate(pageType);
        SelectionChanged?.Invoke(this, EventArgs.Empty);
    }
}

public class NavigationViewItem : Button
{
    public static readonly StyledProperty<Type?> TargetPageTypeProperty =
        AvaloniaProperty.Register<NavigationViewItem, Type?>(nameof(TargetPageType));
    public static readonly StyledProperty<bool> IsSelectedProperty =
        AvaloniaProperty.Register<NavigationViewItem, bool>(nameof(IsSelected));

    public Type? TargetPageType { get => GetValue(TargetPageTypeProperty); set => SetValue(TargetPageTypeProperty, value); }
    public bool IsSelected { get => GetValue(IsSelectedProperty); set => SetValue(IsSelectedProperty, value); }

    protected override void OnClick()
    {
        base.OnClick();
        var current = Parent;
        while (current is not null)
        {
            if (current is NavigationView navigation)
            {
                navigation.Select(this);
                break;
            }
            current = current.Parent;
        }
    }
}

public class NavigationViewItemHeader : ContentControl
{
    public NavigationViewItemHeader() => FontWeight = FontWeight.SemiBold;
}

public class NavigationViewItemSeparator : Separator
{
}

public sealed class BreadcrumbBarItemClickedEventArgs : EventArgs
{
    public BreadcrumbBarItemClickedEventArgs(BreadcrumbBarItem item, int index) { Item = item; Index = index; }
    public BreadcrumbBarItem Item { get; }
    public int Index { get; }
}

public class BreadcrumbBarItem : Button
{
    internal BreadcrumbBar? Owner { get; set; }
    protected override void OnClick() { base.OnClick(); Owner?.RaiseItemClicked(this); }
}

/// <summary>斜杠分隔的可点击面包屑。</summary>
public class BreadcrumbBar : StackPanel
{
    public static readonly StyledProperty<int> MaxDisplayedItemsProperty =
        AvaloniaProperty.Register<BreadcrumbBar, int>(nameof(MaxDisplayedItems));
    public ObservableCollection<BreadcrumbBarItem> Items { get; } = new();

    public BreadcrumbBar()
    {
        Orientation = Orientation.Horizontal;
        VerticalAlignment = VerticalAlignment.Center;
        Items.CollectionChanged += (_, _) => Rebuild();
    }

    public int MaxDisplayedItems { get => GetValue(MaxDisplayedItemsProperty); set => SetValue(MaxDisplayedItemsProperty, value); }
    public event EventHandler<BreadcrumbBarItemClickedEventArgs>? ItemClicked;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == MaxDisplayedItemsProperty) Rebuild();
    }

    internal void RaiseItemClicked(BreadcrumbBarItem item) =>
        ItemClicked?.Invoke(this, new BreadcrumbBarItemClickedEventArgs(item, Items.IndexOf(item)));

    private void Rebuild()
    {
        Children.Clear();
        var visible = MaxDisplayedItems <= 0 || Items.Count <= MaxDisplayedItems
            ? Items.ToList()
            : Items.Take(1).Concat(Items.Skip(Items.Count - Math.Max(1, MaxDisplayedItems - 1))).ToList();
        for (var i = 0; i < visible.Count; i++)
        {
            if (i > 0) Children.Add(new global::Avalonia.Controls.TextBlock { Text = "/", Margin = new Thickness(4, 0), Opacity = .65 });
            visible[i].Owner = this;
            Children.Add(visible[i]);
        }
    }
}

/// <summary>带 Icon 属性的菜单项（Avalonia MenuItem 已原生支持 Icon）。</summary>
public class MenuItem : global::Avalonia.Controls.MenuItem
{
}
