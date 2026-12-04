using System.Diagnostics;
using Avalonia;
using Avalonia.Controls.Primitives;
using FlyScreen.Ui.Appearance;

namespace FlyScreen.Ui.Avalonia.Controls;

/// <summary>超链接按钮，对标 WPF HyperlinkButton。</summary>
public class HyperlinkButton : Button
{
    public static readonly StyledProperty<Uri?> NavigateUriProperty =
        AvaloniaProperty.Register<HyperlinkButton, Uri?>(nameof(NavigateUri));

    public HyperlinkButton()
    {
        Appearance = ControlAppearance.Transparent;
    }

    public Uri? NavigateUri
    {
        get => GetValue(NavigateUriProperty);
        set => SetValue(NavigateUriProperty, value);
    }

    protected override void OnClick()
    {
        base.OnClick();
        if (NavigateUri is null)
            return;

        try
        {
            Process.Start(new ProcessStartInfo(NavigateUri.AbsoluteUri) { UseShellExecute = true });
        }
        catch
        {
            // 控件库不传播系统启动失败。
        }
    }
}

/// <summary>透明外观的导航锚点。</summary>
public class Anchor : HyperlinkButton
{
}

/// <summary>带下拉菜单的按钮。</summary>
public class DropDownButton : Button
{
    public new static readonly StyledProperty<object?> FlyoutProperty =
        AvaloniaProperty.Register<DropDownButton, object?>(nameof(Flyout));

    public static readonly StyledProperty<bool> IsDropDownOpenProperty =
        AvaloniaProperty.Register<DropDownButton, bool>(nameof(IsDropDownOpen));

    private global::Avalonia.Controls.ContextMenu? _menu;

    public new object? Flyout
    {
        get => GetValue(FlyoutProperty);
        set => SetValue(FlyoutProperty, value);
    }

    public bool IsDropDownOpen
    {
        get => GetValue(IsDropDownOpenProperty);
        set => SetValue(IsDropDownOpenProperty, value);
    }

    protected override void OnClick()
    {
        base.OnClick();
        SetCurrentValue(IsDropDownOpenProperty, !IsDropDownOpen);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == FlyoutProperty)
            AttachFlyout();
        else if (change.Property == IsDropDownOpenProperty)
            UpdateFlyout();
    }

    private void AttachFlyout()
    {
        if (_menu is not null)
        {
            _menu.Opened -= OnOpened;
            _menu.Closed -= OnClosed;
        }

        _menu = Flyout as global::Avalonia.Controls.ContextMenu;
        if (_menu is not null)
        {
            _menu.Opened += OnOpened;
            _menu.Closed += OnClosed;
        }
    }

    private void UpdateFlyout()
    {
        if (Flyout is global::Avalonia.Controls.ContextMenu menu)
        {
            if (IsDropDownOpen)
                menu.Open(this);
            else
                menu.Close();
        }
        else if (Flyout is Popup popup)
        {
            popup.PlacementTarget = this;
            popup.IsOpen = IsDropDownOpen;
        }
    }

    private void OnOpened(object? sender, EventArgs e) =>
        SetCurrentValue(IsDropDownOpenProperty, true);

    private void OnClosed(object? sender, EventArgs e) =>
        SetCurrentValue(IsDropDownOpenProperty, false);
}

/// <summary>主操作与下拉操作组合按钮。</summary>
public class SplitButton : Button
{
    public new static readonly StyledProperty<object?> FlyoutProperty =
        AvaloniaProperty.Register<SplitButton, object?>(nameof(Flyout));

    public static readonly StyledProperty<bool> IsDropDownOpenProperty =
        AvaloniaProperty.Register<SplitButton, bool>(nameof(IsDropDownOpen));

    public new object? Flyout
    {
        get => GetValue(FlyoutProperty);
        set => SetValue(FlyoutProperty, value);
    }

    public bool IsDropDownOpen
    {
        get => GetValue(IsDropDownOpenProperty);
        set => SetValue(IsDropDownOpenProperty, value);
    }

    /// <summary>打开或关闭下拉区域，供分体模板的下拉按钮调用。</summary>
    public void ToggleDropDown() => IsDropDownOpen = !IsDropDownOpen;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != IsDropDownOpenProperty)
            return;

        if (Flyout is global::Avalonia.Controls.ContextMenu menu)
        {
            if (IsDropDownOpen)
                menu.Open(this);
            else
                menu.Close();
        }
        else if (Flyout is Popup popup)
        {
            popup.PlacementTarget = this;
            popup.IsOpen = IsDropDownOpen;
        }
    }
}
