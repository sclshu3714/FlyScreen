using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Rendering;
using FlyScreen.Ui.Appearance;
using FlyScreen.Ui.Contracts;

namespace FlyScreen.Ui.Avalonia.Controls;

/// <summary>Fluent 按钮，对标 WPF Button（Appearance + Icon + Bracket 异形描边/命中）。</summary>
public class Button : global::Avalonia.Controls.Button, IAppearanceControl, IIconControl, ICustomHitTest
{
    protected override Type StyleKeyOverride => typeof(global::Avalonia.Controls.Button);

    public static readonly StyledProperty<ControlAppearance> AppearanceProperty =
        AvaloniaProperty.Register<Button, ControlAppearance>(nameof(Appearance), ControlAppearance.Primary);

    public static readonly StyledProperty<object?> IconProperty =
        AvaloniaProperty.Register<Button, object?>(nameof(Icon));

    public static readonly StyledProperty<bool> ShowContentProperty =
        AvaloniaProperty.Register<Button, bool>(nameof(ShowContent), true);

    public static readonly StyledProperty<ButtonBracketKind> BracketProperty =
        AvaloniaProperty.Register<Button, ButtonBracketKind>(nameof(Bracket), ButtonBracketKind.None);

    public static readonly StyledProperty<double> BracketRadiusProperty =
        AvaloniaProperty.Register<Button, double>(nameof(BracketRadius), 8);

    public static readonly StyledProperty<double> BracketFlareProperty =
        AvaloniaProperty.Register<Button, double>(nameof(BracketFlare), 12);

    public static readonly StyledProperty<double> BracketStrokeThicknessProperty =
        AvaloniaProperty.Register<Button, double>(nameof(BracketStrokeThickness), 1.5);

    private bool _updatingContent;
    private object? _logicalContent;
    private StackPanel? _compositeContent;
    private ContentControl? _iconHost;
    private ContentControl? _contentHost;
    private Geometry? _bracketGeometry;
    private Geometry? _hitGeometry;

    public Button()
    {
        MinHeight = 32;
        Padding = new Thickness(12, 6);
        CornerRadius = new CornerRadius(8);
        HorizontalContentAlignment = HorizontalAlignment.Center;
        AttachedToVisualTree += (_, _) => RebuildContent();
        FlyTheme.Track(this, ApplyAppearance);
        LayoutUpdated += (_, _) => RefreshBracketGeometry();
    }

    public ControlAppearance Appearance
    {
        get => GetValue(AppearanceProperty);
        set => SetValue(AppearanceProperty, value);
    }

    public object? Icon
    {
        get => GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }

    public bool ShowContent
    {
        get => GetValue(ShowContentProperty);
        set => SetValue(ShowContentProperty, value);
    }

    public ButtonBracketKind Bracket
    {
        get => GetValue(BracketProperty);
        set => SetValue(BracketProperty, value);
    }

    public double BracketRadius
    {
        get => GetValue(BracketRadiusProperty);
        set => SetValue(BracketRadiusProperty, value);
    }

    public double BracketFlare
    {
        get => GetValue(BracketFlareProperty);
        set => SetValue(BracketFlareProperty, value);
    }

    public double BracketStrokeThickness
    {
        get => GetValue(BracketStrokeThicknessProperty);
        set => SetValue(BracketStrokeThicknessProperty, value);
    }

    /// <inheritdoc />
    bool ICustomHitTest.HitTest(Point point)
    {
        if (Bracket == ButtonBracketKind.None)
            return true;
        return _hitGeometry?.FillContains(point) == true;
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == ContentProperty && !_updatingContent)
            _logicalContent = change.NewValue;

        if (change.Property == AppearanceProperty)
            ApplyAppearance();
        else if (change.Property == IconProperty ||
                 change.Property == ShowContentProperty ||
                 (change.Property == ContentProperty && !_updatingContent))
            RebuildContent();
        else if (change.Property == BracketProperty)
        {
            ApplyAppearance();
            RefreshBracketGeometry();
            InvalidateVisual();
        }
        else if (change.Property == BracketRadiusProperty ||
                 change.Property == BracketFlareProperty ||
                 change.Property == BracketStrokeThicknessProperty ||
                 change.Property == BoundsProperty)
        {
            RefreshBracketGeometry();
            InvalidateVisual();
        }
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        if (Bracket == ButtonBracketKind.None || _bracketGeometry is null)
            return;
        var brush = BorderBrush ?? Resource("ControlStrokeBrush", Brushes.Gray);
        var pen = new Pen(brush, BracketStrokeThickness)
        {
            LineCap = PenLineCap.Round,
            LineJoin = PenLineJoin.Round
        };
        context.DrawGeometry(null, pen, _bracketGeometry);
    }

    private void RefreshBracketGeometry()
    {
        if (Bracket == ButtonBracketKind.None || Bounds.Width <= 0 || Bounds.Height <= 0)
        {
            _bracketGeometry = null;
            _hitGeometry = null;
            Clip = null;
            return;
        }

        var stroke = ButtonBracketGeometry.Build(
            Bracket, Bounds.Width, Bounds.Height, BracketRadius, BracketFlare);
        var fill = ButtonBracketGeometry.BuildFill(
            Bracket, Bounds.Width, Bounds.Height, BracketRadius, BracketFlare);
        _bracketGeometry = string.IsNullOrEmpty(stroke) ? null : Geometry.Parse(stroke);
        _hitGeometry = string.IsNullOrEmpty(fill) ? null : Geometry.Parse(fill);
        // 只裁剪背景：悬停填充落在图形内；描边在 Render 里画在 Clip 之外需先清掉矩形 Clip
        Clip = _hitGeometry;
        BorderThickness = new Thickness(0);
    }

    private void ApplyAppearance()
    {
        var foreground = Resource("TextPrimaryBrush", Brushes.Black);
        var accent = Resource("AccentBrush", Brushes.DodgerBlue);

        (Background, Foreground, BorderBrush) = Appearance switch
        {
            ControlAppearance.Secondary =>
                (Resource("ControlFillBrush", Brushes.Transparent), foreground,
                    Resource("ControlStrokeBrush", Brushes.Gray)),
            ControlAppearance.Info =>
                (Resource("InfoBrush", accent), Brushes.White, Resource("InfoBrush", accent)),
            ControlAppearance.Success =>
                (Resource("SuccessBrush", Brushes.Green), Brushes.White, Resource("SuccessBrush", Brushes.Green)),
            ControlAppearance.Caution =>
                (Resource("CautionBrush", Brushes.Orange), Brushes.White, Resource("CautionBrush", Brushes.Orange)),
            ControlAppearance.Danger =>
                (Resource("DangerBrush", Brushes.Red), Brushes.White, Resource("DangerBrush", Brushes.Red)),
            ControlAppearance.Light =>
                (Brushes.White, Brushes.Black, Resource("ControlStrokeBrush", Brushes.LightGray)),
            ControlAppearance.Dark =>
                (Brushes.Black, Brushes.White, Brushes.Black),
            ControlAppearance.Transparent =>
                (Brushes.Transparent, foreground,
                    Bracket == ButtonBracketKind.None
                        ? Brushes.Transparent
                        : Resource("ControlStrokeBrush", Brushes.Gray)),
            ControlAppearance.SoftPrimary =>
                (Resource("AccentLightBrush", Brushes.LightBlue), accent, accent),
            ControlAppearance.SoftCaution =>
                (Resource("CautionBackgroundBrush", Brushes.LightYellow),
                    Resource("CautionBrush", Brushes.Orange),
                    Resource("CautionBrush", Brushes.Orange)),
            _ => (accent, Resource("TextOnAccentBrush", Brushes.White), accent)
        };
        // Transparent / 异形括号：无矩形边框（内嵌图标钮不应再套描边）
        BorderThickness = Appearance == ControlAppearance.Transparent || Bracket != ButtonBracketKind.None
            ? new Thickness(0)
            : new Thickness(1);
    }

    private void RebuildContent()
    {
        if (_updatingContent)
            return;

        _updatingContent = true;
        try
        {
            if (Icon is null)
            {
                if (_iconHost is not null)
                    _iconHost.Content = null;
                if (_contentHost is not null)
                    _contentHost.Content = null;
                Content = ShowContent ? _logicalContent : null;
                return;
            }

            Content = null;
            _iconHost ??= new ContentControl();
            _contentHost ??= new ContentControl
            {
                VerticalContentAlignment = VerticalAlignment.Center
            };
            _compositeContent ??= new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Children = { _iconHost, _contentHost }
            };
            _compositeContent.Spacing = ShowContent && _logicalContent is not null ? 8 : 0;
            _iconHost.Content = Icon;
            if (ShowContent && _logicalContent is not null)
                _contentHost.Content = _logicalContent;
            else
                _contentHost.Content = null;
            Content = _compositeContent;
        }
        finally
        {
            _updatingContent = false;
        }
    }

    private static IBrush Resource(string key, IBrush fallback)
    {
        var app = Application.Current;
        return app?.TryGetResource(key, app.ActualThemeVariant, out var value) == true &&
               value is IBrush brush
            ? brush
            : fallback;
    }
}
