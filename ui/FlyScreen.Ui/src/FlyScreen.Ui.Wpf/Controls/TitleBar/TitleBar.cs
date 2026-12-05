using System.Windows;
using System.Windows.Input;
using FlyScreen.Ui.Icons;

namespace FlyScreen.Ui.Controls;

/// <summary>自定义标题栏，对标 WPF-UI TitleBar。系统按钮 Bracket 贴顶共边；最大化/还原图标互切。</summary>
public class TitleBar : System.Windows.Controls.Control
{
    private Button? _maximizeButton;
    private Window? _hostWindow;

    static TitleBar()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(TitleBar),
            new FrameworkPropertyMetadata(typeof(TitleBar)));
    }

    public static readonly DependencyProperty TitleProperty =
        DependencyProperty.Register(nameof(Title), typeof(string), typeof(TitleBar),
            new PropertyMetadata(string.Empty));

    public static readonly DependencyProperty IconProperty =
        DependencyProperty.Register(nameof(Icon), typeof(object), typeof(TitleBar));

    public static readonly DependencyProperty HeaderProperty =
        DependencyProperty.Register(nameof(Header), typeof(object), typeof(TitleBar));

    public static readonly DependencyProperty TrailingContentProperty =
        DependencyProperty.Register(nameof(TrailingContent), typeof(object), typeof(TitleBar));

    public static readonly DependencyProperty ShowMinimizeProperty =
        DependencyProperty.Register(nameof(ShowMinimize), typeof(bool), typeof(TitleBar),
            new PropertyMetadata(true));

    public static readonly DependencyProperty ShowMaximizeProperty =
        DependencyProperty.Register(nameof(ShowMaximize), typeof(bool), typeof(TitleBar),
            new PropertyMetadata(true));

    public static readonly DependencyProperty ShowCloseProperty =
        DependencyProperty.Register(nameof(ShowClose), typeof(bool), typeof(TitleBar),
            new PropertyMetadata(true));

    public string Title
    {
        get => (string)GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public object? Icon
    {
        get => GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }

    public object? Header
    {
        get => GetValue(HeaderProperty);
        set => SetValue(HeaderProperty, value);
    }

    public object? TrailingContent
    {
        get => GetValue(TrailingContentProperty);
        set => SetValue(TrailingContentProperty, value);
    }

    public bool ShowMinimize
    {
        get => (bool)GetValue(ShowMinimizeProperty);
        set => SetValue(ShowMinimizeProperty, value);
    }

    public bool ShowMaximize
    {
        get => (bool)GetValue(ShowMaximizeProperty);
        set => SetValue(ShowMaximizeProperty, value);
    }

    public bool ShowClose
    {
        get => (bool)GetValue(ShowCloseProperty);
        set => SetValue(ShowCloseProperty, value);
    }

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        DetachHostWindow();

        if (GetTemplateChild("PART_Minimize") is Button min)
            min.Click += (_, _) =>
            {
                var w = Window.GetWindow(this);
                if (w is not null) SystemCommands.MinimizeWindow(w);
            };

        _maximizeButton = GetTemplateChild("PART_Maximize") as Button;
        if (_maximizeButton is not null)
            _maximizeButton.Click += (_, _) => ToggleMaximize();

        if (GetTemplateChild("PART_Close") is Button close)
            close.Click += (_, _) =>
            {
                var w = Window.GetWindow(this);
                if (w is not null) SystemCommands.CloseWindow(w);
            };

        MouseLeftButtonDown += OnDrag;
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        SyncMaximizeIcon();
    }

    private void OnLoaded(object sender, RoutedEventArgs e) => AttachHostWindow();

    private void OnUnloaded(object sender, RoutedEventArgs e) => DetachHostWindow();

    private void AttachHostWindow()
    {
        DetachHostWindow();
        _hostWindow = Window.GetWindow(this);
        if (_hostWindow is null) return;
        _hostWindow.StateChanged += OnHostStateChanged;
        SyncMaximizeIcon();
    }

    private void DetachHostWindow()
    {
        if (_hostWindow is not null)
            _hostWindow.StateChanged -= OnHostStateChanged;
        _hostWindow = null;
    }

    private void OnHostStateChanged(object? sender, EventArgs e) => SyncMaximizeIcon();

    private void ToggleMaximize()
    {
        var w = Window.GetWindow(this);
        if (w is null) return;
        if (w.WindowState == WindowState.Maximized)
            SystemCommands.RestoreWindow(w);
        else
            SystemCommands.MaximizeWindow(w);
        SyncMaximizeIcon();
    }

    private void SyncMaximizeIcon()
    {
        if (_maximizeButton is null) return;
        var maximized = (_hostWindow ?? Window.GetWindow(this))?.WindowState == WindowState.Maximized;
        _maximizeButton.Icon = new SymbolIcon(maximized ? Symbol.WindowRestore : Symbol.WindowMaximize)
        {
            FontSize = 12
        };
        _maximizeButton.ToolTip = maximized ? "还原" : "最大化";
    }

    private void OnDrag(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2 && ShowMaximize)
        {
            ToggleMaximize();
            return;
        }

        if (e.LeftButton == MouseButtonState.Pressed)
            Window.GetWindow(this)?.DragMove();
    }
}
