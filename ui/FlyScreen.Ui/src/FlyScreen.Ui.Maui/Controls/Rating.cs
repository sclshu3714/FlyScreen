using Microsoft.Maui.Controls.Shapes;
using MauiPath = Microsoft.Maui.Controls.Shapes.Path;

namespace FlyScreen.Ui.Maui.Controls;

/// <summary>ThumbRate 状态，对标 WPF。</summary>
public enum ThumbRateState
{
    None,
    Liked,
    Disliked
}

/// <summary>赞/踩评价，对标 WPF ThumbRate（State 默认双向绑定）。</summary>
public class ThumbRate : ContentView
{
    private const string ThumbUpData =
        "M2,10 L2,18 L6,18 L6,10 Z M7,18 L16,18 C17.5,18 18,16.5 17.5,15 L15,8 C14.5,6.5 13,6 12,6 L9,6 L9,10 L12.5,10 L14,15 L7,15 Z M9,2 L9,6 L12,6 C12.5,3.5 11,2 9,2 Z";

    private const string ThumbDownData =
        "M2,6 L2,14 L6,14 L6,6 Z M7,6 L16,6 C17.5,6 18,7.5 17.5,9 L15,16 C14.5,17.5 13,18 12,18 L9,18 L9,14 L12.5,14 L14,9 L7,9 Z M9,22 L9,18 L12,18 C12.5,20.5 11,22 9,22 Z";

    public static readonly BindableProperty StateProperty =
        BindableProperty.Create(nameof(State), typeof(ThumbRateState), typeof(ThumbRate), ThumbRateState.None,
            BindingMode.TwoWay, propertyChanged: (b, _, _) => ((ThumbRate)b).OnStateChanged());

    private readonly MauiPath _likePath = CreateGlyph(ThumbUpData);
    private readonly MauiPath _dislikePath = CreateGlyph(ThumbDownData);

    public ThumbRate()
    {
        HorizontalOptions = LayoutOptions.Start;
        Content = new HorizontalStackLayout
        {
            Children =
            {
                CreateButton(_likePath, Like),
                CreateButton(_dislikePath, Dislike)
            }
        };
        FlyVisuals.TrackTheme(this, ApplyColors);
    }

    public event EventHandler? StateChanged;

    public ThumbRateState State
    {
        get => (ThumbRateState)GetValue(StateProperty);
        set => SetValue(StateProperty, value);
    }

    public void Like() => Toggle(ThumbRateState.Liked);

    public void Dislike() => Toggle(ThumbRateState.Disliked);

    private void Toggle(ThumbRateState target) =>
        State = State == target ? ThumbRateState.None : target;

    private void OnStateChanged()
    {
        ApplyColors();
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    private void ApplyColors()
    {
        if (_likePath is null) return;
        var idle = ThemeColors.Get("TextSecondary", Colors.Gray);
        _likePath.Fill = State == ThumbRateState.Liked ? ThemeColors.Get("Accent", Colors.DodgerBlue) : idle;
        _dislikePath.Fill = State == ThumbRateState.Disliked ? ThemeColors.Get("Danger", Colors.Red) : idle;
    }

    private static MauiPath CreateGlyph(string data) => new()
    {
        Data = (Geometry?)new PathGeometryConverter().ConvertFromInvariantString(data),
        Aspect = Stretch.Uniform,
        WidthRequest = 18,
        HeightRequest = 18,
        HorizontalOptions = LayoutOptions.Center,
        VerticalOptions = LayoutOptions.Center
    };

    private View CreateButton(MauiPath glyph, Action onTap)
    {
        var host = new Border
        {
            StrokeThickness = 0,
            WidthRequest = 36,
            HeightRequest = 36,
            BackgroundColor = Colors.Transparent,
            StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(4) },
            Content = glyph
        };
        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) => { if (IsEnabled) onTap(); };
        host.GestureRecognizers.Add(tap);
        var pointer = new PointerGestureRecognizer();
        pointer.PointerEntered += (_, _) => host.BackgroundColor = ThemeColors.Get("ControlFillHover", Colors.Transparent);
        pointer.PointerExited += (_, _) => host.BackgroundColor = Colors.Transparent;
        host.GestureRecognizers.Add(pointer);
        return host;
    }
}

/// <summary>
/// 星级评分，对标 WPF RatingControl。
/// 扩展：可配置星数 <see cref="MaxRating"/>；半星可选（点击星左半）；<see cref="IsReadOnly"/>。
/// </summary>
public class RatingControl : ContentView
{
    private const string StarData = "M12,2 L15,9 L22,9 L17,14 L19,21 L12,17 L5,21 L7,14 L2,9 L9,9 Z";

    public static readonly BindableProperty ValueProperty =
        BindableProperty.Create(nameof(Value), typeof(double), typeof(RatingControl), 0d, BindingMode.TwoWay,
            coerceValue: (b, v) => Math.Clamp(double.IsNaN((double)v) ? 0 : (double)v, 0, Math.Max(1, ((RatingControl)b).MaxRating)),
            propertyChanged: (b, _, _) => ((RatingControl)b).OnValueChanged());

    public static readonly BindableProperty MaxRatingProperty =
        BindableProperty.Create(nameof(MaxRating), typeof(int), typeof(RatingControl), 5,
            propertyChanged: (b, _, _) => ((RatingControl)b).OnMaxRatingChanged());

    public static readonly BindableProperty HalfStarEnabledProperty =
        BindableProperty.Create(nameof(HalfStarEnabled), typeof(bool), typeof(RatingControl), true,
            propertyChanged: (b, _, _) => ((RatingControl)b).UpdateStars());

    public static readonly BindableProperty IsReadOnlyProperty =
        BindableProperty.Create(nameof(IsReadOnly), typeof(bool), typeof(RatingControl), false);

    private readonly HorizontalStackLayout _stars = new();

    public RatingControl()
    {
        HorizontalOptions = LayoutOptions.Start;
        Content = _stars;
        RebuildStars();
        FlyVisuals.TrackTheme(this, UpdateStars);
    }

    public event EventHandler? ValueChanged;

    public double Value
    {
        get => (double)GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    public int MaxRating
    {
        get => (int)GetValue(MaxRatingProperty);
        set => SetValue(MaxRatingProperty, value);
    }

    public bool HalfStarEnabled
    {
        get => (bool)GetValue(HalfStarEnabledProperty);
        set => SetValue(HalfStarEnabledProperty, value);
    }

    public bool IsReadOnly
    {
        get => (bool)GetValue(IsReadOnlyProperty);
        set => SetValue(IsReadOnlyProperty, value);
    }

    protected override void OnPropertyChanged(string? propertyName = null)
    {
        base.OnPropertyChanged(propertyName);
        if (propertyName == nameof(IsEnabled))
            Opacity = IsEnabled ? 1 : 0.45;
    }

    private void OnValueChanged()
    {
        UpdateStars();
        ValueChanged?.Invoke(this, EventArgs.Empty);
    }

    private void OnMaxRatingChanged()
    {
        RebuildStars();
        CoerceValue(ValueProperty);
    }

    private void RebuildStars()
    {
        if (_stars is null) return;
        _stars.Children.Clear();
        var max = Math.Max(1, MaxRating);
        for (var i = 0; i < max; i++)
        {
            var star = new MauiPath
            {
                Data = (Geometry?)new PathGeometryConverter().ConvertFromInvariantString(StarData),
                Aspect = Stretch.Uniform,
                WidthRequest = 22,
                HeightRequest = 22,
                Margin = new Thickness(2, 0),
                StrokeThickness = 1
            };
            var index = i;
            var tap = new TapGestureRecognizer();
            tap.Tapped += (_, e) => OnStarTapped(star, index, e);
            star.GestureRecognizers.Add(tap);
            _stars.Children.Add(star);
        }

        UpdateStars();
    }

    private void OnStarTapped(MauiPath star, int index, TappedEventArgs e)
    {
        if (IsReadOnly || !IsEnabled) return;
        var x = e.GetPosition(star)?.X;
        var half = HalfStarEnabled && x is { } px && star.Width > 0 && px < star.Width / 2;
        Value = index + (half ? 0.5 : 1);
    }

    private void UpdateStars()
    {
        if (_stars is null) return;
        var accent = ThemeColors.Get("Accent", Colors.DodgerBlue);
        var empty = ThemeColors.Get("ControlFill", Colors.LightGray);
        var stroke = ThemeColors.Get("StrokeSecondary", Colors.Gray);
        for (var i = 0; i < _stars.Children.Count; i++)
        {
            if (_stars.Children[i] is not MauiPath star) continue;
            var threshold = i + 1;
            // 半星与 WPF 一致：简化为实心强调
            var filled = Value >= threshold || (HalfStarEnabled && Value >= threshold - 0.5);
            star.Fill = filled ? accent : empty;
            star.Stroke = stroke;
        }
    }
}
