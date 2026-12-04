using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace FlyScreen.Ui.Controls;

/// <summary>
/// 星级评分，对标 WPF-UI RatingControl。
/// 扩展：可配置星数 <see cref="MaxRating"/>（上游固定感更强）；半星可选。
/// </summary>
[TemplatePart(Name = "PART_Stars", Type = typeof(Panel))]
public class RatingControl : Control
{
    private Panel? _starsHost;
    private bool _pointerDown;

    static RatingControl()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(RatingControl),
            new FrameworkPropertyMetadata(typeof(RatingControl)));
    }

    public static readonly DependencyProperty ValueProperty =
        DependencyProperty.Register(nameof(Value), typeof(double), typeof(RatingControl),
            new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnValueChanged));

    public static readonly DependencyProperty MaxRatingProperty =
        DependencyProperty.Register(nameof(MaxRating), typeof(int), typeof(RatingControl),
            new FrameworkPropertyMetadata(5, OnMaxRatingChanged));

    public static readonly DependencyProperty HalfStarEnabledProperty =
        DependencyProperty.Register(nameof(HalfStarEnabled), typeof(bool), typeof(RatingControl),
            new PropertyMetadata(true, (_, __) => { }));

    public static readonly DependencyProperty IsReadOnlyProperty =
        DependencyProperty.Register(nameof(IsReadOnly), typeof(bool), typeof(RatingControl),
            new PropertyMetadata(false));

    public static readonly RoutedEvent ValueChangedEvent =
        EventManager.RegisterRoutedEvent(nameof(ValueChanged), RoutingStrategy.Bubble, typeof(RoutedEventHandler), typeof(RatingControl));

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

    /// <summary>扩展：只读展示。</summary>
    public bool IsReadOnly
    {
        get => (bool)GetValue(IsReadOnlyProperty);
        set => SetValue(IsReadOnlyProperty, value);
    }

    public event RoutedEventHandler ValueChanged
    {
        add => AddHandler(ValueChangedEvent, value);
        remove => RemoveHandler(ValueChangedEvent, value);
    }

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        _starsHost = GetTemplateChild("PART_Stars") as Panel;
        RebuildStars();
        UpdateStars();
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (IsReadOnly) return;
        _pointerDown = true;
        CaptureMouse();
        ApplyFromPosition(e.GetPosition(this));
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!_pointerDown || IsReadOnly) return;
        ApplyFromPosition(e.GetPosition(this));
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (!_pointerDown) return;
        _pointerDown = false;
        ReleaseMouseCapture();
    }

    private void ApplyFromPosition(Point p)
    {
        if (_starsHost is null || _starsHost.Children.Count == 0) return;
        var starWidth = ActualWidth / MaxRating;
        if (starWidth <= 0) return;
        var raw = Math.Clamp(p.X / starWidth, 0, MaxRating);
        double value;
        if (HalfStarEnabled)
            value = Math.Round(raw * 2, MidpointRounding.AwayFromZero) / 2.0;
        else
            value = Math.Ceiling(raw);
        SetCurrentValue(ValueProperty, Math.Clamp(value, 0, MaxRating));
    }

    private void RebuildStars()
    {
        if (_starsHost is null) return;
        _starsHost.Children.Clear();
        var max = Math.Max(1, MaxRating);
        for (var i = 0; i < max; i++)
        {
            var path = new Path
            {
                Data = Geometry.Parse("M12,2 L15,9 L22,9 L17,14 L19,21 L12,17 L5,21 L7,14 L2,9 L9,9 Z"),
                Width = 22,
                Height = 22,
                Stretch = Stretch.Uniform,
                Margin = new Thickness(2, 0, 2, 0),
                Fill = TryBrush("ControlFillBrush") ?? Brushes.Gray,
                Stroke = TryBrush("StrokeSecondaryBrush"),
                StrokeThickness = 1,
                Tag = i
            };
            _starsHost.Children.Add(path);
        }
    }

    private void UpdateStars()
    {
        if (_starsHost is null) return;
        var accent = TryBrush("AccentBrush") ?? Brushes.DodgerBlue;
        var empty = TryBrush("ControlFillBrush") ?? Brushes.Gray;
        for (var i = 0; i < _starsHost.Children.Count; i++)
        {
            if (_starsHost.Children[i] is not Path path) continue;
            var threshold = i + 1;
            if (Value >= threshold)
                path.Fill = accent;
            else if (HalfStarEnabled && Value >= threshold - 0.5)
                path.Fill = accent; // 简化：半星也用实心强调
            else
                path.Fill = empty;
        }
    }

    private static Brush? TryBrush(string key) =>
        Application.Current?.TryFindResource(key) as Brush;

    private static void OnValueChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not RatingControl rc) return;
        var v = (double)e.NewValue;
        var max = Math.Max(1, rc.MaxRating);
        if (v > max) { rc.SetCurrentValue(ValueProperty, max); return; }
        if (v < 0) { rc.SetCurrentValue(ValueProperty, 0d); return; }
        rc.UpdateStars();
        rc.RaiseEvent(new RoutedEventArgs(ValueChangedEvent, rc));
    }

    private static void OnMaxRatingChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is RatingControl rc)
        {
            rc.RebuildStars();
            rc.UpdateStars();
        }
    }
}
