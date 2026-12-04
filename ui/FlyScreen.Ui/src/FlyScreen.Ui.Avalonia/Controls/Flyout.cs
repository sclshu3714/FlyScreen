using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Metadata;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Interactivity;

namespace FlyScreen.Ui.Avalonia.Controls;

/// <summary>
/// 浮出层，对标 WPF Flyout。
/// 扩展：<see cref="PlacementTarget"/> 显式锚点（为空锚定自身）；默认实心浮层。
/// </summary>
[TemplatePart("PART_Popup", typeof(Popup))]
public class Flyout : ContentControl
{
    public static readonly StyledProperty<bool> IsOpenProperty =
        AvaloniaProperty.Register<Flyout, bool>(nameof(IsOpen), defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<PlacementMode> PlacementProperty =
        AvaloniaProperty.Register<Flyout, PlacementMode>(nameof(Placement), PlacementMode.Bottom);

    public static readonly StyledProperty<Control?> PlacementTargetProperty =
        AvaloniaProperty.Register<Flyout, Control?>(nameof(PlacementTarget));

    public static readonly RoutedEvent<RoutedEventArgs> OpenedEvent =
        RoutedEvent.Register<Flyout, RoutedEventArgs>(nameof(Opened), RoutingStrategies.Bubble);

    public static readonly RoutedEvent<RoutedEventArgs> ClosedEvent =
        RoutedEvent.Register<Flyout, RoutedEventArgs>(nameof(Closed), RoutingStrategies.Bubble);

    private Popup? _popup;

    public bool IsOpen
    {
        get => GetValue(IsOpenProperty);
        set => SetValue(IsOpenProperty, value);
    }

    public PlacementMode Placement
    {
        get => GetValue(PlacementProperty);
        set => SetValue(PlacementProperty, value);
    }

    public Control? PlacementTarget
    {
        get => GetValue(PlacementTargetProperty);
        set => SetValue(PlacementTargetProperty, value);
    }

    public event EventHandler<RoutedEventArgs>? Opened
    {
        add => AddHandler(OpenedEvent, value);
        remove => RemoveHandler(OpenedEvent, value);
    }

    public event EventHandler<RoutedEventArgs>? Closed
    {
        add => AddHandler(ClosedEvent, value);
        remove => RemoveHandler(ClosedEvent, value);
    }

    public void Show() => SetCurrentValue(IsOpenProperty, true);

    public void Hide() => SetCurrentValue(IsOpenProperty, false);

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        if (_popup is not null)
            _popup.Closed -= OnPopupClosed;

        base.OnApplyTemplate(e);
        _popup = e.NameScope.Find<Popup>("PART_Popup");
        if (_popup is not null)
        {
            _popup.Closed += OnPopupClosed;
            SyncPopup();
        }
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsOpenProperty ||
            change.Property == PlacementProperty ||
            change.Property == PlacementTargetProperty)
            SyncPopup();
    }

    private void SyncPopup()
    {
        if (_popup is null) return;
        _popup.PlacementTarget = PlacementTarget ?? this;
        _popup.Placement = Placement;
        var open = IsOpen && VisualRoot is not null;
        if (_popup.IsOpen == open) return;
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
