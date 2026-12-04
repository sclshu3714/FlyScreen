using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace FlyScreen.Ui.Controls;

/// <summary>带交互事件的主题滚动条，对标 WPF-UI DynamicScrollBar。</summary>
public class DynamicScrollBar : System.Windows.Controls.Primitives.ScrollBar
{
    static DynamicScrollBar()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(DynamicScrollBar),
            new FrameworkPropertyMetadata(typeof(DynamicScrollBar)));
    }

    public DynamicScrollBar()
    {
        Scroll += OnScrollInteracted;
    }

    public static readonly DependencyProperty IsScrollingProperty =
        DependencyProperty.Register(nameof(IsScrolling), typeof(bool), typeof(DynamicScrollBar),
            new PropertyMetadata(false));

    public static readonly RoutedEvent ScrollBarInteractedEvent =
        EventManager.RegisterRoutedEvent(nameof(ScrollBarInteracted), RoutingStrategy.Bubble,
            typeof(RoutedEventHandler), typeof(DynamicScrollBar));

    public bool IsScrolling
    {
        get => (bool)GetValue(IsScrollingProperty);
        private set => SetValue(IsScrollingProperty, value);
    }

    public event RoutedEventHandler ScrollBarInteracted
    {
        add => AddHandler(ScrollBarInteractedEvent, value);
        remove => RemoveHandler(ScrollBarInteractedEvent, value);
    }

    protected override void OnMouseEnter(MouseEventArgs e)
    {
        base.OnMouseEnter(e);
        RaiseInteracted();
    }

    protected override void OnPreviewMouseDown(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseDown(e);
        IsScrolling = true;
        RaiseInteracted();
    }

    protected override void OnPreviewMouseUp(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseUp(e);
        IsScrolling = false;
        RaiseInteracted();
    }

    private void OnScrollInteracted(object sender, ScrollEventArgs e)
    {
        IsScrolling = e.ScrollEventType is not ScrollEventType.EndScroll;
        RaiseInteracted();
    }

    private void RaiseInteracted() => RaiseEvent(new RoutedEventArgs(ScrollBarInteractedEvent, this));
}

/// <summary>使用 <see cref="DynamicScrollBar"/> 的滚动视图，对标 WPF-UI DynamicScrollViewer。</summary>
public class DynamicScrollViewer : System.Windows.Controls.ScrollViewer
{
    static DynamicScrollViewer()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(DynamicScrollViewer),
            new FrameworkPropertyMetadata(typeof(DynamicScrollViewer)));
    }
}
