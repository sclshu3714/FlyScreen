using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace FlyScreen.Ui.Controls;

/// <summary>
/// 赞/踩评价，对标 WPF-UI ThumbRate。
/// 扩展：State 默认双向绑定。
/// </summary>
public class ThumbRate : Control
{
    static ThumbRate()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(ThumbRate),
            new FrameworkPropertyMetadata(typeof(ThumbRate)));
    }

    public ThumbRate()
    {
        CommandBindings.Add(new CommandBinding(LikeCommand, (_, _) => Toggle(ThumbRateState.Liked)));
        CommandBindings.Add(new CommandBinding(DislikeCommand, (_, _) => Toggle(ThumbRateState.Disliked)));
    }

    public static readonly RoutedCommand LikeCommand = new(nameof(LikeCommand), typeof(ThumbRate));
    public static readonly RoutedCommand DislikeCommand = new(nameof(DislikeCommand), typeof(ThumbRate));

    public static readonly DependencyProperty StateProperty =
        DependencyProperty.Register(nameof(State), typeof(ThumbRateState), typeof(ThumbRate),
            new FrameworkPropertyMetadata(ThumbRateState.None, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnStateChanged));

    public static readonly RoutedEvent StateChangedEvent =
        EventManager.RegisterRoutedEvent(nameof(StateChanged), RoutingStrategy.Bubble, typeof(RoutedEventHandler), typeof(ThumbRate));

    public ThumbRateState State
    {
        get => (ThumbRateState)GetValue(StateProperty);
        set => SetValue(StateProperty, value);
    }

    public event RoutedEventHandler StateChanged
    {
        add => AddHandler(StateChangedEvent, value);
        remove => RemoveHandler(StateChangedEvent, value);
    }

    private void Toggle(ThumbRateState target) =>
        SetCurrentValue(StateProperty, State == target ? ThumbRateState.None : target);

    private static void OnStateChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is ThumbRate tr)
            tr.RaiseEvent(new RoutedEventArgs(StateChangedEvent, tr));
    }
}
