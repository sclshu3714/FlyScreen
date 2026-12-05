using System.Collections;
using System.Collections.Specialized;
using FlyScreen.Ui.Appearance;
using FlyScreen.Ui.Controls;
using FlyScreen.Ui.Icons;
using Microsoft.Maui.Controls.Shapes;

namespace FlyScreen.Ui.Maui.Controls;

/// <summary>轮播：ItemsSource 驱动页；可选 AutoPlay、圆点、左右箭头、悬停显隐。</summary>
public class Carousel : Border
{
    public static readonly BindableProperty ItemsSourceProperty =
        BindableProperty.Create(nameof(ItemsSource), typeof(IEnumerable), typeof(Carousel), null,
            propertyChanged: (b, o, n) => ((Carousel)b).OnItemsChanged(o as IEnumerable, n as IEnumerable));

    public static readonly BindableProperty ItemTemplateProperty =
        BindableProperty.Create(nameof(ItemTemplate), typeof(DataTemplate), typeof(Carousel), null,
            propertyChanged: (b, _, _) => ((Carousel)b).RefreshContent());

    public static readonly BindableProperty SelectedIndexProperty =
        BindableProperty.Create(nameof(SelectedIndex), typeof(int), typeof(Carousel), 0, BindingMode.TwoWay,
            propertyChanged: (b, _, _) => ((Carousel)b).OnSelectedChanged());

    public static readonly BindableProperty SelectedItemProperty =
        BindableProperty.Create(nameof(SelectedItem), typeof(object), typeof(Carousel), null, BindingMode.TwoWay);

    public static readonly BindableProperty AutoPlayProperty =
        BindableProperty.Create(nameof(AutoPlay), typeof(bool), typeof(Carousel), true,
            propertyChanged: (b, _, _) => ((Carousel)b).RestartTimer());

    public static readonly BindableProperty IntervalProperty =
        BindableProperty.Create(nameof(Interval), typeof(TimeSpan), typeof(Carousel), TimeSpan.FromSeconds(3.5),
            propertyChanged: (b, _, _) => ((Carousel)b).RestartTimer());

    public static readonly BindableProperty ShowIndicatorsProperty =
        BindableProperty.Create(nameof(ShowIndicators), typeof(bool), typeof(Carousel), true,
            propertyChanged: (b, _, _) => ((Carousel)b).UpdateChromeVisibility());

    public static readonly BindableProperty ShowNavigationProperty =
        BindableProperty.Create(nameof(ShowNavigation), typeof(bool), typeof(Carousel), false,
            propertyChanged: (b, _, _) => ((Carousel)b).UpdateChromeVisibility());

    public static readonly BindableProperty NavigationModeProperty =
        BindableProperty.Create(nameof(NavigationMode), typeof(CarouselNavigationMode), typeof(Carousel),
            CarouselNavigationMode.Always, propertyChanged: (b, _, _) => ((Carousel)b).UpdateChromeVisibility());

    public static readonly BindableProperty FallbackContentProperty =
        BindableProperty.Create(nameof(FallbackContent), typeof(object), typeof(Carousel), null,
            propertyChanged: (b, _, _) => ((Carousel)b).RefreshContent());

    public static readonly BindableProperty CornerRadiusProperty =
        BindableProperty.Create(nameof(CornerRadius), typeof(CornerRadius), typeof(Carousel), new CornerRadius(12),
            propertyChanged: (b, _, n) => FlyVisuals.SetCornerRadius((Border)b, (CornerRadius)n));

    private readonly ContentView _contentHost = new() { HorizontalOptions = LayoutOptions.Fill, VerticalOptions = LayoutOptions.Fill };
    private readonly Button _prev;
    private readonly Button _next;
    private readonly PageIndicator _indicator = new() { Margin = new Thickness(0, 0, 0, 16) };
    private IDispatcherTimer? _timer;
    private IList? _items;
    private bool _pointerOver;
    private bool _loaded;

    public Carousel()
    {
        StrokeThickness = 0;
        var grid = new Grid();
        grid.Add(_contentHost, 0, 0);
        _prev = CreateNav(Symbol.ChevronLeft, isLeft: true, () => Previous());
        _next = CreateNav(Symbol.ChevronRight, isLeft: false, () => Next());
        grid.Add(_prev, 0, 0);
        grid.Add(_next, 0, 0);
        grid.Add(_indicator, 0, 0);
        Content = grid;
        _indicator.SelectionChanged += (_, _) =>
        {
            if (SelectedIndex != _indicator.SelectedIndex)
                SelectedIndex = _indicator.SelectedIndex;
        };

        var pointer = new PointerGestureRecognizer();
        pointer.PointerEntered += (_, _) => { _pointerOver = true; UpdateChromeVisibility(); PauseIfHover(); };
        pointer.PointerExited += (_, _) => { _pointerOver = false; UpdateChromeVisibility(); RestartTimer(); };
        GestureRecognizers.Add(pointer);
        Loaded += (_, _) => { _loaded = true; RestartTimer(); };
        Unloaded += (_, _) => _timer?.Stop();
        FlyVisuals.TrackTheme(this, ApplyChrome);
        ApplyChrome();
    }

    public IEnumerable? ItemsSource
    {
        get => (IEnumerable?)GetValue(ItemsSourceProperty);
        set => SetValue(ItemsSourceProperty, value);
    }

    public DataTemplate? ItemTemplate
    {
        get => (DataTemplate?)GetValue(ItemTemplateProperty);
        set => SetValue(ItemTemplateProperty, value);
    }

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

    public bool AutoPlay
    {
        get => (bool)GetValue(AutoPlayProperty);
        set => SetValue(AutoPlayProperty, value);
    }

    public TimeSpan Interval
    {
        get => (TimeSpan)GetValue(IntervalProperty);
        set => SetValue(IntervalProperty, value);
    }

    public bool ShowIndicators
    {
        get => (bool)GetValue(ShowIndicatorsProperty);
        set => SetValue(ShowIndicatorsProperty, value);
    }

    public bool ShowNavigation
    {
        get => (bool)GetValue(ShowNavigationProperty);
        set => SetValue(ShowNavigationProperty, value);
    }

    public CarouselNavigationMode NavigationMode
    {
        get => (CarouselNavigationMode)GetValue(NavigationModeProperty);
        set => SetValue(NavigationModeProperty, value);
    }

    public object? FallbackContent
    {
        get => GetValue(FallbackContentProperty);
        set => SetValue(FallbackContentProperty, value);
    }

    public CornerRadius CornerRadius
    {
        get => (CornerRadius)GetValue(CornerRadiusProperty);
        set => SetValue(CornerRadiusProperty, value);
    }

    public event EventHandler? SelectionChanged;

    public void Next()
    {
        var count = Count;
        if (count <= 0) return;
        SelectedIndex = (SelectedIndex + 1) % count;
    }

    public void Previous()
    {
        var count = Count;
        if (count <= 0) return;
        SelectedIndex = (SelectedIndex - 1 + count) % count;
    }

    private int Count => _items?.Count ?? 0;

    private static Button CreateNav(Symbol symbol, bool isLeft, Action onClick)
    {
        var btn = new Button
        {
            Appearance = ControlAppearance.Transparent,
            Icon = symbol,
            WidthRequest = 36,
            HeightRequest = 36,
            Padding = new Thickness(0),
            CornerRadius = new CornerRadius(18),
            HorizontalOptions = isLeft ? LayoutOptions.Start : LayoutOptions.End,
            VerticalOptions = LayoutOptions.Center,
            Margin = isLeft ? new Thickness(10, 0, 0, 0) : new Thickness(0, 0, 10, 0),
            BackgroundColor = Color.FromArgb("#99000000")
        };
        btn.SetContentForegroundOverride(Colors.White);
        btn.Clicked += (_, _) => onClick();
        return btn;
    }

    private void OnItemsChanged(IEnumerable? oldValue, IEnumerable? newValue)
    {
        if (oldValue is INotifyCollectionChanged oldN)
            oldN.CollectionChanged -= OnCollectionChanged;
        if (newValue is INotifyCollectionChanged newN)
            newN.CollectionChanged += OnCollectionChanged;
        RefreshItems();
        RefreshContent();
        RestartTimer();
    }

    private void OnCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        RefreshItems();
        RefreshContent();
        RestartTimer();
    }

    private void OnSelectedChanged()
    {
        SyncSelectedItem();
        RefreshContent();
        SelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    private void RefreshItems()
    {
        _items = ItemsSource switch
        {
            IList list => list,
            IEnumerable en => en.Cast<object>().ToList(),
            _ => null
        };
        _indicator.PageCount = Count;
        _indicator.SelectedIndex = Count == 0 ? 0 : Math.Clamp(SelectedIndex, 0, Count - 1);
        if (Count > 0 && SelectedIndex >= Count)
            SelectedIndex = 0;
        UpdateChromeVisibility();
    }

    private void SyncSelectedItem()
    {
        if (_items is null || Count == 0)
        {
            SetValue(SelectedItemProperty, null);
            return;
        }

        var idx = Math.Clamp(SelectedIndex, 0, Count - 1);
        if (SelectedIndex != idx)
            SelectedIndex = idx;
        SetValue(SelectedItemProperty, _items[idx]);
        if (_indicator.SelectedIndex != idx)
            _indicator.SelectedIndex = idx;
    }

    private void RefreshContent()
    {
        if (Count == 0)
        {
            _contentHost.Content = FlyVisuals.ToView(FallbackContent);
            return;
        }

        SyncSelectedItem();
        if (ItemTemplate is not null && SelectedItem is not null)
        {
            var view = ItemTemplate.CreateContent() as View;
            if (view is not null)
            {
                view.BindingContext = SelectedItem;
                _contentHost.Content = view;
                return;
            }
        }

        _contentHost.Content = FlyVisuals.ToView(SelectedItem);
    }

    private void UpdateChromeVisibility()
    {
        var multi = Count > 1;
        var navVisible = ShowNavigation && multi && NavigationMode switch
        {
            CarouselNavigationMode.Never => false,
            CarouselNavigationMode.Hover => _pointerOver,
            _ => true
        };
        _prev.IsVisible = _next.IsVisible = navVisible;
        _indicator.IsVisible = ShowIndicators && multi;
    }

    private void PauseIfHover()
    {
        if (NavigationMode == CarouselNavigationMode.Hover)
            _timer?.Stop();
    }

    private void RestartTimer()
    {
        _timer?.Stop();
        if (!AutoPlay || Count <= 1 || !_loaded ||
            NavigationMode == CarouselNavigationMode.Hover && _pointerOver)
            return;

        var dispatcher = Dispatcher ?? Application.Current?.Dispatcher;
        if (dispatcher is null) return;
        _timer = dispatcher.CreateTimer();
        _timer.Interval = Interval <= TimeSpan.Zero ? TimeSpan.FromSeconds(3.5) : Interval;
        _timer.IsRepeating = true;
        _timer.Tick += (_, _) => Next();
        _timer.Start();
    }

    private void ApplyChrome()
    {
        BackgroundColor = ThemeColors.Get("CardBackground", ThemeColors.Get("CardBg", Colors.White));
        FlyVisuals.SetCornerRadius(this, CornerRadius);
    }
}