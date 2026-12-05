using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace FlyScreen.Ui.Controls;

/// <summary>页码圆点/胶囊指示器（Installer 轮播、VideoWall 分页共用）。</summary>
public class PageIndicator : Control
{
    static PageIndicator()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(PageIndicator),
            new FrameworkPropertyMetadata(typeof(PageIndicator)));
    }

    public static readonly DependencyProperty PageCountProperty =
        DependencyProperty.Register(nameof(PageCount), typeof(int), typeof(PageIndicator),
            new PropertyMetadata(0, OnLayoutChanged));

    public static readonly DependencyProperty SelectedIndexProperty =
        DependencyProperty.Register(nameof(SelectedIndex), typeof(int), typeof(PageIndicator),
            new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnSelectedChanged));

    public static readonly DependencyProperty IndicatorStyleProperty =
        DependencyProperty.Register(nameof(IndicatorStyle), typeof(PageIndicatorStyle), typeof(PageIndicator),
            new PropertyMetadata(PageIndicatorStyle.Dot, OnLayoutChanged));

    public static readonly RoutedEvent SelectionChangedEvent =
        EventManager.RegisterRoutedEvent(nameof(SelectionChanged), RoutingStrategy.Bubble,
            typeof(SelectionChangedEventHandler), typeof(PageIndicator));

    private Panel? _host;

    public int PageCount
    {
        get => (int)GetValue(PageCountProperty);
        set => SetValue(PageCountProperty, value);
    }

    public int SelectedIndex
    {
        get => (int)GetValue(SelectedIndexProperty);
        set => SetValue(SelectedIndexProperty, value);
    }

    public PageIndicatorStyle IndicatorStyle
    {
        get => (PageIndicatorStyle)GetValue(IndicatorStyleProperty);
        set => SetValue(IndicatorStyleProperty, value);
    }

    public event SelectionChangedEventHandler SelectionChanged
    {
        add => AddHandler(SelectionChangedEvent, value);
        remove => RemoveHandler(SelectionChangedEvent, value);
    }

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        _host = GetTemplateChild("PART_Items") as Panel;
        Rebuild();
    }

    private static void OnLayoutChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        => ((PageIndicator)d).Rebuild();

    private static void OnSelectedChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var ind = (PageIndicator)d;
        ind.RefreshActive();
        ind.RaiseEvent(new SelectionChangedEventArgs(SelectionChangedEvent, new[] { e.OldValue }, new[] { e.NewValue }));
    }

    private void Rebuild()
    {
        if (_host is null) return;
        _host.Children.Clear();
        var count = Math.Max(0, PageCount);
        for (var i = 0; i < count; i++)
        {
            var idx = i;
            FrameworkElement dot = IndicatorStyle == PageIndicatorStyle.Pill
                ? new Border
                {
                    Width = i == SelectedIndex ? 18 : 8,
                    Height = 8,
                    CornerRadius = new CornerRadius(4),
                    Margin = new Thickness(4, 0, 4, 0),
                    Cursor = Cursors.Hand,
                    Background = InactiveBrush()
                }
                : new Ellipse
                {
                    Width = 8,
                    Height = 8,
                    Margin = new Thickness(4, 0, 4, 0),
                    Cursor = Cursors.Hand,
                    Fill = InactiveBrush()
                };
            dot.MouseLeftButtonUp += (_, _) => SelectedIndex = idx;
            _host.Children.Add(dot);
        }

        RefreshActive();
    }

    private void RefreshActive()
    {
        if (_host is null) return;
        for (var i = 0; i < _host.Children.Count; i++)
        {
            var active = i == SelectedIndex;
            switch (_host.Children[i])
            {
                case Ellipse el:
                    el.Fill = active ? Brushes.White : InactiveBrush();
                    break;
                case Border bd:
                    bd.Background = active ? Brushes.White : InactiveBrush();
                    bd.Width = active ? 18 : 8;
                    break;
            }
        }
    }

    private static SolidColorBrush InactiveBrush()
        => new(Color.FromArgb(0x70, 0xFF, 0xFF, 0xFF));
}
