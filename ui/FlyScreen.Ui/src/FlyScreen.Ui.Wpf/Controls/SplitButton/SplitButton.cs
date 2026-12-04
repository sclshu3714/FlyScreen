using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace FlyScreen.Ui.Controls;

/// <summary>主操作 + 下拉分体按钮，对标 WPF-UI SplitButton。</summary>
public class SplitButton : Button
{
    private ContextMenu? _attachedContextMenu;
    private ToggleButton? _toggleButton;
    private bool _suppressPrimaryClick;

    static SplitButton()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(SplitButton),
            new FrameworkPropertyMetadata(typeof(SplitButton)));
    }

    public static readonly DependencyProperty FlyoutProperty =
        DependencyProperty.Register(nameof(Flyout), typeof(object), typeof(SplitButton),
            new PropertyMetadata(null, OnFlyoutChanged));

    public static readonly DependencyProperty IsDropDownOpenProperty =
        DependencyProperty.Register(nameof(IsDropDownOpen), typeof(bool), typeof(SplitButton),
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

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        if (_toggleButton is not null)
        {
            _toggleButton.PreviewMouseLeftButtonDown -= OnTogglePreviewMouseLeftButtonDown;
            _toggleButton.Click -= OnToggleClick;
        }

        _toggleButton = GetTemplateChild("PART_ToggleButton") as ToggleButton;
        if (_toggleButton is not null)
        {
            // 勿将 Preview 标为 Handled，否则 ToggleButton 收不到点击
            _toggleButton.PreviewMouseLeftButtonDown += OnTogglePreviewMouseLeftButtonDown;
            _toggleButton.Click += OnToggleClick;
        }
    }

    protected override void OnClick()
    {
        if (_suppressPrimaryClick)
        {
            _suppressPrimaryClick = false;
            return;
        }

        base.OnClick();
    }

    private void OnTogglePreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e) =>
        _suppressPrimaryClick = true;

    private void OnToggleClick(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        SetCurrentValue(IsDropDownOpenProperty, !IsDropDownOpen);
    }

    private static void OnFlyoutChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not SplitButton btn)
            return;
        btn.DetachContextMenuHandlers();
        btn._attachedContextMenu = e.NewValue as ContextMenu;
        if (btn._attachedContextMenu is not null)
            PopupAssist.SetAutoDismiss(btn._attachedContextMenu, true);
        btn.AttachContextMenuHandlers();
    }

    private static void OnIsDropDownOpenChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not SplitButton btn)
            return;
        var open = (bool)e.NewValue;
        if (btn._toggleButton is not null)
            btn._toggleButton.IsChecked = open;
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
