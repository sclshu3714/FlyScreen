using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace FlyScreen.Ui.Controls;

/// <summary>
/// 浮出层，对标 WPF-UI Flyout。
/// 扩展：默认实心浮层（ThemeAssist.IsFlyout），避免 Wallpaper 透底不可读。
/// </summary>
[TemplatePart(Name = "PART_Popup", Type = typeof(Popup))]
public class Flyout : ContentControl
{
    private Popup? _popup;

    static Flyout()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(Flyout),
            new FrameworkPropertyMetadata(typeof(Flyout)));
    }

    public static readonly DependencyProperty IsOpenProperty =
        DependencyProperty.Register(nameof(IsOpen), typeof(bool), typeof(Flyout),
            new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnIsOpenChanged));

    public static readonly DependencyProperty PlacementProperty =
        DependencyProperty.Register(nameof(Placement), typeof(PlacementMode), typeof(Flyout),
            new PropertyMetadata(PlacementMode.Bottom));

    public static readonly DependencyProperty PlacementTargetProperty =
        DependencyProperty.Register(nameof(PlacementTarget), typeof(UIElement), typeof(Flyout));

    public static readonly RoutedEvent OpenedEvent =
        EventManager.RegisterRoutedEvent(nameof(Opened), RoutingStrategy.Bubble, typeof(RoutedEventHandler), typeof(Flyout));

    public static readonly RoutedEvent ClosedEvent =
        EventManager.RegisterRoutedEvent(nameof(Closed), RoutingStrategy.Bubble, typeof(RoutedEventHandler), typeof(Flyout));

    public bool IsOpen
    {
        get => (bool)GetValue(IsOpenProperty);
        set => SetValue(IsOpenProperty, value);
    }

    public PlacementMode Placement
    {
        get => (PlacementMode)GetValue(PlacementProperty);
        set => SetValue(PlacementProperty, value);
    }

    /// <summary>扩展：显式锚点；为空时锚定自身。</summary>
    public UIElement? PlacementTarget
    {
        get => (UIElement?)GetValue(PlacementTargetProperty);
        set => SetValue(PlacementTargetProperty, value);
    }

    public event RoutedEventHandler Opened
    {
        add => AddHandler(OpenedEvent, value);
        remove => RemoveHandler(OpenedEvent, value);
    }

    public event RoutedEventHandler Closed
    {
        add => AddHandler(ClosedEvent, value);
        remove => RemoveHandler(ClosedEvent, value);
    }

    public override void OnApplyTemplate()
    {
        if (_popup is not null)
            _popup.Closed -= OnPopupClosed;

        base.OnApplyTemplate();
        _popup = GetTemplateChild("PART_Popup") as Popup;
        if (_popup is not null)
        {
            _popup.Closed += OnPopupClosed;
            SyncPopup();
        }
    }

    private static void OnIsOpenChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is Flyout flyout)
            flyout.SyncPopup();
    }

    private void SyncPopup()
    {
        if (_popup is null) return;
        _popup.PlacementTarget = PlacementTarget ?? this;
        _popup.Placement = Placement;
        var open = IsOpen;
        if (_popup.IsOpen != open)
            _popup.IsOpen = open;
        if (open)
            RaiseEvent(new RoutedEventArgs(OpenedEvent, this));
    }

    private void OnPopupClosed(object? sender, EventArgs e)
    {
        if (IsOpen)
            SetCurrentValue(IsOpenProperty, false);
        RaiseEvent(new RoutedEventArgs(ClosedEvent, this));
    }
}
