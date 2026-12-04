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

public sealed class CapsuleBreadcrumbSegmentEventArgs : EventArgs
{
    public CapsuleBreadcrumbSegmentEventArgs(CapsuleBreadcrumbSegment segment) => Segment = segment;
    public CapsuleBreadcrumbSegment Segment { get; }
}

public class CapsuleBreadcrumbBar : StackPanel
{
    public ObservableCollection<CapsuleBreadcrumbSegment> Items { get; } = new();
    public event EventHandler<CapsuleBreadcrumbSegmentEventArgs>? SegmentClicked;
    public event EventHandler<CapsuleBreadcrumbSegmentEventArgs>? SegmentCloseClicked;

    public CapsuleBreadcrumbBar()
    {
        Orientation = Orientation.Horizontal;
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
            if (i > 0) Children.Add(new global::Avalonia.Controls.TextBlock { Text = "›", Margin = new Thickness(6, 0), VerticalAlignment = VerticalAlignment.Center });
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
            var button = new Button { Content = item.Title, CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 4), IsEnabled = item.IsClickable };
            button.Click += (_, _) => SegmentClicked?.Invoke(this, new CapsuleBreadcrumbSegmentEventArgs(item));
            row.Children.Add(button);
            if (item.ShowClose)
            {
                var close = new Button { Content = "×", Padding = new Thickness(5, 1), MinWidth = 24 };
                close.Click += (_, _) => SegmentCloseClicked?.Invoke(this, new CapsuleBreadcrumbSegmentEventArgs(item));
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

/// <summary>资源管理器风格路径条；支持导航按钮、段点击与地址编辑。</summary>
public class PathBreadcrumbBar : Grid
{
    public static readonly StyledProperty<string> PathTextProperty =
        AvaloniaProperty.Register<PathBreadcrumbBar, string>(nameof(PathText), "/");
    public static readonly StyledProperty<string?> RootIconGeometryProperty =
        AvaloniaProperty.Register<PathBreadcrumbBar, string?>(nameof(RootIconGeometry));

    private readonly StackPanel _segments = new() { Orientation = Orientation.Horizontal };
    private readonly TextBox _editor = new() { IsVisible = false };
    private readonly Button _back = new() { Content = "‹" };
    private readonly Button _forward = new() { Content = "›" };
    private readonly Button _up = new() { Content = "↑" };
    private readonly Button _refresh = new() { Content = "↻" };
    private IReadOnlyList<PathBreadcrumbItem> _items = Array.Empty<PathBreadcrumbItem>();

    public PathBreadcrumbBar()
    {
        ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
        ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
        var nav = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, Children = { _back, _forward, _up, _refresh } };
        Children.Add(nav);
        var host = new Border { CornerRadius = new CornerRadius(5), BorderThickness = new Thickness(1), Padding = new Thickness(6, 2), Child = _segments };
        Grid.SetColumn(host, 1);
        Children.Add(host);
        Grid.SetColumn(_editor, 1);
        Children.Add(_editor);
        _back.Click += (_, _) => BackClicked?.Invoke(this, EventArgs.Empty);
        _forward.Click += (_, _) => ForwardClicked?.Invoke(this, EventArgs.Empty);
        _up.Click += (_, _) => UpClicked?.Invoke(this, EventArgs.Empty);
        _refresh.Click += (_, _) => RefreshClicked?.Invoke(this, EventArgs.Empty);
        host.PointerPressed += (_, _) => EnterEdit();
        _editor.KeyDown += OnEditorKeyDown;
        Height = 32;
    }

    public string PathText { get => GetValue(PathTextProperty); set => SetValue(PathTextProperty, value); }
    public string? RootIconGeometry { get => GetValue(RootIconGeometryProperty); set => SetValue(RootIconGeometryProperty, value); }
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

    public void SetNavState(bool canBack, bool canForward, bool canUp)
    {
        _back.IsEnabled = canBack; _forward.IsEnabled = canForward; _up.IsEnabled = canUp;
    }

    public void SetNavTips(string back, string forward, string up, string refresh)
    {
        ToolTip.SetTip(_back, back); ToolTip.SetTip(_forward, forward); ToolTip.SetTip(_up, up); ToolTip.SetTip(_refresh, refresh);
    }

    private void Rebuild()
    {
        _segments.Children.Clear();
        foreach (var item in _items)
        {
            if (_segments.Children.Count > 0) _segments.Children.Add(new global::Avalonia.Controls.TextBlock { Text = "›", VerticalAlignment = VerticalAlignment.Center });
            var button = new Button { Content = item.Title, Padding = new Thickness(6, 2) };
            button.Click += (_, _) => SegmentClicked?.Invoke(this, new PathBreadcrumbSegmentEventArgs(item));
            _segments.Children.Add(button);
        }
    }

    private void EnterEdit()
    {
        _editor.Text = PathText;
        _editor.IsVisible = true;
        _segments.IsVisible = false;
        _editor.Focus();
        _editor.SelectAll();
    }

    private void OnEditorKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            PathText = string.IsNullOrWhiteSpace(_editor.Text) ? "/" : _editor.Text!;
            PathCommitted?.Invoke(this, new PathBreadcrumbCommittedEventArgs(PathText));
        }
        else if (e.Key != Key.Escape) return;
        _editor.IsVisible = false;
        _segments.IsVisible = true;
        e.Handled = true;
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

public class TabViewItem : TabItem
{
    public static readonly StyledProperty<bool> IsClosableProperty =
        AvaloniaProperty.Register<TabViewItem, bool>(nameof(IsClosable), true);
    public static readonly StyledProperty<object?> IconProperty =
        AvaloniaProperty.Register<TabViewItem, object?>(nameof(Icon));
    public bool IsClosable { get => GetValue(IsClosableProperty); set => SetValue(IsClosableProperty, value); }
    public object? Icon { get => GetValue(IconProperty); set => SetValue(IconProperty, value); }
    public event EventHandler? CloseRequested;
    public void RequestClose() { if (IsClosable) CloseRequested?.Invoke(this, EventArgs.Empty); }
}

/// <summary>可新增、关闭的页签容器；Avalonia 原生 TabControl 负责选择与内容承载。</summary>
public class TabView : TabControl
{
    public static readonly StyledProperty<bool> CanAddTabsProperty =
        AvaloniaProperty.Register<TabView, bool>(nameof(CanAddTabs), true);
    public static readonly StyledProperty<bool> CanReorderTabsProperty =
        AvaloniaProperty.Register<TabView, bool>(nameof(CanReorderTabs), true);
    public ObservableCollection<object> Tabs { get; } = new();

    public TabView()
    {
        ItemsSource = Tabs;
        Tabs.CollectionChanged += OnTabsChanged;
    }

    public bool CanAddTabs { get => GetValue(CanAddTabsProperty); set => SetValue(CanAddTabsProperty, value); }
    public bool CanReorderTabs { get => GetValue(CanReorderTabsProperty); set => SetValue(CanReorderTabsProperty, value); }
    public event EventHandler<TabViewItemClosingEventArgs>? TabClosing;
    public event EventHandler<TabViewItemAddingEventArgs>? TabAdding;

    public void AddTab(object? content = null, string? header = null)
    {
        if (!CanAddTabs) return;
        var args = new TabViewItemAddingEventArgs();
        TabAdding?.Invoke(this, args);
        if (args.Cancel) return;
        var tab = args.TabItem ?? args.Item as TabViewItem ?? new TabViewItem { Header = header ?? $"Tab {Tabs.Count + 1}", Content = content };
        Tabs.Add(tab);
        SelectedItem = tab;
    }

    private void OnTabsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.OldItems is not null)
            foreach (var item in e.OldItems.OfType<TabViewItem>()) item.CloseRequested -= OnCloseRequested;
        if (e.NewItems is not null)
            foreach (var item in e.NewItems.OfType<TabViewItem>()) item.CloseRequested += OnCloseRequested;
    }

    private void OnCloseRequested(object? sender, EventArgs e)
    {
        if (sender is not TabViewItem item) return;
        var args = new TabViewItemClosingEventArgs(item);
        TabClosing?.Invoke(this, args);
        if (!args.Cancel) Tabs.Remove(item);
    }
}

/// <summary>带 Icon 属性的菜单项（Avalonia MenuItem 已原生支持 Icon）。</summary>
public class MenuItem : global::Avalonia.Controls.MenuItem
{
}
