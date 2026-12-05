using System.Collections;
using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace FlyScreen.Ui.Controls;

/// <summary>
/// 轮播：Installer 图轮播 / VideoWall 分页导航共用。
/// ItemsSource 驱动页；可选 AutoPlay、圆点、左右箭头、悬停显隐。
/// </summary>
[TemplatePart(Name = "PART_Content", Type = typeof(ContentPresenter))]
[TemplatePart(Name = "PART_Prev", Type = typeof(ButtonBase))]
[TemplatePart(Name = "PART_Next", Type = typeof(ButtonBase))]
[TemplatePart(Name = "PART_Indicator", Type = typeof(PageIndicator))]
public class Carousel : Control
{
    static Carousel()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(Carousel),
            new FrameworkPropertyMetadata(typeof(Carousel)));
    }

    public static readonly DependencyProperty ItemsSourceProperty =
        DependencyProperty.Register(nameof(ItemsSource), typeof(IEnumerable), typeof(Carousel),
            new PropertyMetadata(null, OnItemsChanged));

    public static readonly DependencyProperty ItemTemplateProperty =
        DependencyProperty.Register(nameof(ItemTemplate), typeof(DataTemplate), typeof(Carousel),
            new PropertyMetadata(null, (_, __) => { /* refresh via selected */ }));

    public static readonly DependencyProperty SelectedIndexProperty =
        DependencyProperty.Register(nameof(SelectedIndex), typeof(int), typeof(Carousel),
            new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnSelectedChanged));

    public static readonly DependencyProperty SelectedItemProperty =
        DependencyProperty.Register(nameof(SelectedItem), typeof(object), typeof(Carousel),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));

    public static readonly DependencyProperty AutoPlayProperty =
        DependencyProperty.Register(nameof(AutoPlay), typeof(bool), typeof(Carousel),
            new PropertyMetadata(true, OnAutoPlayChanged));

    public static readonly DependencyProperty IntervalProperty =
        DependencyProperty.Register(nameof(Interval), typeof(TimeSpan), typeof(Carousel),
            new PropertyMetadata(TimeSpan.FromSeconds(3.5), OnAutoPlayChanged));

    public static readonly DependencyProperty ShowIndicatorsProperty =
        DependencyProperty.Register(nameof(ShowIndicators), typeof(bool), typeof(Carousel),
            new PropertyMetadata(true, OnChromeChanged));

    public static readonly DependencyProperty ShowNavigationProperty =
        DependencyProperty.Register(nameof(ShowNavigation), typeof(bool), typeof(Carousel),
            new PropertyMetadata(false, OnChromeChanged));

    public static readonly DependencyProperty NavigationModeProperty =
        DependencyProperty.Register(nameof(NavigationMode), typeof(CarouselNavigationMode), typeof(Carousel),
            new PropertyMetadata(CarouselNavigationMode.Always, OnChromeChanged));

    public static readonly DependencyProperty FallbackContentProperty =
        DependencyProperty.Register(nameof(FallbackContent), typeof(object), typeof(Carousel));

    public static readonly DependencyProperty CornerRadiusProperty =
        DependencyProperty.Register(nameof(CornerRadius), typeof(CornerRadius), typeof(Carousel),
            new PropertyMetadata(new CornerRadius(12)));

    public static readonly RoutedEvent SelectionChangedEvent =
        EventManager.RegisterRoutedEvent(nameof(SelectionChanged), RoutingStrategy.Bubble,
            typeof(SelectionChangedEventHandler), typeof(Carousel));

    private readonly DispatcherTimer _timer = new();
    private ContentPresenter? _content;
    private ButtonBase? _prev;
    private ButtonBase? _next;
    private PageIndicator? _indicator;
    private IList? _items;
    private bool _pointerOver;

    public Carousel()
    {
        _timer.Tick += (_, _) => Next();
        Loaded += (_, _) => RestartTimer();
        Unloaded += (_, _) => _timer.Stop();
        MouseEnter += (_, _) => { _pointerOver = true; UpdateChromeVisibility(); PauseIfHover(); };
        MouseLeave += (_, _) => { _pointerOver = false; UpdateChromeVisibility(); RestartTimer(); };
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

    public event SelectionChangedEventHandler SelectionChanged
    {
        add => AddHandler(SelectionChangedEvent, value);
        remove => RemoveHandler(SelectionChangedEvent, value);
    }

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

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        if (_prev is not null) _prev.Click -= OnPrev;
        if (_next is not null) _next.Click -= OnNext;
        if (_indicator is not null) _indicator.SelectionChanged -= OnIndicatorChanged;

        _content = GetTemplateChild("PART_Content") as ContentPresenter;
        _prev = GetTemplateChild("PART_Prev") as ButtonBase;
        _next = GetTemplateChild("PART_Next") as ButtonBase;
        _indicator = GetTemplateChild("PART_Indicator") as PageIndicator;

        if (_prev is not null) _prev.Click += OnPrev;
        if (_next is not null) _next.Click += OnNext;
        if (_indicator is not null) _indicator.SelectionChanged += OnIndicatorChanged;

        RefreshItems();
        RefreshContent();
        UpdateChromeVisibility();
    }

    private int Count => _items?.Count ?? 0;

    private void OnPrev(object sender, RoutedEventArgs e) => Previous();
    private void OnNext(object sender, RoutedEventArgs e) => Next();

    private void OnIndicatorChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_indicator is null) return;
        if (SelectedIndex != _indicator.SelectedIndex)
            SelectedIndex = _indicator.SelectedIndex;
    }

    private static void OnItemsChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var c = (Carousel)d;
        if (e.OldValue is INotifyCollectionChanged oldN)
            oldN.CollectionChanged -= c.OnCollectionChanged;
        if (e.NewValue is INotifyCollectionChanged newN)
            newN.CollectionChanged += c.OnCollectionChanged;
        c.RefreshItems();
        c.RefreshContent();
        c.RestartTimer();
    }

    private void OnCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        RefreshItems();
        RefreshContent();
        RestartTimer();
    }

    private static void OnSelectedChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var c = (Carousel)d;
        c.SyncSelectedItem();
        c.RefreshContent();
        c.RaiseEvent(new SelectionChangedEventArgs(SelectionChangedEvent, new[] { e.OldValue }, new[] { e.NewValue }));
    }

    private static void OnAutoPlayChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        => ((Carousel)d).RestartTimer();

    private static void OnChromeChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        => ((Carousel)d).UpdateChromeVisibility();

    private void RefreshItems()
    {
        _items = ItemsSource switch
        {
            IList list => list,
            IEnumerable en => en.Cast<object>().ToList(),
            _ => null
        };
        if (_indicator is not null)
        {
            _indicator.PageCount = Count;
            _indicator.SelectedIndex = Count == 0 ? 0 : Math.Clamp(SelectedIndex, 0, Count - 1);
        }

        if (Count > 0 && SelectedIndex >= Count)
            SelectedIndex = 0;
    }

    private void SyncSelectedItem()
    {
        if (_items is null || Count == 0)
        {
            SelectedItem = null;
            return;
        }

        var idx = Math.Clamp(SelectedIndex, 0, Count - 1);
        if (SelectedIndex != idx)
            SelectedIndex = idx;
        SelectedItem = _items[idx];
        if (_indicator is not null && _indicator.SelectedIndex != idx)
            _indicator.SelectedIndex = idx;
    }

    private void RefreshContent()
    {
        if (_content is null) return;
        if (Count == 0)
        {
            _content.Content = FallbackContent;
            _content.ContentTemplate = null;
            return;
        }

        SyncSelectedItem();
        _content.Content = SelectedItem;
        _content.ContentTemplate = ItemTemplate;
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
        if (_prev is not null) _prev.Visibility = navVisible ? Visibility.Visible : Visibility.Collapsed;
        if (_next is not null) _next.Visibility = navVisible ? Visibility.Visible : Visibility.Collapsed;
        if (_indicator is not null)
            _indicator.Visibility = ShowIndicators && multi ? Visibility.Visible : Visibility.Collapsed;
    }

    private void PauseIfHover()
    {
        if (NavigationMode == CarouselNavigationMode.Hover)
            _timer.Stop();
    }

    private void RestartTimer()
    {
        _timer.Stop();
        _timer.Interval = Interval <= TimeSpan.Zero ? TimeSpan.FromSeconds(3.5) : Interval;
        if (AutoPlay && Count > 1 && IsLoaded &&
            !(NavigationMode == CarouselNavigationMode.Hover && _pointerOver))
            _timer.Start();
    }
}
