using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using FlyScreen.Ui.Appearance;
using FlyScreen.Ui.Contracts;

namespace FlyScreen.Ui.Controls;

/// <summary>Fluent 按钮：Appearance + Icon；可选 Bracket 异形描边（附图 8 种，命中区为图形内部）。</summary>
[TemplatePart(Name = "PART_Bracket", Type = typeof(Path))]
[TemplatePart(Name = "PART_Root", Type = typeof(Border))]
public class Button : System.Windows.Controls.Button, IAppearanceControl, IIconControl
{
    private Path? _bracket;
    private Border? _root;
    private Geometry? _hitGeometry;

    static Button()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(Button),
            new FrameworkPropertyMetadata(typeof(Button)));
    }

    public Button()
    {
        SizeChanged += (_, _) => UpdateBracketGeometry();
    }

    public static readonly DependencyProperty AppearanceProperty =
        DependencyProperty.Register(nameof(Appearance), typeof(ControlAppearance), typeof(Button),
            new PropertyMetadata(ControlAppearance.Primary));

    public static readonly DependencyProperty IconProperty =
        DependencyProperty.Register(nameof(Icon), typeof(object), typeof(Button),
            new PropertyMetadata(null));

    public static readonly DependencyProperty CornerRadiusProperty =
        DependencyProperty.Register(nameof(CornerRadius), typeof(CornerRadius), typeof(Button),
            new PropertyMetadata(new CornerRadius(8)));

    public static readonly DependencyProperty ShowContentProperty =
        DependencyProperty.Register(nameof(ShowContent), typeof(bool), typeof(Button),
            new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public static readonly DependencyProperty BracketProperty =
        DependencyProperty.Register(nameof(Bracket), typeof(ButtonBracketKind), typeof(Button),
            new FrameworkPropertyMetadata(ButtonBracketKind.None, FrameworkPropertyMetadataOptions.AffectsRender, OnBracketChanged));

    public static readonly DependencyProperty BracketRadiusProperty =
        DependencyProperty.Register(nameof(BracketRadius), typeof(double), typeof(Button),
            new FrameworkPropertyMetadata(8d, FrameworkPropertyMetadataOptions.AffectsRender, OnBracketChanged));

    public static readonly DependencyProperty BracketFlareProperty =
        DependencyProperty.Register(nameof(BracketFlare), typeof(double), typeof(Button),
            new FrameworkPropertyMetadata(12d, FrameworkPropertyMetadataOptions.AffectsRender, OnBracketChanged));

    public static readonly DependencyProperty BracketStrokeThicknessProperty =
        DependencyProperty.Register(nameof(BracketStrokeThickness), typeof(double), typeof(Button),
            new FrameworkPropertyMetadata(1.5d, FrameworkPropertyMetadataOptions.AffectsRender));

    public ControlAppearance Appearance
    {
        get => (ControlAppearance)GetValue(AppearanceProperty);
        set => SetValue(AppearanceProperty, value);
    }

    public object? Icon
    {
        get => GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }

    public CornerRadius CornerRadius
    {
        get => (CornerRadius)GetValue(CornerRadiusProperty);
        set => SetValue(CornerRadiusProperty, value);
    }

    /// <summary>是否显示按钮文本（Content）；为 false 时可做纯图标按钮。</summary>
    public bool ShowContent
    {
        get => (bool)GetValue(ShowContentProperty);
        set => SetValue(ShowContentProperty, value);
    }

    /// <summary>异形括号描边（附图 8 种）；None 时为普通圆角矩形。启用后悬停/点击仅在图形内生效。</summary>
    public ButtonBracketKind Bracket
    {
        get => (ButtonBracketKind)GetValue(BracketProperty);
        set => SetValue(BracketProperty, value);
    }

    /// <summary>括号转角半径。</summary>
    public double BracketRadius
    {
        get => (double)GetValue(BracketRadiusProperty);
        set => SetValue(BracketRadiusProperty, value);
    }

    /// <summary>外撇长度（仅 *Flared）。</summary>
    public double BracketFlare
    {
        get => (double)GetValue(BracketFlareProperty);
        set => SetValue(BracketFlareProperty, value);
    }

    /// <summary>括号描边粗细。</summary>
    public double BracketStrokeThickness
    {
        get => (double)GetValue(BracketStrokeThicknessProperty);
        set => SetValue(BracketStrokeThicknessProperty, value);
    }

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        _bracket = GetTemplateChild("PART_Bracket") as Path;
        _root = GetTemplateChild("PART_Root") as Border ?? GetTemplateChild("Root") as Border;
        UpdateBracketGeometry();
    }

    protected override HitTestResult? HitTestCore(PointHitTestParameters hitTestParameters)
    {
        if (Bracket == ButtonBracketKind.None)
            return base.HitTestCore(hitTestParameters);

        if (_hitGeometry is not null && _hitGeometry.FillContains(hitTestParameters.HitPoint))
            return new PointHitTestResult(this, hitTestParameters.HitPoint);

        return null;
    }

    private static void OnBracketChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is Button b)
            b.UpdateBracketGeometry();
    }

    private void UpdateBracketGeometry()
    {
        var kind = Bracket;
        if (kind == ButtonBracketKind.None || ActualWidth <= 0 || ActualHeight <= 0)
        {
            _hitGeometry = null;
            Clip = null;
            if (_root is not null)
                _root.Clip = null;
            if (_bracket is not null)
            {
                _bracket.Data = null;
                _bracket.Visibility = Visibility.Collapsed;
            }
            return;
        }

        var strokeData = ButtonBracketGeometry.Build(kind, ActualWidth, ActualHeight, BracketRadius, BracketFlare);
        var fillData = ButtonBracketGeometry.BuildFill(kind, ActualWidth, ActualHeight, BracketRadius, BracketFlare);
        _hitGeometry = string.IsNullOrEmpty(fillData) ? null : Geometry.Parse(fillData);
        if (_hitGeometry is not null)
            _hitGeometry.Freeze();

        // 裁剪背景/悬停填充到图形内；描边 Path 不裁剪以免线宽被切
        if (_root is not null)
            _root.Clip = _hitGeometry;

        if (_bracket is not null)
        {
            _bracket.Data = string.IsNullOrEmpty(strokeData) ? null : Geometry.Parse(strokeData);
            _bracket.StrokeThickness = BracketStrokeThickness;
            _bracket.Visibility = Visibility.Visible;
        }
    }
}
