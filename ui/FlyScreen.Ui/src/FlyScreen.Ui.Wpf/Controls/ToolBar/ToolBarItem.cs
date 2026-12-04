using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using FlyScreen.Ui.Contracts;

namespace FlyScreen.Ui.Controls;

/// <summary>工具条项停靠方向。</summary>
public enum ToolBarItemDock
{
    Left,
    Right
}

/// <summary>工具条项：图标 + 文本，可左/右停靠。</summary>
public class ToolBarItem : Control, IIconControl
{
    static ToolBarItem()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(ToolBarItem),
            new FrameworkPropertyMetadata(typeof(ToolBarItem)));
    }

    public static readonly DependencyProperty HeaderProperty =
        DependencyProperty.Register(nameof(Header), typeof(object), typeof(ToolBarItem),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public static readonly DependencyProperty IconProperty =
        DependencyProperty.Register(nameof(Icon), typeof(object), typeof(ToolBarItem),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public static readonly DependencyProperty DockProperty =
        DependencyProperty.Register(nameof(Dock), typeof(ToolBarItemDock), typeof(ToolBarItem),
            new FrameworkPropertyMetadata(ToolBarItemDock.Left, FrameworkPropertyMetadataOptions.AffectsParentArrange));

    public static readonly DependencyProperty CommandProperty =
        DependencyProperty.Register(nameof(Command), typeof(ICommand), typeof(ToolBarItem));

    public static readonly DependencyProperty CommandParameterProperty =
        DependencyProperty.Register(nameof(CommandParameter), typeof(object), typeof(ToolBarItem));

    public static readonly DependencyProperty ShowContentProperty =
        DependencyProperty.Register(nameof(ShowContent), typeof(bool), typeof(ToolBarItem),
            new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public static readonly DependencyProperty IsInOverflowProperty =
        DependencyProperty.Register(nameof(IsInOverflow), typeof(bool), typeof(ToolBarItem),
            new PropertyMetadata(false));

    public static readonly RoutedEvent ClickEvent =
        EventManager.RegisterRoutedEvent(nameof(Click), RoutingStrategy.Bubble,
            typeof(RoutedEventHandler), typeof(ToolBarItem));

    public object? Header
    {
        get => GetValue(HeaderProperty);
        set => SetValue(HeaderProperty, value);
    }

    public object? Icon
    {
        get => GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }

    public ToolBarItemDock Dock
    {
        get => (ToolBarItemDock)GetValue(DockProperty);
        set => SetValue(DockProperty, value);
    }

    public ICommand? Command
    {
        get => (ICommand?)GetValue(CommandProperty);
        set => SetValue(CommandProperty, value);
    }

    public object? CommandParameter
    {
        get => GetValue(CommandParameterProperty);
        set => SetValue(CommandParameterProperty, value);
    }

    /// <summary>是否显示文本；工具条 Auto/IconOnly 时可能强制关闭。</summary>
    public bool ShowContent
    {
        get => (bool)GetValue(ShowContentProperty);
        set => SetValue(ShowContentProperty, value);
    }

    public bool IsInOverflow
    {
        get => (bool)GetValue(IsInOverflowProperty);
        internal set => SetValue(IsInOverflowProperty, value);
    }

    public event RoutedEventHandler Click
    {
        add => AddHandler(ClickEvent, value);
        remove => RemoveHandler(ClickEvent, value);
    }

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        if (GetTemplateChild("PART_Button") is System.Windows.Controls.Button btn)
        {
            btn.Click -= OnButtonClick;
            btn.Click += OnButtonClick;
        }
    }

    private void OnButtonClick(object sender, RoutedEventArgs e)
    {
        if (Command is { } cmd && cmd.CanExecute(CommandParameter))
            cmd.Execute(CommandParameter);
        RaiseEvent(new RoutedEventArgs(ClickEvent, this));
    }

    /// <summary>是否具备可折叠为纯图标的条件（有 Icon）。</summary>
    internal bool CanCollapseToIcon => Icon is not null;
}
