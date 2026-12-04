using System.Collections.Specialized;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using FlyScreen.Ui.Appearance;

namespace FlyScreen.Ui.Avalonia.Controls;

public enum ToolBarDisplayMode
{
    IconAndText,
    IconOnly,
    Auto
}

public enum ToolBarItemDock
{
    Left,
    Right
}

/// <summary>工具条：组合图标按钮，并保留 WPF 工具条的显示模式 API。</summary>
public class ToolBar : ItemsControl
{
    protected override Type StyleKeyOverride => typeof(ItemsControl);

    public static readonly StyledProperty<ToolBarDisplayMode> DisplayModeProperty =
        AvaloniaProperty.Register<ToolBar, ToolBarDisplayMode>(nameof(DisplayMode), ToolBarDisplayMode.Auto);

    public static readonly StyledProperty<ControlAppearance> ButtonAppearanceProperty =
        AvaloniaProperty.Register<ToolBar, ControlAppearance>(
            nameof(ButtonAppearance), ControlAppearance.Transparent);

    public static readonly StyledProperty<bool> IsOverflowOpenProperty =
        AvaloniaProperty.Register<ToolBar, bool>(nameof(IsOverflowOpen));

    public static readonly DirectProperty<ToolBar, bool> HasOverflowProperty =
        AvaloniaProperty.RegisterDirect<ToolBar, bool>(nameof(HasOverflow), bar => bar.HasOverflow);

    public static readonly AttachedProperty<ToolBarItemDock> DockProperty =
        AvaloniaProperty.RegisterAttached<ToolBar, AvaloniaObject, ToolBarItemDock>(
            "Dock", ToolBarItemDock.Left);

    private bool _hasOverflow;

    public ToolBar()
    {
        ItemsPanel = new FuncTemplate<Panel?>(() => new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 4
        });
        MinHeight = 40;
        Padding = new Thickness(4);
        if (Items is INotifyCollectionChanged changed)
            changed.CollectionChanged += (_, _) => ApplyItemSettings();
        AttachedToVisualTree += (_, _) => ApplyItemSettings();
    }

    public ToolBarDisplayMode DisplayMode
    {
        get => GetValue(DisplayModeProperty);
        set => SetValue(DisplayModeProperty, value);
    }

    public ControlAppearance ButtonAppearance
    {
        get => GetValue(ButtonAppearanceProperty);
        set => SetValue(ButtonAppearanceProperty, value);
    }

    public bool IsOverflowOpen
    {
        get => GetValue(IsOverflowOpenProperty);
        set => SetValue(IsOverflowOpenProperty, value);
    }

    public bool HasOverflow
    {
        get => _hasOverflow;
        private set => SetAndRaise(HasOverflowProperty, ref _hasOverflow, value);
    }

    public static void SetDock(AvaloniaObject element, ToolBarItemDock value) =>
        element.SetValue(DockProperty, value);

    public static ToolBarItemDock GetDock(AvaloniaObject element) =>
        element.GetValue(DockProperty);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == DisplayModeProperty || change.Property == ButtonAppearanceProperty)
            ApplyItemSettings();
    }

    private void ApplyItemSettings()
    {
        foreach (var item in ItemsView.OfType<ToolBarItem>())
        {
            item.Appearance = ButtonAppearance;
            item.ShowContent = DisplayMode != ToolBarDisplayMode.IconOnly || item.Icon is null;
        }
        HasOverflow = false;
        IsOverflowOpen = false;
    }
}

/// <summary>工具条项：图标、标题与命令。</summary>
public class ToolBarItem : Button
{
    public static readonly StyledProperty<object?> HeaderProperty =
        AvaloniaProperty.Register<ToolBarItem, object?>(nameof(Header));

    public static readonly StyledProperty<ToolBarItemDock> DockProperty =
        AvaloniaProperty.Register<ToolBarItem, ToolBarItemDock>(nameof(Dock), ToolBarItemDock.Left);

    public static readonly StyledProperty<bool> IsInOverflowProperty =
        AvaloniaProperty.Register<ToolBarItem, bool>(nameof(IsInOverflow));

    public object? Header
    {
        get => GetValue(HeaderProperty);
        set => SetValue(HeaderProperty, value);
    }

    public ToolBarItemDock Dock
    {
        get => GetValue(DockProperty);
        set => SetValue(DockProperty, value);
    }

    public bool IsInOverflow
    {
        get => GetValue(IsInOverflowProperty);
        internal set => SetValue(IsInOverflowProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == HeaderProperty)
            Content = Header;
        else if (change.Property == DockProperty)
            ToolBar.SetDock(this, Dock);
    }
}
