using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace FlyScreen.Ui.Controls;

/// <summary>
/// 左右固定 + 中间可平移的宿主。可选内嵌横向滚动条（PART_HorizontalScrollBar）；
/// ListView/TreeGrid 等控件级横条应放在控件底部，对本宿主设 ShowHorizontalScrollBar=false。
/// </summary>
[TemplatePart(Name = PartHorizontalScrollBar, Type = typeof(ScrollBar))]
[TemplatePart(Name = PartMiddleContent, Type = typeof(FrameworkElement))]
[TemplatePart(Name = PartMiddleViewport, Type = typeof(FrameworkElement))]
public class FrozenColumnsHost : Control
{
    public const string PartHorizontalScrollBar = "PART_HorizontalScrollBar";
    public const string PartMiddleContent = "PART_MiddleContent";
    public const string PartMiddleViewport = "PART_MiddleViewport";

    private ScrollBar? _hBar;
    private FrameworkElement? _middleContent;
    private FrameworkElement? _middleViewport;
    private readonly TranslateTransform _middleTransform = new();

    static FrozenColumnsHost()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(FrozenColumnsHost),
            new FrameworkPropertyMetadata(typeof(FrozenColumnsHost)));
    }

    public static readonly DependencyProperty LeftContentProperty =
        DependencyProperty.Register(nameof(LeftContent), typeof(object), typeof(FrozenColumnsHost));

    public static readonly DependencyProperty MiddleContentProperty =
        DependencyProperty.Register(nameof(MiddleContent), typeof(object), typeof(FrozenColumnsHost));

    public static readonly DependencyProperty RightContentProperty =
        DependencyProperty.Register(nameof(RightContent), typeof(object), typeof(FrozenColumnsHost));

    public static readonly DependencyProperty HorizontalOffsetProperty =
        DependencyProperty.Register(nameof(HorizontalOffset), typeof(double), typeof(FrozenColumnsHost),
            new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnOffsetChanged));

    public static readonly DependencyProperty ExtentWidthProperty =
        DependencyProperty.Register(nameof(ExtentWidth), typeof(double), typeof(FrozenColumnsHost),
            new FrameworkPropertyMetadata(0.0, OnScrollMetricsChanged));

    public static readonly DependencyProperty ViewportWidthProperty =
        DependencyProperty.Register(nameof(ViewportWidth), typeof(double), typeof(FrozenColumnsHost),
            new FrameworkPropertyMetadata(0.0, OnScrollMetricsChanged));

    public static readonly DependencyProperty ShowHorizontalScrollBarProperty =
        DependencyProperty.Register(nameof(ShowHorizontalScrollBar), typeof(bool), typeof(FrozenColumnsHost),
            new FrameworkPropertyMetadata(true, OnScrollMetricsChanged));

    public static readonly DependencyProperty ShowLeftSectionDividerProperty =
        DependencyProperty.Register(nameof(ShowLeftSectionDivider), typeof(bool), typeof(FrozenColumnsHost),
            new FrameworkPropertyMetadata(false));

    public static readonly DependencyProperty ShowRightSectionDividerProperty =
        DependencyProperty.Register(nameof(ShowRightSectionDivider), typeof(bool), typeof(FrozenColumnsHost),
            new FrameworkPropertyMetadata(false));

    /// <summary>中间视口或 Extent 变化时通知外部（控件底栏横条同步）。</summary>
    public event EventHandler? ScrollMetricsChanged;

    public object? LeftContent
    {
        get => GetValue(LeftContentProperty);
        set => SetValue(LeftContentProperty, value);
    }

    public object? MiddleContent
    {
        get => GetValue(MiddleContentProperty);
        set => SetValue(MiddleContentProperty, value);
    }

    public object? RightContent
    {
        get => GetValue(RightContentProperty);
        set => SetValue(RightContentProperty, value);
    }

    public double HorizontalOffset
    {
        get => (double)GetValue(HorizontalOffsetProperty);
        set => SetValue(HorizontalOffsetProperty, value);
    }

    public double ExtentWidth
    {
        get => (double)GetValue(ExtentWidthProperty);
        set => SetValue(ExtentWidthProperty, value);
    }

    public double ViewportWidth
    {
        get => (double)GetValue(ViewportWidthProperty);
        set => SetValue(ViewportWidthProperty, value);
    }

    public bool ShowHorizontalScrollBar
    {
        get => (bool)GetValue(ShowHorizontalScrollBarProperty);
        set => SetValue(ShowHorizontalScrollBarProperty, value);
    }

    /// <summary>左固定区与中间区之间的通高竖线。</summary>
    public bool ShowLeftSectionDivider
    {
        get => (bool)GetValue(ShowLeftSectionDividerProperty);
        set => SetValue(ShowLeftSectionDividerProperty, value);
    }

    /// <summary>中间区与右固定区之间的通高竖线。</summary>
    public bool ShowRightSectionDivider
    {
        get => (bool)GetValue(ShowRightSectionDividerProperty);
        set => SetValue(ShowRightSectionDividerProperty, value);
    }

    /// <summary>按切分与 GridLines 设置区隔竖线（缺左右边界线时补上）。</summary>
    public void ApplySectionDividers(bool verticalLines, bool hasLeft, bool hasMiddle, bool hasRight)
    {
        ShowLeftSectionDivider = verticalLines && hasLeft && (hasMiddle || hasRight);
        ShowRightSectionDivider = verticalLines && hasRight && (hasMiddle || hasLeft);
    }

    public double ScrollableWidth => Math.Max(0, ExtentWidth - ViewportWidth);

    public override void OnApplyTemplate()
    {
        if (_hBar is not null)
            _hBar.ValueChanged -= OnBarValueChanged;
        if (_middleViewport is not null)
            _middleViewport.SizeChanged -= OnMiddleViewportSizeChanged;

        base.OnApplyTemplate();

        _hBar = GetTemplateChild(PartHorizontalScrollBar) as ScrollBar;
        _middleContent = GetTemplateChild(PartMiddleContent) as FrameworkElement;
        _middleViewport = GetTemplateChild(PartMiddleViewport) as FrameworkElement;
        if (_middleContent is not null)
            _middleContent.RenderTransform = _middleTransform;

        if (_hBar is not null)
        {
            _hBar.ValueChanged += OnBarValueChanged;
            UpdateScrollBar();
        }

        if (_middleViewport is not null)
        {
            _middleViewport.SizeChanged += OnMiddleViewportSizeChanged;
            SyncViewportFromMeasure();
        }

        ApplyOffset();
    }

    private static void OnOffsetChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is FrozenColumnsHost host)
            host.ApplyOffset();
    }

    private static void OnScrollMetricsChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is FrozenColumnsHost host)
        {
            host.UpdateScrollBar();
            host.ScrollMetricsChanged?.Invoke(host, EventArgs.Empty);
        }
    }

    private void OnMiddleViewportSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (e.WidthChanged)
            SyncViewportFromMeasure();
    }

    private void SyncViewportFromMeasure()
    {
        if (_middleViewport is null) return;
        var w = Math.Max(0, _middleViewport.ActualWidth);
        if (Math.Abs(ViewportWidth - w) > 0.5)
            SetCurrentValue(ViewportWidthProperty, w);
        else
        {
            UpdateScrollBar();
            ScrollMetricsChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private void OnBarValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!Equals(HorizontalOffset, e.NewValue))
            SetCurrentValue(HorizontalOffsetProperty, e.NewValue);
    }

    private void ApplyOffset()
    {
        _middleTransform.X = -HorizontalOffset;
        if (_hBar is not null && !Equals(_hBar.Value, HorizontalOffset))
            _hBar.Value = HorizontalOffset;
    }

    private void UpdateScrollBar()
    {
        if (_hBar is null) return;
        var scrollable = ScrollableWidth;
        _hBar.Minimum = 0;
        _hBar.Maximum = scrollable;
        _hBar.ViewportSize = Math.Max(1, ViewportWidth);
        _hBar.Visibility = ShowHorizontalScrollBar && scrollable > 0.5
            ? Visibility.Visible
            : Visibility.Collapsed;
        if (HorizontalOffset > scrollable)
            SetCurrentValue(HorizontalOffsetProperty, scrollable);
    }
}
