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

public sealed class CapsuleBreadcrumbSegmentEventArgs : EventArgs
{
    public CapsuleBreadcrumbSegmentEventArgs(CapsuleBreadcrumbSegment segment) => Segment = segment;
    public CapsuleBreadcrumbSegment Segment { get; }
}

public class CapsuleBreadcrumbBar : HorizontalStackLayout
{
    public ObservableCollection<CapsuleBreadcrumbSegment> Items { get; } = new();
    public event EventHandler<CapsuleBreadcrumbSegmentEventArgs>? SegmentClicked;
    public event EventHandler<CapsuleBreadcrumbSegmentEventArgs>? SegmentCloseClicked;

    public CapsuleBreadcrumbBar()
    {
        Spacing = 4;
        Items.CollectionChanged += (_, _) => Rebuild();
    }

    public void SetItems(IEnumerable<CapsuleBreadcrumbSegment> items)
    {
        Items.Clear();
        foreach (var item in items) Items.Add(item);
    }

    private void Rebuild()
    {
        Children.Clear();
        for (var i = 0; i < Items.Count; i++)
        {
            var item = Items[i];
            if (i > 0) Children.Add(new Label { Text = "›", VerticalTextAlignment = TextAlignment.Center });
            var row = new HorizontalStackLayout { Spacing = 2 };
            var chip = new Button { Text = item.Title, Padding = new Thickness(10, 4), IsEnabled = item.IsClickable };
            chip.Clicked += (_, _) => SegmentClicked?.Invoke(this, new CapsuleBreadcrumbSegmentEventArgs(item));
            row.Children.Add(chip);
            if (item.ShowClose)
            {
                var close = new Microsoft.Maui.Controls.Button { Text = "×", Padding = 0, WidthRequest = 26 };
                close.Clicked += (_, _) => SegmentCloseClicked?.Invoke(this, new CapsuleBreadcrumbSegmentEventArgs(item));
                row.Children.Add(close);
            }
            Children.Add(row);
        }
    }
}

public sealed class PathBreadcrumbSegmentEventArgs : EventArgs
{
    public PathBreadcrumbSegmentEventArgs(PathBreadcrumbItem item) => Item = item;
    public PathBreadcrumbItem Item { get; }
}

public sealed class PathBreadcrumbCommittedEventArgs : EventArgs
{
    public PathBreadcrumbCommittedEventArgs(string path) => Path = path;
    public string Path { get; }
}

public class PathBreadcrumbBar : Grid
{
    public static readonly BindableProperty PathTextProperty =
        BindableProperty.Create(nameof(PathText), typeof(string), typeof(PathBreadcrumbBar), "/");
    public static readonly BindableProperty RootIconGeometryProperty =
        BindableProperty.Create(nameof(RootIconGeometry), typeof(string), typeof(PathBreadcrumbBar));
    private readonly HorizontalStackLayout _segments = new() { Spacing = 2 };
    private readonly Entry _editor = FlyInput.Configure(new Entry() { IsVisible = false });
    private readonly Microsoft.Maui.Controls.Button _back = new() { Text = "‹", WidthRequest = 34 };
    private readonly Microsoft.Maui.Controls.Button _forward = new() { Text = "›", WidthRequest = 34 };
    private readonly Microsoft.Maui.Controls.Button _up = new() { Text = "↑", WidthRequest = 34 };
    private readonly Microsoft.Maui.Controls.Button _refresh = new() { Text = "↻", WidthRequest = 34 };
    private IReadOnlyList<PathBreadcrumbItem> _items = Array.Empty<PathBreadcrumbItem>();

    public PathBreadcrumbBar()
    {
        ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
        ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
        var nav = new HorizontalStackLayout { Spacing = 2, Children = { _back, _forward, _up, _refresh } };
        Children.Add(nav);
        var scroll = new ScrollView { Orientation = ScrollOrientation.Horizontal, Content = _segments };
        var address = new Border { StrokeShape = new RoundRectangle { CornerRadius = 5 }, Padding = new Thickness(6, 2), Content = scroll };
        Grid.SetColumn(address, 1); Children.Add(address);
        Grid.SetColumn(_editor, 1); Children.Add(_editor);
        _back.Clicked += (_, _) => BackClicked?.Invoke(this, EventArgs.Empty);
        _forward.Clicked += (_, _) => ForwardClicked?.Invoke(this, EventArgs.Empty);
        _up.Clicked += (_, _) => UpClicked?.Invoke(this, EventArgs.Empty);
        _refresh.Clicked += (_, _) => RefreshClicked?.Invoke(this, EventArgs.Empty);
        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) => EnterEdit();
        address.GestureRecognizers.Add(tap);
        _editor.Completed += (_, _) => Commit();
        HeightRequest = 36;
    }

    public string PathText { get => (string)GetValue(PathTextProperty); set => SetValue(PathTextProperty, value); }
    public string? RootIconGeometry { get => (string?)GetValue(RootIconGeometryProperty); set => SetValue(RootIconGeometryProperty, value); }
    public Func<string?, IReadOnlyList<PathBreadcrumbItem>>? SiblingProvider { get; set; }
    public event EventHandler? BackClicked;
    public event EventHandler? ForwardClicked;
    public event EventHandler? UpClicked;
    public event EventHandler? RefreshClicked;
    public event EventHandler<PathBreadcrumbSegmentEventArgs>? SegmentClicked;
    public event EventHandler<PathBreadcrumbCommittedEventArgs>? PathCommitted;

    public void SetItems(IReadOnlyList<PathBreadcrumbItem> items)
    {
        _items = items ?? Array.Empty<PathBreadcrumbItem>();
        PathText = "/" + string.Join("/", _items.Where(x => x.Title is not "/" and not "\\").Select(x => x.Title));
        Rebuild();
    }

    public void SetNavState(bool canBack, bool canForward, bool canUp) { _back.IsEnabled = canBack; _forward.IsEnabled = canForward; _up.IsEnabled = canUp; }
    public void SetNavTips(string back, string forward, string up, string refresh)
    {
        AutomationProperties.SetHelpText(_back, back); AutomationProperties.SetHelpText(_forward, forward);
        AutomationProperties.SetHelpText(_up, up); AutomationProperties.SetHelpText(_refresh, refresh);
    }

    private void Rebuild()
    {
        _segments.Children.Clear();
        foreach (var item in _items)
        {
            if (_segments.Children.Count > 0) _segments.Children.Add(new Label { Text = "›", VerticalTextAlignment = TextAlignment.Center });
            var button = new Button { Text = item.Title, Padding = new Thickness(6, 2) };
            button.Clicked += (_, _) => SegmentClicked?.Invoke(this, new PathBreadcrumbSegmentEventArgs(item));
            _segments.Children.Add(button);
        }
    }

    private void EnterEdit() { _editor.Text = PathText; _editor.IsVisible = true; _segments.IsVisible = false; _editor.Focus(); }
    private void Commit()
    {
        PathText = string.IsNullOrWhiteSpace(_editor.Text) ? "/" : _editor.Text;
        _editor.IsVisible = false; _segments.IsVisible = true;
        PathCommitted?.Invoke(this, new PathBreadcrumbCommittedEventArgs(PathText));
    }
}

public sealed class TabViewItemClosingEventArgs : EventArgs
{
    public TabViewItemClosingEventArgs(TabViewItem item) => TabItem = item;
    public TabViewItem TabItem { get; }
    public bool Cancel { get; set; }
}

public sealed class TabViewItemAddingEventArgs : EventArgs
{
    public bool Cancel { get; set; }
    public object? Item { get; set; }
    public TabViewItem? TabItem { get; set; }
}

public class TabViewItem : ContentView
{
    public static readonly BindableProperty HeaderProperty = BindableProperty.Create(nameof(Header), typeof(object), typeof(TabViewItem));
    public static readonly BindableProperty IconProperty = BindableProperty.Create(nameof(Icon), typeof(object), typeof(TabViewItem));
    public static readonly BindableProperty IsClosableProperty = BindableProperty.Create(nameof(IsClosable), typeof(bool), typeof(TabViewItem), true);
    public object? Header { get => GetValue(HeaderProperty); set => SetValue(HeaderProperty, value); }
    public object? Icon { get => GetValue(IconProperty); set => SetValue(IconProperty, value); }
    public bool IsClosable { get => (bool)GetValue(IsClosableProperty); set => SetValue(IsClosableProperty, value); }
    public event EventHandler? CloseRequested;
    public void RequestClose() { if (IsClosable) CloseRequested?.Invoke(this, EventArgs.Empty); }
}

public class TabView : Grid
{
    public static readonly BindableProperty CanAddTabsProperty = BindableProperty.Create(nameof(CanAddTabs), typeof(bool), typeof(TabView), true);
    public static readonly BindableProperty CanReorderTabsProperty = BindableProperty.Create(nameof(CanReorderTabs), typeof(bool), typeof(TabView), true);
    public static readonly BindableProperty SelectedItemProperty = BindableProperty.Create(nameof(SelectedItem), typeof(TabViewItem), typeof(TabView), propertyChanged: (b, _, _) => ((TabView)b).Rebuild());
    private readonly HorizontalStackLayout _headers = new() { Spacing = 2 };
    private readonly ContentView _content = new();
    public ObservableCollection<TabViewItem> Tabs { get; } = new();

    public TabView()
    {
        RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        RowDefinitions.Add(new RowDefinition(GridLength.Star));
        Children.Add(_headers);
        Grid.SetRow(_content, 1); Children.Add(_content);
        Tabs.CollectionChanged += OnTabsChanged;
    }

    public bool CanAddTabs { get => (bool)GetValue(CanAddTabsProperty); set => SetValue(CanAddTabsProperty, value); }
    public bool CanReorderTabs { get => (bool)GetValue(CanReorderTabsProperty); set => SetValue(CanReorderTabsProperty, value); }
    public TabViewItem? SelectedItem { get => (TabViewItem?)GetValue(SelectedItemProperty); set => SetValue(SelectedItemProperty, value); }
    public event EventHandler<TabViewItemClosingEventArgs>? TabClosing;
    public event EventHandler<TabViewItemAddingEventArgs>? TabAdding;

    public void AddTab(object? content = null, string? header = null)
    {
        if (!CanAddTabs) return;
        var args = new TabViewItemAddingEventArgs();
        TabAdding?.Invoke(this, args);
        if (args.Cancel) return;
        var item = args.TabItem ?? args.Item as TabViewItem ?? new TabViewItem { Header = header ?? $"Tab {Tabs.Count + 1}", Content = FlyVisuals.ToView(content) };
        Tabs.Add(item);
        SelectedItem = item;
    }

    private void OnTabsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.OldItems is not null) foreach (var item in e.OldItems.OfType<TabViewItem>()) item.CloseRequested -= CloseRequested;
        if (e.NewItems is not null) foreach (var item in e.NewItems.OfType<TabViewItem>()) item.CloseRequested += CloseRequested;
        if (SelectedItem is null) SelectedItem = Tabs.FirstOrDefault();
        Rebuild();
    }

    private void CloseRequested(object? sender, EventArgs e)
    {
        if (sender is not TabViewItem item) return;
        var args = new TabViewItemClosingEventArgs(item);
        TabClosing?.Invoke(this, args);
        if (!args.Cancel) Tabs.Remove(item);
    }

    private void Rebuild()
    {
        _headers.Children.Clear();
        foreach (var item in Tabs)
        {
            var row = new HorizontalStackLayout { Spacing = 2 };
            var button = new Button { Text = item.Header?.ToString() ?? string.Empty };
            button.Clicked += (_, _) => SelectedItem = item;
            row.Children.Add(button);
            if (item.IsClosable)
            {
                var close = new Microsoft.Maui.Controls.Button { Text = "×", WidthRequest = 28, Padding = 0 };
                close.Clicked += (_, _) => item.RequestClose();
                row.Children.Add(close);
            }
            _headers.Children.Add(row);
        }
        _content.Content = SelectedItem?.Content;
    }
}

/// <summary>带 Icon 的跨端菜单项数据/视图控件。</summary>
public class MenuItem : Button
{
}
