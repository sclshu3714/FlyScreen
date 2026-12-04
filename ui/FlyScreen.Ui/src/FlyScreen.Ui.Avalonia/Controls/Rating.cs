using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Metadata;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using AvaPath = Avalonia.Controls.Shapes.Path;

namespace FlyScreen.Ui.Avalonia.Controls;

/// <summary>ThumbRate 状态，对标 WPF。</summary>
public enum ThumbRateState
{
    None,
    Liked,
    Disliked
}

/// <summary>赞/踩评价，对标 WPF ThumbRate（State 默认双向绑定）。</summary>
[TemplatePart("PART_LikeButton", typeof(global::Avalonia.Controls.Button))]
[TemplatePart("PART_DislikeButton", typeof(global::Avalonia.Controls.Button))]
[PseudoClasses(":liked", ":disliked")]
public class ThumbRate : TemplatedControl
{
    public static readonly StyledProperty<ThumbRateState> StateProperty =
        AvaloniaProperty.Register<ThumbRate, ThumbRateState>(nameof(State), defaultBindingMode: BindingMode.TwoWay);

    public static readonly RoutedEvent<RoutedEventArgs> StateChangedEvent =
        RoutedEvent.Register<ThumbRate, RoutedEventArgs>(nameof(StateChanged), RoutingStrategies.Bubble);

    private global::Avalonia.Controls.Button? _likeButton;
    private global::Avalonia.Controls.Button? _dislikeButton;

    public ThumbRateState State
    {
        get => GetValue(StateProperty);
        set => SetValue(StateProperty, value);
    }

    public event EventHandler<RoutedEventArgs>? StateChanged
    {
        add => AddHandler(StateChangedEvent, value);
        remove => RemoveHandler(StateChangedEvent, value);
    }

    public void Like() => Toggle(ThumbRateState.Liked);

    public void Dislike() => Toggle(ThumbRateState.Disliked);

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        if (_likeButton is not null) _likeButton.Click -= OnLikeClick;
        if (_dislikeButton is not null) _dislikeButton.Click -= OnDislikeClick;

        base.OnApplyTemplate(e);
        _likeButton = e.NameScope.Find<global::Avalonia.Controls.Button>("PART_LikeButton");
        _dislikeButton = e.NameScope.Find<global::Avalonia.Controls.Button>("PART_DislikeButton");
        if (_likeButton is not null) _likeButton.Click += OnLikeClick;
        if (_dislikeButton is not null) _dislikeButton.Click += OnDislikeClick;
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != StateProperty) return;
        PseudoClasses.Set(":liked", State == ThumbRateState.Liked);
        PseudoClasses.Set(":disliked", State == ThumbRateState.Disliked);
        RaiseEvent(new RoutedEventArgs(StateChangedEvent, this));
    }

    private void OnLikeClick(object? sender, RoutedEventArgs e) => Like();

    private void OnDislikeClick(object? sender, RoutedEventArgs e) => Dislike();

    private void Toggle(ThumbRateState target) =>
        SetCurrentValue(StateProperty, State == target ? ThumbRateState.None : target);
}

/// <summary>
/// 星级评分，对标 WPF RatingControl。
/// 扩展：可配置星数 <see cref="MaxRating"/>；半星可选；<see cref="IsReadOnly"/>。
/// </summary>
[TemplatePart("PART_Stars", typeof(Panel))]
public class RatingControl : TemplatedControl
{
    private const string StarData = "M12,2 L15,9 L22,9 L17,14 L19,21 L12,17 L5,21 L7,14 L2,9 L9,9 Z";

    public static readonly StyledProperty<double> ValueProperty =
        AvaloniaProperty.Register<RatingControl, double>(nameof(Value),
            defaultBindingMode: BindingMode.TwoWay, coerce: CoerceValue);

    public static readonly StyledProperty<int> MaxRatingProperty =
        AvaloniaProperty.Register<RatingControl, int>(nameof(MaxRating), 5);

    public static readonly StyledProperty<bool> HalfStarEnabledProperty =
        AvaloniaProperty.Register<RatingControl, bool>(nameof(HalfStarEnabled), true);

    public static readonly StyledProperty<bool> IsReadOnlyProperty =
        AvaloniaProperty.Register<RatingControl, bool>(nameof(IsReadOnly));

    public static readonly RoutedEvent<RoutedEventArgs> ValueChangedEvent =
        RoutedEvent.Register<RatingControl, RoutedEventArgs>(nameof(ValueChanged), RoutingStrategies.Bubble);

    private Panel? _starsHost;
    private bool _pointerDown;

    public double Value
    {
        get => GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    public int MaxRating
    {
        get => GetValue(MaxRatingProperty);
        set => SetValue(MaxRatingProperty, value);
    }

    public bool HalfStarEnabled
    {
        get => GetValue(HalfStarEnabledProperty);
        set => SetValue(HalfStarEnabledProperty, value);
    }

    public bool IsReadOnly
    {
        get => GetValue(IsReadOnlyProperty);
        set => SetValue(IsReadOnlyProperty, value);
    }

    public event EventHandler<RoutedEventArgs>? ValueChanged
    {
        add => AddHandler(ValueChangedEvent, value);
        remove => RemoveHandler(ValueChangedEvent, value);
    }

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);
        _starsHost = e.NameScope.Find<Panel>("PART_Stars");
        RebuildStars();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == MaxRatingProperty)
        {
            CoerceValue(ValueProperty);
            RebuildStars();
        }
        else if (change.Property == ValueProperty)
        {
            UpdateStars();
            RaiseEvent(new RoutedEventArgs(ValueChangedEvent, this));
        }
        else if (change.Property == HalfStarEnabledProperty)
        {
            UpdateStars();
        }
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (IsReadOnly || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        _pointerDown = true;
        e.Pointer.Capture(this);
        ApplyFromPointer(e);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_pointerDown && !IsReadOnly)
            ApplyFromPointer(e);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (!_pointerDown) return;
        _pointerDown = false;
        e.Pointer.Capture(null);
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        _pointerDown = false;
    }

    private void ApplyFromPointer(PointerEventArgs e)
    {
        if (_starsHost is null || _starsHost.Children.Count == 0) return;
        var max = Math.Max(1, MaxRating);
        var starWidth = _starsHost.Bounds.Width / max;
        if (starWidth <= 0) return;
        var raw = Math.Clamp(e.GetPosition(_starsHost).X / starWidth, 0, max);
        var value = HalfStarEnabled
            ? Math.Round(raw * 2, MidpointRounding.AwayFromZero) / 2.0
            : Math.Ceiling(raw);
        SetCurrentValue(ValueProperty, value);
    }

    private void RebuildStars()
    {
        if (_starsHost is null) return;
        foreach (var child in _starsHost.Children)
            (child.Tag as IDisposable)?.Dispose();
        _starsHost.Children.Clear();

        var max = Math.Max(1, MaxRating);
        for (var i = 0; i < max; i++)
        {
            var star = new AvaPath
            {
                Data = Geometry.Parse(StarData),
                Width = 22,
                Height = 22,
                Stretch = Stretch.Uniform,
                Margin = new Thickness(2, 0),
                StrokeThickness = 1
            };
            star.Bind(Shape.StrokeProperty, star.GetResourceObservable("StrokeSecondaryBrush"));
            _starsHost.Children.Add(star);
        }

        UpdateStars();
    }

    private void UpdateStars()
    {
        if (_starsHost is null) return;
        for (var i = 0; i < _starsHost.Children.Count; i++)
        {
            if (_starsHost.Children[i] is not AvaPath star) continue;
            var threshold = i + 1;
            // 半星与 WPF 一致：简化为实心强调
            var filled = Value >= threshold || (HalfStarEnabled && Value >= threshold - 0.5);
            (star.Tag as IDisposable)?.Dispose();
            star.Tag = star.Bind(Shape.FillProperty,
                star.GetResourceObservable(filled ? "AccentBrush" : "ControlFillBrush"));
        }
    }

    private static double CoerceValue(AvaloniaObject sender, double value)
    {
        var max = Math.Max(1, ((RatingControl)sender).MaxRating);
        return double.IsNaN(value) ? 0 : Math.Clamp(value, 0, max);
    }
}
