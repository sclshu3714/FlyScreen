using System.Collections;
using System.Collections.Specialized;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using FlyScreen.Ui.Appearance;
using FlyScreen.Ui.Controls;
using FlyScreen.Ui.Icons;

namespace FlyScreen.Ui.Avalonia.Controls;

/// <summary>轮播：ItemsSource 驱动页；可选 AutoPlay、圆点、左右箭头、悬停显隐。</summary>
public class Carousel : Border
{
    public static readonly StyledProperty<IEnumerable?> ItemsSourceProperty =
        AvaloniaProperty.Register<Carousel, IEnumerable?>(nameof(ItemsSource));

    public static readonly StyledProperty<IDataTemplate?> ItemTemplateProperty =
        AvaloniaProperty.Register<Carousel, IDataTemplate?>(nameof(ItemTemplate));

    public static readonly StyledProperty<int> SelectedIndexProperty =
        AvaloniaProperty.Register<Carousel, int>(nameof(SelectedIndex), defaultBindingMode: global::Avalonia.Data.BindingMode.TwoWay);

    public static readonly StyledProperty<object?> SelectedItemProperty =
        AvaloniaProperty.Register<Carousel, object?>(nameof(SelectedItem), defaultBindingMode: global::Avalonia.Data.BindingMode.TwoWay);

    public static readonly StyledProperty<bool> AutoPlayProperty =
        AvaloniaProperty.Register<Carousel, bool>(nameof(AutoPlay), true);

    public static readonly StyledProperty<TimeSpan> IntervalProperty =
        AvaloniaProperty.Register<Carousel, TimeSpan>(nameof(Interval), TimeSpan.FromSeconds(3.5));

    public static readonly StyledProperty<bool> ShowIndicatorsProperty =
        AvaloniaProperty.Register<Carousel, bool>(nameof(ShowIndicators), true);

    public static readonly StyledProperty<bool> ShowNavigationProperty =
        AvaloniaProperty.Register<Carousel, bool>(nameof(ShowNavigation), false);

    public static readonly StyledProperty<CarouselNavigationMode> NavigationModeProperty =
        AvaloniaProperty.Register<Carousel, CarouselNavigationMode>(nameof(NavigationMode), CarouselNavigationMode.Always);

    public static readonly StyledProperty<object?> FallbackContentProperty =
        AvaloniaProperty.Register<Carousel, object?>(nameof(FallbackContent));

    private readonly ContentPresenter _contentHost = new() { HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch };
    private readonly Button _prev;
    private readonly Button _next;
    private readonly PageIndicator _indicator = new() { Margin = new Thickness(0, 0, 0, 16) };
    private readonly DispatcherTimer _timer = new();
    private IList? _items;
    private bool _pointerOver;
    private bool _attached;

    public Carousel()
    {
        ClipToBounds = true;
        BorderThickness = new Thickness(0);
        CornerRadius = new CornerRadius(12);
        var grid = new Grid();
        grid.Children.Add(_contentHost);
        _prev = CreateNav(Symbol.ChevronLeft, true);
        _next = CreateNav(Symbol.ChevronRight, false);
        grid.Children.Add(_prev);
        grid.Children.Add(_next);
        grid.Children.Add(_indicator);
        Child = grid;
        _indicator.SelectionChanged += (_, _) =>
        {
            if (SelectedIndex != _indicator.SelectedIndex)
                SelectedIndex = _indicator.SelectedIndex;
        };
        _timer.Tick += (_, _) => Next();
        PointerEntered += (_, _) => { _pointerOver = true; UpdateChromeVisibility(); PauseIfHover(); };
        PointerExited += (_, _) => { _pointerOver = false; UpdateChromeVisibility(); RestartTimer(); };
        AttachedToVisualTree += (_, _) => { _attached = true; RestartTimer(); };
        DetachedFromVisualTree += (_, _) => { _attached = false; _timer.Stop(); };
        FlyTheme.Track(this, ApplyChrome);
    }

    public IEnumerable? ItemsSource
    {
        get => GetValue(ItemsSourceProperty);
        set => SetValue(ItemsSourceProperty, value);
    }

    public IDataTemplate? ItemTemplate
    {
        get => GetValue(ItemTemplateProperty);
        set => SetValue(ItemTemplateProperty, value);
    }

    public int SelectedIndex
    {
        get => GetValue(SelectedIndexProperty);
        set => SetValue(SelectedIndexProperty, value);
    }

    public object? SelectedItem
    {
        get => GetValue(SelectedItemProperty);
        set => SetValue(SelectedItemProperty, value);
    }

    public bool AutoPlay
    {
        get => GetValue(AutoPlayProperty);
        set => SetValue(AutoPlayProperty, value);
    }

    public TimeSpan Interval
    {
        get => GetValue(IntervalProperty);
        set => SetValue(IntervalProperty, value);
    }

    public bool ShowIndicators
    {
        get => GetValue(ShowIndicatorsProperty);
        set => SetValue(ShowIndicatorsProperty, value);
    }

    public bool ShowNavigation
    {
        get => GetValue(ShowNavigationProperty);
        set => SetValue(ShowNavigationProperty, value);
    }

    public CarouselNavigationMode NavigationMode
    {
        get => GetValue(NavigationModeProperty);
        set => SetValue(NavigationModeProperty, value);
    }

    public object? FallbackContent
    {
        get => GetValue(FallbackContentProperty);
        set => SetValue(FallbackContentProperty, value);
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

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ItemsSourceProperty)
        {
            if (change.OldValue is INotifyCollectionChanged oldN)
                oldN.CollectionChanged -= OnCollectionChanged;
            if (change.NewValue is INotifyCollectionChanged newN)
                newN.CollectionChanged += OnCollectionChanged;
            RefreshItems();
            RefreshContent();
            RestartTimer();
        }
        else if (change.Property == SelectedIndexProperty)
        {
            SyncSelectedItem();
            RefreshContent();
            SelectionChanged?.Invoke(this, EventArgs.Empty);
        }
        else if (change.Property == ItemTemplateProperty || change.Property == FallbackContentProperty)
            RefreshContent();
        else if (change.Property == AutoPlayProperty || change.Property == IntervalProperty)
            RestartTimer();
        else if (change.Property == ShowIndicatorsProperty || change.Property == ShowNavigationProperty || change.Property == NavigationModeProperty)
            UpdateChromeVisibility();
    }

    private int Count => _items?.Count ?? 0;

    private Button CreateNav(Symbol symbol, bool isLeft)
    {
        var btn = new Button
        {
            Appearance = ControlAppearance.Transparent,
            Icon = symbol,
            Width = 36,
            Height = 36,
            Padding = new Thickness(0),
            CornerRadius = new CornerRadius(18),
            HorizontalAlignment = isLeft ? HorizontalAlignment.Left : HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = isLeft ? new Thickness(10, 0, 0, 0) : new Thickness(0, 0, 10, 0),
            Background = new SolidColorBrush(Color.FromArgb(0x99, 0, 0, 0)),
            Foreground = Brushes.White,
            ZIndex = 2
        };
        btn.Click += (_, _) => { if (isLeft) Previous(); else Next(); };
        return btn;
    }

    private void OnCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        RefreshItems();
        RefreshContent();
        RestartTimer();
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
            SetCurrentValue(SelectedItemProperty, null);
            return;
        }

        var idx = Math.Clamp(SelectedIndex, 0, Count - 1);
        if (SelectedIndex != idx)
            SelectedIndex = idx;
        SetCurrentValue(SelectedItemProperty, _items[idx]);
        if (_indicator.SelectedIndex != idx)
            _indicator.SelectedIndex = idx;
    }

    private void RefreshContent()
    {
        if (Count == 0)
        {
            _contentHost.Content = FallbackContent;
            _contentHost.ContentTemplate = null;
            return;
        }

        SyncSelectedItem();
        _contentHost.Content = SelectedItem;
        _contentHost.ContentTemplate = ItemTemplate;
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
            _timer.Stop();
    }

    private void RestartTimer()
    {
        _timer.Stop();
        if (!AutoPlay || Count <= 1 || !_attached ||
            NavigationMode == CarouselNavigationMode.Hover && _pointerOver)
            return;
        _timer.Interval = Interval <= TimeSpan.Zero ? TimeSpan.FromSeconds(3.5) : Interval;
        _timer.Start();
    }

    private void ApplyChrome()
    {
        Background = Brush("CardBackgroundBrush") ?? Brush("CardBg") ?? Brushes.White;
    }

    private IBrush? Brush(string key) =>
        global::Avalonia.Application.Current?.TryGetResource(key, ActualThemeVariant, out var r) == true ? r as IBrush : null;
}