using Microsoft.Maui.Controls.Shapes;

namespace FlyScreen.Ui.Maui.Controls;

/// <summary>主题化进度条，对标 WPF ProgressBar（Value/Minimum/Maximum + IsIndeterminate + CornerRadius）。</summary>
public class ProgressBar : ContentView
{
    private const string MarqueeAnimation = "FlyProgressBarMarquee";

    public static readonly BindableProperty ValueProperty =
        BindableProperty.Create(nameof(Value), typeof(double), typeof(ProgressBar), 0d,
            propertyChanged: (b, _, _) => ((ProgressBar)b).UpdateIndicator());

    public static readonly BindableProperty MinimumProperty =
        BindableProperty.Create(nameof(Minimum), typeof(double), typeof(ProgressBar), 0d,
            propertyChanged: (b, _, _) => ((ProgressBar)b).UpdateIndicator());

    public static readonly BindableProperty MaximumProperty =
        BindableProperty.Create(nameof(Maximum), typeof(double), typeof(ProgressBar), 100d,
            propertyChanged: (b, _, _) => ((ProgressBar)b).UpdateIndicator());

    public static readonly BindableProperty IsIndeterminateProperty =
        BindableProperty.Create(nameof(IsIndeterminate), typeof(bool), typeof(ProgressBar), false,
            propertyChanged: (b, _, _) => ((ProgressBar)b).UpdateIndicator());

    public static readonly BindableProperty CornerRadiusProperty =
        BindableProperty.Create(nameof(CornerRadius), typeof(CornerRadius), typeof(ProgressBar), new CornerRadius(3),
            propertyChanged: (b, _, _) => ((ProgressBar)b).ApplyTheme());

    private readonly Border _track;
    private readonly BoxView _indicator = new() { HorizontalOptions = LayoutOptions.Start };
    private readonly BoxView _marquee = new() { HorizontalOptions = LayoutOptions.Start, IsVisible = false };
    private bool _animating;

    public ProgressBar()
    {
        HeightRequest = 4;
        var grid = new Grid { Children = { _indicator, _marquee } };
        _track = new Border { StrokeThickness = 0, Content = grid };
        Content = _track;
        SizeChanged += (_, _) => UpdateIndicator();
        Loaded += (_, _) => UpdateIndicator();
        Unloaded += (_, _) => StopMarquee();
        FlyVisuals.TrackTheme(this, ApplyTheme);
    }

    public double Value
    {
        get => (double)GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    public double Minimum
    {
        get => (double)GetValue(MinimumProperty);
        set => SetValue(MinimumProperty, value);
    }

    public double Maximum
    {
        get => (double)GetValue(MaximumProperty);
        set => SetValue(MaximumProperty, value);
    }

    public bool IsIndeterminate
    {
        get => (bool)GetValue(IsIndeterminateProperty);
        set => SetValue(IsIndeterminateProperty, value);
    }

    public CornerRadius CornerRadius
    {
        get => (CornerRadius)GetValue(CornerRadiusProperty);
        set => SetValue(CornerRadiusProperty, value);
    }

    private void ApplyTheme()
    {
        var accent = ThemeColors.Get("Accent", Colors.DodgerBlue);
        _track.BackgroundColor = ThemeColors.Get("FillTertiary", Colors.LightGray);
        _track.StrokeShape = new RoundRectangle { CornerRadius = CornerRadius };
        _indicator.Color = accent;
        _indicator.CornerRadius = CornerRadius;
        _marquee.Color = accent;
        _marquee.CornerRadius = CornerRadius;
    }

    private void UpdateIndicator()
    {
        var width = Width;
        _indicator.IsVisible = !IsIndeterminate;
        _marquee.IsVisible = IsIndeterminate;
        if (IsIndeterminate)
        {
            StartMarquee();
            return;
        }

        StopMarquee();
        if (width <= 0) return;
        var range = Maximum - Minimum;
        var pct = range <= 0 ? 0 : Math.Clamp((Value - Minimum) / range, 0, 1);
        _indicator.WidthRequest = width * pct;
    }

    private void StartMarquee()
    {
        var width = Width;
        if (width <= 0 || Handler is null) return;
        var barWidth = width * 0.4;
        _marquee.WidthRequest = barWidth;
        this.AbortAnimation(MarqueeAnimation);
        _animating = true;
        new Animation(v => _marquee.TranslationX = v, -barWidth, width)
            .Commit(this, MarqueeAnimation, length: 1400, easing: Easing.Linear, repeat: () => _animating);
    }

    private void StopMarquee()
    {
        if (!_animating) return;
        _animating = false;
        this.AbortAnimation(MarqueeAnimation);
        _marquee.TranslationX = 0;
    }
}

/// <summary>
/// 环形进度，对标 WPF ProgressRing（IsIndeterminate / Progress 0–100）。
/// GraphicsView 绘制轨道 + 弧；不确定态为旋转短弧。
/// </summary>
public class ProgressRing : ContentView
{
    private const string SpinAnimation = "FlyProgressRingSpin";
    private const float RingThickness = 3f;

    public static readonly BindableProperty IsIndeterminateProperty =
        BindableProperty.Create(nameof(IsIndeterminate), typeof(bool), typeof(ProgressRing), true,
            propertyChanged: (b, _, _) => ((ProgressRing)b).UpdateState());

    public static readonly BindableProperty ProgressProperty =
        BindableProperty.Create(nameof(Progress), typeof(double), typeof(ProgressRing), 0d,
            propertyChanged: (b, _, _) => ((ProgressRing)b).UpdateState());

    private readonly RingDrawable _drawable = new();
    private readonly GraphicsView _canvas;
    private bool _spinning;

    public ProgressRing()
    {
        WidthRequest = 40;
        HeightRequest = 40;
        _canvas = new GraphicsView { Drawable = _drawable };
        Content = _canvas;
        Loaded += (_, _) => UpdateState();
        Unloaded += (_, _) => StopSpin();
        FlyVisuals.TrackTheme(this, ApplyTheme);
    }

    public bool IsIndeterminate
    {
        get => (bool)GetValue(IsIndeterminateProperty);
        set => SetValue(IsIndeterminateProperty, value);
    }

    public double Progress
    {
        get => (double)GetValue(ProgressProperty);
        set => SetValue(ProgressProperty, value);
    }

    private void ApplyTheme()
    {
        _drawable.TrackColor = ThemeColors.Get("FillTertiary", Colors.LightGray);
        _drawable.ArcColor = ThemeColors.Get("Accent", Colors.DodgerBlue);
        _canvas.Invalidate();
    }

    private void UpdateState()
    {
        _drawable.Sweep = IsIndeterminate ? 100 : (float)(Math.Clamp(Progress, 0, 100) * 3.6);
        if (IsIndeterminate)
            StartSpin();
        else
            StopSpin();
        _canvas.Invalidate();
    }

    private void StartSpin()
    {
        if (_spinning || Handler is null) return;
        _spinning = true;
        new Animation(v => _canvas.Rotation = v, 0, 360)
            .Commit(this, SpinAnimation, length: 1000, easing: Easing.Linear, repeat: () => _spinning);
    }

    private void StopSpin()
    {
        if (!_spinning) return;
        _spinning = false;
        this.AbortAnimation(SpinAnimation);
        _canvas.Rotation = 0;
    }

    private sealed class RingDrawable : IDrawable
    {
        public Color TrackColor { get; set; } = Colors.LightGray;
        public Color ArcColor { get; set; } = Colors.DodgerBlue;

        /// <summary>自 12 点方向顺时针扫过的角度。</summary>
        public float Sweep { get; set; }

        public void Draw(ICanvas canvas, RectF dirtyRect)
        {
            var size = Math.Min(dirtyRect.Width, dirtyRect.Height);
            var radius = size / 2 - RingThickness / 2;
            if (radius <= 0) return;
            var cx = dirtyRect.Center.X;
            var cy = dirtyRect.Center.Y;

            canvas.StrokeSize = RingThickness;
            canvas.StrokeColor = TrackColor;
            canvas.DrawEllipse(cx - radius, cy - radius, radius * 2, radius * 2);

            var sweep = Math.Clamp(Sweep, 0, 360);
            if (sweep <= 0) return;

            canvas.StrokeColor = ArcColor;
            canvas.StrokeLineCap = LineCap.Round;
            var path = new PathF();
            var steps = Math.Max(2, (int)(sweep / 3));
            for (var i = 0; i <= steps; i++)
            {
                var angle = sweep * i / steps * MathF.PI / 180f;
                var x = cx + radius * MathF.Sin(angle);
                var y = cy - radius * MathF.Cos(angle);
                if (i == 0)
                    path.MoveTo(x, y);
                else
                    path.LineTo(x, y);
            }

            canvas.DrawPath(path);
        }
    }
}
