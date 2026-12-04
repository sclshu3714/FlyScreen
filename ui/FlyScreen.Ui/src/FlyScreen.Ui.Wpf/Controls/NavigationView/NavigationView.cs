using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using FlyScreen.Ui.Contracts;

namespace FlyScreen.Ui.Controls;

public enum NavigationViewPaneDisplayMode
{
    Left,
    LeftCompact,
    LeftMinimal,
    Top
}

/// <summary>导航容器，对标 WPF-UI NavigationView。</summary>
[TemplatePart(Name = "PART_PaneToggle", Type = typeof(System.Windows.Controls.Button))]
[TemplatePart(Name = "PART_BackButton", Type = typeof(System.Windows.Controls.Button))]
public class NavigationView : ContentControl
{
    private readonly Stack<object> _backStack = new();
    private System.Windows.Controls.Button? _backButton;

    static NavigationView()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(NavigationView),
            new FrameworkPropertyMetadata(typeof(NavigationView)));
    }

    public NavigationView()
    {
        MenuItems = new ObservableCollection<object>();
        FooterMenuItems = new ObservableCollection<object>();
    }

    public static readonly DependencyProperty MenuItemsProperty =
        DependencyProperty.Register(nameof(MenuItems), typeof(ObservableCollection<object>), typeof(NavigationView));

    public static readonly DependencyProperty FooterMenuItemsProperty =
        DependencyProperty.Register(nameof(FooterMenuItems), typeof(ObservableCollection<object>), typeof(NavigationView));

    public static readonly DependencyProperty PaneDisplayModeProperty =
        DependencyProperty.Register(nameof(PaneDisplayMode), typeof(NavigationViewPaneDisplayMode), typeof(NavigationView),
            new PropertyMetadata(NavigationViewPaneDisplayMode.Left));

    public static readonly DependencyProperty IsPaneOpenProperty =
        DependencyProperty.Register(nameof(IsPaneOpen), typeof(bool), typeof(NavigationView),
            new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));

    public static readonly DependencyProperty PaneTitleProperty =
        DependencyProperty.Register(nameof(PaneTitle), typeof(string), typeof(NavigationView),
            new PropertyMetadata(string.Empty));

    public static readonly DependencyProperty HeaderProperty =
        DependencyProperty.Register(nameof(Header), typeof(object), typeof(NavigationView));

    public static readonly DependencyProperty SelectedItemProperty =
        DependencyProperty.Register(nameof(SelectedItem), typeof(object), typeof(NavigationView),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnSelectedChanged));

    public static readonly DependencyProperty IsBackEnabledProperty =
        DependencyProperty.Register(nameof(IsBackEnabled), typeof(bool), typeof(NavigationView),
            new PropertyMetadata(true));

    public static readonly DependencyProperty CanGoBackProperty =
        DependencyProperty.Register(nameof(CanGoBack), typeof(bool), typeof(NavigationView),
            new PropertyMetadata(false));

    public static readonly RoutedEvent SelectionChangedEvent =
        EventManager.RegisterRoutedEvent(nameof(SelectionChanged), RoutingStrategy.Bubble,
            typeof(RoutedEventHandler), typeof(NavigationView));

    public static readonly RoutedEvent BackRequestedEvent =
        EventManager.RegisterRoutedEvent(nameof(BackRequested), RoutingStrategy.Bubble,
            typeof(RoutedEventHandler), typeof(NavigationView));

    public ObservableCollection<object> MenuItems
    {
        get => (ObservableCollection<object>)GetValue(MenuItemsProperty);
        set => SetValue(MenuItemsProperty, value);
    }

    public ObservableCollection<object> FooterMenuItems
    {
        get => (ObservableCollection<object>)GetValue(FooterMenuItemsProperty);
        set => SetValue(FooterMenuItemsProperty, value);
    }

    public NavigationViewPaneDisplayMode PaneDisplayMode
    {
        get => (NavigationViewPaneDisplayMode)GetValue(PaneDisplayModeProperty);
        set => SetValue(PaneDisplayModeProperty, value);
    }

    public bool IsPaneOpen
    {
        get => (bool)GetValue(IsPaneOpenProperty);
        set => SetValue(IsPaneOpenProperty, value);
    }

    public string PaneTitle
    {
        get => (string)GetValue(PaneTitleProperty);
        set => SetValue(PaneTitleProperty, value);
    }

    public object? Header
    {
        get => GetValue(HeaderProperty);
        set => SetValue(HeaderProperty, value);
    }

    public object? SelectedItem
    {
        get => GetValue(SelectedItemProperty);
        set => SetValue(SelectedItemProperty, value);
    }

    public bool IsBackEnabled
    {
        get => (bool)GetValue(IsBackEnabledProperty);
        set => SetValue(IsBackEnabledProperty, value);
    }

    public bool CanGoBack
    {
        get => (bool)GetValue(CanGoBackProperty);
        private set => SetValue(CanGoBackProperty, value);
    }

    public event RoutedEventHandler SelectionChanged
    {
        add => AddHandler(SelectionChangedEvent, value);
        remove => RemoveHandler(SelectionChangedEvent, value);
    }

    public event RoutedEventHandler BackRequested
    {
        add => AddHandler(BackRequestedEvent, value);
        remove => RemoveHandler(BackRequestedEvent, value);
    }

    public void Navigate(Type pageType)
    {
        if (Activator.CreateInstance(pageType) is UIElement page)
            NavigateContent(page);
    }

    public void NavigateContent(object? content)
    {
        if (Content is not null)
        {
            _backStack.Push(Content);
            CanGoBack = _backStack.Count > 0;
        }

        Content = content;
    }

    public bool GoBack()
    {
        if (_backStack.Count == 0) return false;
        Content = _backStack.Pop();
        CanGoBack = _backStack.Count > 0;
        RaiseEvent(new RoutedEventArgs(BackRequestedEvent));
        return true;
    }

    public void ClearBackStack()
    {
        _backStack.Clear();
        CanGoBack = false;
    }

    public override void OnApplyTemplate()
    {
        if (GetTemplateChild("PART_PaneToggle") is System.Windows.Controls.Button oldToggle)
            oldToggle.Click -= OnPaneToggle;
        UnhookBack(GetTemplateChild("PART_BackButton") as System.Windows.Controls.Button);
        UnhookBack(GetTemplateChild("PART_BackButtonTop") as System.Windows.Controls.Button);

        base.OnApplyTemplate();

        if (GetTemplateChild("PART_PaneToggle") is System.Windows.Controls.Button toggle)
            toggle.Click += OnPaneToggle;

        _backButton = GetTemplateChild("PART_BackButton") as System.Windows.Controls.Button;
        HookBack(_backButton);
        HookBack(GetTemplateChild("PART_BackButtonTop") as System.Windows.Controls.Button);
    }

    private void HookBack(System.Windows.Controls.Button? button)
    {
        if (button is null) return;
        button.Click -= OnBackClick;
        button.Click += OnBackClick;
    }

    private void UnhookBack(System.Windows.Controls.Button? button)
    {
        if (button is null) return;
        button.Click -= OnBackClick;
    }

    private void OnPaneToggle(object sender, RoutedEventArgs e) => IsPaneOpen = !IsPaneOpen;

    private void OnBackClick(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (IsBackEnabled)
            GoBack();
    }

    private static void OnSelectedChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var nav = (NavigationView)d;
        if (e.NewValue is NavigationViewItem { TargetPageType: { } pageType })
            nav.Navigate(pageType);
        nav.RaiseEvent(new RoutedEventArgs(SelectionChangedEvent));
    }
}

/// <summary>导航项。</summary>
public class NavigationViewItem : Control, IIconControl
{
    static NavigationViewItem()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(NavigationViewItem),
            new FrameworkPropertyMetadata(typeof(NavigationViewItem)));
    }

    public static readonly DependencyProperty ContentProperty =
        DependencyProperty.Register(nameof(Content), typeof(object), typeof(NavigationViewItem));

    public static readonly DependencyProperty IconProperty =
        DependencyProperty.Register(nameof(Icon), typeof(object), typeof(NavigationViewItem));

    public static readonly DependencyProperty TargetPageTypeProperty =
        DependencyProperty.Register(nameof(TargetPageType), typeof(Type), typeof(NavigationViewItem));

    public static readonly DependencyProperty IsSelectedProperty =
        DependencyProperty.Register(nameof(IsSelected), typeof(bool), typeof(NavigationViewItem),
            new PropertyMetadata(false));

    public object? Content
    {
        get => GetValue(ContentProperty);
        set => SetValue(ContentProperty, value);
    }

    public object? Icon
    {
        get => GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }

    public Type? TargetPageType
    {
        get => (Type?)GetValue(TargetPageTypeProperty);
        set => SetValue(TargetPageTypeProperty, value);
    }

    public bool IsSelected
    {
        get => (bool)GetValue(IsSelectedProperty);
        set => SetValue(IsSelectedProperty, value);
    }

    protected override void OnMouseLeftButtonUp(System.Windows.Input.MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        var nav = FindParentNavigationView();
        if (nav is null) return;
        nav.SelectedItem = this;
        IsSelected = true;
        foreach (var item in nav.MenuItems.OfType<NavigationViewItem>().Concat(nav.FooterMenuItems.OfType<NavigationViewItem>()))
        {
            if (!ReferenceEquals(item, this))
                item.IsSelected = false;
        }
        e.Handled = true;
    }

    private NavigationView? FindParentNavigationView()
    {
        DependencyObject? current = this;
        while (current is not null)
        {
            current = System.Windows.Media.VisualTreeHelper.GetParent(current);
            if (current is NavigationView nav) return nav;
        }
        return null;
    }
}

public class NavigationViewItemHeader : Control
{
    static NavigationViewItemHeader()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(NavigationViewItemHeader),
            new FrameworkPropertyMetadata(typeof(NavigationViewItemHeader)));
    }

    public static readonly DependencyProperty ContentProperty =
        DependencyProperty.Register(nameof(Content), typeof(object), typeof(NavigationViewItemHeader));

    public object? Content
    {
        get => GetValue(ContentProperty);
        set => SetValue(ContentProperty, value);
    }
}

public class NavigationViewItemSeparator : Control
{
    static NavigationViewItemSeparator()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(NavigationViewItemSeparator),
            new FrameworkPropertyMetadata(typeof(NavigationViewItemSeparator)));
    }
}
