using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;

namespace FlyScreen.Ui.Controls;

/// <summary>
/// 可操作浮层（对标投影 FeatureToast）：标题/正文 + 主/次按钮，可选超时自动关闭。
/// </summary>
[TemplatePart(Name = "PART_Primary", Type = typeof(ButtonBase))]
[TemplatePart(Name = "PART_Secondary", Type = typeof(ButtonBase))]
[TemplatePart(Name = "PART_Close", Type = typeof(ButtonBase))]
public class ActionToast : ContentControl
{
    static ActionToast()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(ActionToast),
            new FrameworkPropertyMetadata(typeof(ActionToast)));
    }

    public static readonly DependencyProperty TitleProperty =
        DependencyProperty.Register(nameof(Title), typeof(string), typeof(ActionToast),
            new PropertyMetadata(string.Empty));

    public static readonly DependencyProperty MessageProperty =
        DependencyProperty.Register(nameof(Message), typeof(string), typeof(ActionToast),
            new PropertyMetadata(string.Empty));

    public static readonly DependencyProperty PrimaryButtonTextProperty =
        DependencyProperty.Register(nameof(PrimaryButtonText), typeof(string), typeof(ActionToast),
            new PropertyMetadata("同意"));

    public static readonly DependencyProperty SecondaryButtonTextProperty =
        DependencyProperty.Register(nameof(SecondaryButtonText), typeof(string), typeof(ActionToast),
            new PropertyMetadata("拒绝"));

    public static readonly DependencyProperty IsOpenProperty =
        DependencyProperty.Register(nameof(IsOpen), typeof(bool), typeof(ActionToast),
            new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnIsOpenChanged));

    public static readonly DependencyProperty TimeoutProperty =
        DependencyProperty.Register(nameof(Timeout), typeof(TimeSpan), typeof(ActionToast),
            new PropertyMetadata(TimeSpan.Zero));

    public static readonly RoutedEvent PrimaryClickEvent =
        EventManager.RegisterRoutedEvent(nameof(PrimaryClick), RoutingStrategy.Bubble, typeof(RoutedEventHandler), typeof(ActionToast));

    public static readonly RoutedEvent SecondaryClickEvent =
        EventManager.RegisterRoutedEvent(nameof(SecondaryClick), RoutingStrategy.Bubble, typeof(RoutedEventHandler), typeof(ActionToast));

    public static readonly RoutedEvent ClosedEvent =
        EventManager.RegisterRoutedEvent(nameof(Closed), RoutingStrategy.Bubble, typeof(RoutedEventHandler), typeof(ActionToast));

    private readonly DispatcherTimer _timer = new();
    private ButtonBase? _primary;
    private ButtonBase? _secondary;
    private ButtonBase? _close;

    public ActionToast()
    {
        _timer.Tick += (_, _) => Close();
    }

    public string Title
    {
        get => (string)GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public string Message
    {
        get => (string)GetValue(MessageProperty);
        set => SetValue(MessageProperty, value);
    }

    public string PrimaryButtonText
    {
        get => (string)GetValue(PrimaryButtonTextProperty);
        set => SetValue(PrimaryButtonTextProperty, value);
    }

    public string SecondaryButtonText
    {
        get => (string)GetValue(SecondaryButtonTextProperty);
        set => SetValue(SecondaryButtonTextProperty, value);
    }

    public bool IsOpen
    {
        get => (bool)GetValue(IsOpenProperty);
        set => SetValue(IsOpenProperty, value);
    }

    public TimeSpan Timeout
    {
        get => (TimeSpan)GetValue(TimeoutProperty);
        set => SetValue(TimeoutProperty, value);
    }

    public event RoutedEventHandler PrimaryClick
    {
        add => AddHandler(PrimaryClickEvent, value);
        remove => RemoveHandler(PrimaryClickEvent, value);
    }

    public event RoutedEventHandler SecondaryClick
    {
        add => AddHandler(SecondaryClickEvent, value);
        remove => RemoveHandler(SecondaryClickEvent, value);
    }

    public event RoutedEventHandler Closed
    {
        add => AddHandler(ClosedEvent, value);
        remove => RemoveHandler(ClosedEvent, value);
    }

    public void Show() => IsOpen = true;
    public void Close() => IsOpen = false;

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        Hook(ref _primary, "PART_Primary", OnPrimary);
        Hook(ref _secondary, "PART_Secondary", OnSecondary);
        Hook(ref _close, "PART_Close", (_, _) => Close());
        Visibility = IsOpen ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Hook(ref ButtonBase? field, string name, RoutedEventHandler handler)
    {
        if (field is not null) field.Click -= handler;
        field = GetTemplateChild(name) as ButtonBase;
        if (field is not null) field.Click += handler;
    }

    private void OnPrimary(object sender, RoutedEventArgs e)
    {
        RaiseEvent(new RoutedEventArgs(PrimaryClickEvent, this));
        Close();
    }

    private void OnSecondary(object sender, RoutedEventArgs e)
    {
        RaiseEvent(new RoutedEventArgs(SecondaryClickEvent, this));
        Close();
    }

    private static void OnIsOpenChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var toast = (ActionToast)d;
        var open = (bool)e.NewValue!;
        toast.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        toast._timer.Stop();
        if (open && toast.Timeout > TimeSpan.Zero)
        {
            toast._timer.Interval = toast.Timeout;
            toast._timer.Start();
        }
        else if (!open)
            toast.RaiseEvent(new RoutedEventArgs(ClosedEvent, toast));
    }
}
