using System.Collections.ObjectModel;
using System.Collections.Specialized;
using FlyScreen.Ui.Navigation;
using Microsoft.Maui.Controls.Shapes;

namespace FlyScreen.Ui.Maui.Controls;

public enum NavigationViewPaneDisplayMode
{
    Left,
    LeftCompact,
    LeftMinimal,
    Top
}

public class NavigationView : Grid
{
    public static readonly BindableProperty PaneDisplayModeProperty =
        BindableProperty.Create(nameof(PaneDisplayMode), typeof(NavigationViewPaneDisplayMode), typeof(NavigationView), NavigationViewPaneDisplayMode.Left, propertyChanged: OnLayoutChanged);
    public static readonly BindableProperty IsPaneOpenProperty =
        BindableProperty.Create(nameof(IsPaneOpen), typeof(bool), typeof(NavigationView), true, propertyChanged: OnPaneOpenChanged);
    public static readonly BindableProperty PaneTitleProperty =
        BindableProperty.Create(nameof(PaneTitle), typeof(string), typeof(NavigationView), string.Empty, propertyChanged: OnTitleChanged);
    public static readonly BindableProperty HeaderProperty =
        BindableProperty.Create(nameof(Header), typeof(object), typeof(NavigationView), propertyChanged: OnContentChanged);
    public static readonly BindableProperty ContentProperty =
        BindableProperty.Create(nameof(Content), typeof(object), typeof(NavigationView), propertyChanged: OnContentChanged);
    public static readonly BindableProperty SelectedItemProperty =
        BindableProperty.Create(nameof(SelectedItem), typeof(object), typeof(NavigationView), defaultBindingMode: BindingMode.TwoWay, propertyChanged: OnSelectedChanged);
    public static readonly BindableProperty IsBackEnabledProperty =
        BindableProperty.Create(nameof(IsBackEnabled), typeof(bool), typeof(NavigationView), true);
    private static readonly BindablePropertyKey CanGoBackPropertyKey =
        BindableProperty.CreateReadOnly(nameof(CanGoBack), typeof(bool), typeof(NavigationView), false);
    public static readonly BindableProperty CanGoBackProperty = CanGoBackPropertyKey.BindableProperty;

    private readonly Stack<object?> _backStack = new();
    private readonly VerticalStackLayout _menu = new() { Spacing = 2 };
    private readonly VerticalStackLayout _footer = new() { Spacing = 2, VerticalOptions = LayoutOptions.End };
    private readonly ContentView _contentHost = new();
    private readonly ContentView _headerHost = new() { IsVisible = false };
    private readonly Label _title = new() { FontAttributes = FontAttributes.Bold, Margin = new Thickness(12, 8) };
    private readonly Grid _pane = new();

    public NavigationView()
    {
        MenuItems = new ObservableCollection<object>();
        FooterMenuItems = new ObservableCollection<object>();
        MenuItems.CollectionChanged += (_, _) => RebuildMenu();
        FooterMenuItems.CollectionChanged += (_, _) => RebuildMenu();

        _pane.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        _pane.RowDefinitions.Add(new RowDefinition(GridLength.Star));
        _pane.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        _pane.Children.Add(_title);
        Grid.SetRow(_menu, 1);
        _pane.Children.Add(_menu);
        Grid.SetRow(_footer, 2);
        _pane.Children.Add(_footer);

        ApplyLayout();
        ApplyPaneChrome();
        RebuildMenu();
        ApplyContent();
    }

    public ObservableCollection<object> MenuItems { get; }
    public ObservableCollection<object> FooterMenuItems { get; }
    public NavigationViewPaneDisplayMode PaneDisplayMode { get => (NavigationViewPaneDisplayMode)GetValue(PaneDisplayModeProperty); set => SetValue(PaneDisplayModeProperty, value); }
    public bool IsPaneOpen { get => (bool)GetValue(IsPaneOpenProperty); set => SetValue(IsPaneOpenProperty, value); }
    public string PaneTitle { get => (string)GetValue(PaneTitleProperty); set => SetValue(PaneTitleProperty, value); }
    public object? Header { get => GetValue(HeaderProperty); set => SetValue(HeaderProperty, value); }
    public object? Content { get => GetValue(ContentProperty); set => SetValue(ContentProperty, value); }
    public object? SelectedItem { get => GetValue(SelectedItemProperty); set => SetValue(SelectedItemProperty, value); }
    public bool IsBackEnabled { get => (bool)GetValue(IsBackEnabledProperty); set => SetValue(IsBackEnabledProperty, value); }
    public bool CanGoBack => (bool)GetValue(CanGoBackProperty);
    public event EventHandler? SelectionChanged;
    public event EventHandler? BackRequested;

    public void Navigate(Type pageType)
    {
        if (Activator.CreateInstance(pageType) is { } page) NavigateContent(page);
    }

    public void NavigateContent(object? content)
    {
        if (Content is not null) _backStack.Push(Content);
        Content = content;
        SetValue(CanGoBackPropertyKey, _backStack.Count > 0);
    }

    public bool GoBack()
    {
        if (!IsBackEnabled || _backStack.Count == 0) return false;
        Content = _backStack.Pop();
        SetValue(CanGoBackPropertyKey, _backStack.Count > 0);
        BackRequested?.Invoke(this, EventArgs.Empty);
        return true;
    }

    public void ClearBackStack()
    {
        _backStack.Clear();
        SetValue(CanGoBackPropertyKey, false);
    }

    private static void OnLayoutChanged(BindableObject bindable, object oldValue, object newValue)
    {
        var nav = (NavigationView)bindable;
        // 延后改布局，避免在点击事件栈内 Children.Clear 触发 WinUI COMException
        nav.Dispatcher.Dispatch(() =>
        {
            nav.ApplyLayout();
            nav.ApplyPaneChrome();
        });
    }

    private static void OnPaneOpenChanged(BindableObject bindable, object oldValue, object newValue) =>
        ((NavigationView)bindable).ApplyPaneChrome();

    private static void OnTitleChanged(BindableObject bindable, object oldValue, object newValue)
    {
        var nav = (NavigationView)bindable;
        nav._title.Text = nav.PaneTitle;
    }

    private static void OnContentChanged(BindableObject bindable, object oldValue, object newValue) =>
        ((NavigationView)bindable).ApplyContent();

    private static void OnSelectedChanged(BindableObject bindable, object oldValue, object newValue)
    {
        var nav = (NavigationView)bindable;
        foreach (var item in nav.MenuItems.Concat(nav.FooterMenuItems).OfType<NavigationViewItem>())
            item.IsSelected = ReferenceEquals(item, newValue);
        if (newValue is NavigationViewItem { TargetPageType: { } pageType }) nav.Navigate(pageType);
        nav.SelectionChanged?.Invoke(nav, EventArgs.Empty);
    }

    private void ApplyLayout()
    {
        Children.Clear();
        RowDefinitions.Clear();
        ColumnDefinitions.Clear();
        Grid.SetRow(_pane, 0);
        Grid.SetColumn(_pane, 0);
        Grid.SetRow(_headerHost, 0);
        Grid.SetColumn(_headerHost, 0);
        Grid.SetRow(_contentHost, 0);
        Grid.SetColumn(_contentHost, 0);

        if (PaneDisplayMode == NavigationViewPaneDisplayMode.Top)
        {
            RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            RowDefinitions.Add(new RowDefinition(GridLength.Star));
            Children.Add(_pane);
            Grid.SetRow(_headerHost, 1);
            Children.Add(_headerHost);
            Grid.SetRow(_contentHost, 2);
            Children.Add(_contentHost);
        }
        else
        {
            ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
            ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
            RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            RowDefinitions.Add(new RowDefinition(GridLength.Star));
            Children.Add(_pane);
            Grid.SetColumn(_headerHost, 1);
            Children.Add(_headerHost);
            Grid.SetColumn(_contentHost, 1);
            Grid.SetRow(_contentHost, 1);
            Children.Add(_contentHost);
        }
    }

    private void ApplyPaneChrome()
    {
        _pane.IsVisible = IsPaneOpen;
        _pane.WidthRequest = PaneDisplayMode switch
        {
            NavigationViewPaneDisplayMode.Top => -1,
            NavigationViewPaneDisplayMode.LeftCompact => 56,
            NavigationViewPaneDisplayMode.LeftMinimal => IsPaneOpen ? 240 : 0,
            _ => 240
        };
        _title.Text = PaneTitle;
        _title.IsVisible = PaneDisplayMode != NavigationViewPaneDisplayMode.LeftCompact;
    }

    private void ApplyContent()
    {
        var header = FlyVisuals.ToView(Header);
        _headerHost.Content = header;
        _headerHost.IsVisible = header is not null;
        _contentHost.Content = FlyVisuals.ToView(Content);
    }

    private void RebuildMenu()
    {
        // 菜单项本身保持同一实例；只同步 Children，避免点击时整树拆卸
        SyncMenuChildren(_menu, MenuItems);
        SyncMenuChildren(_footer, FooterMenuItems);
    }

    private void SyncMenuChildren(VerticalStackLayout host, ObservableCollection<object> items)
    {
        host.Children.Clear();
        foreach (var item in items)
            host.Children.Add(ToMenuView(item));
    }

    private View ToMenuView(object item)
    {
        if (item is NavigationViewItem navigationItem)
        {
            navigationItem.Clicked -= OnItemClicked;
            navigationItem.Clicked += OnItemClicked;
            return navigationItem;
        }
        return FlyVisuals.ToView(item) ?? new Label();
    }

    private void OnItemClicked(object? sender, EventArgs e)
    {
        if (sender is NavigationViewItem item) SelectedItem = item;
    }
}

public class NavigationViewItem : Button
{
    public static readonly BindableProperty TargetPageTypeProperty =
        BindableProperty.Create(nameof(TargetPageType), typeof(Type), typeof(NavigationViewItem));
    public static readonly BindableProperty IsSelectedProperty =
        BindableProperty.Create(nameof(IsSelected), typeof(bool), typeof(NavigationViewItem), false,
            propertyChanged: (b, _, n) => ((NavigationViewItem)b).Appearance = (bool)n ? FlyScreen.Ui.Appearance.ControlAppearance.Primary : FlyScreen.Ui.Appearance.ControlAppearance.Transparent);
    public Type? TargetPageType { get => (Type?)GetValue(TargetPageTypeProperty); set => SetValue(TargetPageTypeProperty, value); }
    public bool IsSelected { get => (bool)GetValue(IsSelectedProperty); set => SetValue(IsSelectedProperty, value); }
}

public class NavigationViewItemHeader : Label
{
    public NavigationViewItemHeader() => FontAttributes = FontAttributes.Bold;
    public object? Content { get => Text; set => Text = value?.ToString(); }
}

public class NavigationViewItemSeparator : BoxView
{
    public NavigationViewItemSeparator()
    {
        HeightRequest = 1;
        Margin = new Thickness(8, 4);
        FlyVisuals.TrackTheme(this, () => Color = ThemeColors.Get("StrokePrimary", Colors.Gray));
    }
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
    public BreadcrumbBarItem() => Clicked += (_, _) => Owner?.RaiseItemClicked(this);
}

public class BreadcrumbBar : HorizontalStackLayout
{
    public static readonly BindableProperty MaxDisplayedItemsProperty =
        BindableProperty.Create(nameof(MaxDisplayedItems), typeof(int), typeof(BreadcrumbBar), 0, propertyChanged: (b, _, _) => ((BreadcrumbBar)b).Rebuild());
    public ObservableCollection<BreadcrumbBarItem> Items { get; } = new();

    public BreadcrumbBar()
    {
        Spacing = 4;
        Items.CollectionChanged += (_, _) => Rebuild();
    }

    public int MaxDisplayedItems { get => (int)GetValue(MaxDisplayedItemsProperty); set => SetValue(MaxDisplayedItemsProperty, value); }
    public event EventHandler<BreadcrumbBarItemClickedEventArgs>? ItemClicked;
    internal void RaiseItemClicked(BreadcrumbBarItem item) => ItemClicked?.Invoke(this, new BreadcrumbBarItemClickedEventArgs(item, Items.IndexOf(item)));

    private void Rebuild()
    {
        Children.Clear();
        var visible = MaxDisplayedItems <= 0 || Items.Count <= MaxDisplayedItems
            ? Items.ToList()
            : Items.Take(1).Concat(Items.Skip(Items.Count - Math.Max(1, MaxDisplayedItems - 1))).ToList();
        for (var i = 0; i < visible.Count; i++)
        {
            if (i > 0) Children.Add(new Label { Text = "/", VerticalTextAlignment = TextAlignment.Center });
            visible[i].Owner = this;
            Children.Add(visible[i]);
        }
    }
}

/// <summary>带 Icon 的跨端菜单项数据/视图控件。</summary>
public class MenuItem : Button
{
}
