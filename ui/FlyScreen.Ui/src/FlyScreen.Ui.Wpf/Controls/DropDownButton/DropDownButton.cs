using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace FlyScreen.Ui.Controls;

/// <summary>带下拉菜单的按钮，对标 WPF-UI DropDownButton。</summary>
public class DropDownButton : Button
{
    private ContextMenu? _attachedContextMenu;

    static DropDownButton()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(DropDownButton),
            new FrameworkPropertyMetadata(typeof(DropDownButton)));
    }

    public static readonly DependencyProperty FlyoutProperty =
        DependencyProperty.Register(nameof(Flyout), typeof(object), typeof(DropDownButton),
            new PropertyMetadata(null, OnFlyoutChanged));

    public static readonly DependencyProperty IsDropDownOpenProperty =
        DependencyProperty.Register(nameof(IsDropDownOpen), typeof(bool), typeof(DropDownButton),
            new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
                OnIsDropDownOpenChanged));

    public object? Flyout
    {
        get => GetValue(FlyoutProperty);
        set => SetValue(FlyoutProperty, value);
    }

    public bool IsDropDownOpen
    {
        get => (bool)GetValue(IsDropDownOpenProperty);
        set => SetValue(IsDropDownOpenProperty, value);
    }

    protected override void OnClick()
    {
        if (IsDropDownOpen)
            SetCurrentValue(IsDropDownOpenProperty, false);
        else
            SetCurrentValue(IsDropDownOpenProperty, true);
    }

    private static void OnFlyoutChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not DropDownButton btn)
            return;
        btn.DetachContextMenuHandlers();
        btn._attachedContextMenu = e.NewValue as ContextMenu;
        if (btn._attachedContextMenu is not null)
            PopupAssist.SetAutoDismiss(btn._attachedContextMenu, true);
        btn.AttachContextMenuHandlers();
    }

    private static void OnIsDropDownOpenChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not DropDownButton btn)
            return;
        var open = (bool)e.NewValue;
        if (btn.Flyout is ContextMenu menu)
        {
            if (open)
            {
                menu.PlacementTarget = btn;
                menu.Placement = PlacementMode.Bottom;
                menu.IsOpen = true;
            }
            else if (menu.IsOpen)
            {
                menu.IsOpen = false;
            }
        }
    }

    private void AttachContextMenuHandlers()
    {
        if (_attachedContextMenu is null)
            return;
        _attachedContextMenu.Opened += OnContextMenuOpened;
        _attachedContextMenu.Closed += OnContextMenuClosed;
    }

    private void DetachContextMenuHandlers()
    {
        if (_attachedContextMenu is null)
            return;
        _attachedContextMenu.Opened -= OnContextMenuOpened;
        _attachedContextMenu.Closed -= OnContextMenuClosed;
    }

    private void OnContextMenuOpened(object? sender, RoutedEventArgs e) =>
        SetCurrentValue(IsDropDownOpenProperty, true);

    private void OnContextMenuClosed(object? sender, RoutedEventArgs e) =>
        SetCurrentValue(IsDropDownOpenProperty, false);
}