using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.VisualTree;

namespace FlyScreen.Ui.Avalonia.Controls;

public enum WindowBackdropType
{
    None,
    Auto,
    Mica,
    Acrylic,
    Tabbed
}

/// <summary>Avalonia 无边框 Fluent 窗口近似，映射到平台透明级别提示。</summary>
public class FluentWindow : Window
{
    public static readonly StyledProperty<bool> ExtendsContentIntoTitleBarProperty =
        AvaloniaProperty.Register<FluentWindow, bool>(nameof(ExtendsContentIntoTitleBar), true);
    public static readonly StyledProperty<IImage?> WallpaperSourceProperty =
        AvaloniaProperty.Register<FluentWindow, IImage?>(nameof(WallpaperSource));
    public static readonly StyledProperty<double> SurfaceOpacityProperty =
        AvaloniaProperty.Register<FluentWindow, double>(nameof(SurfaceOpacity), 1d);
    public static readonly StyledProperty<WindowBackdropType> WindowBackdropTypeProperty =
        AvaloniaProperty.Register<FluentWindow, WindowBackdropType>(nameof(WindowBackdropType));

    public FluentWindow()
    {
        SystemDecorations = SystemDecorations.None;
        ExtendClientAreaToDecorationsHint = true;
        ExtendClientAreaChromeHints = ExtendClientAreaChromeHints.NoChrome;
        TransparencyBackgroundFallback = Brushes.Transparent;
        ApplyBackdrop();
    }

    public bool ExtendsContentIntoTitleBar { get => GetValue(ExtendsContentIntoTitleBarProperty); set => SetValue(ExtendsContentIntoTitleBarProperty, value); }
    public IImage? WallpaperSource { get => GetValue(WallpaperSourceProperty); set => SetValue(WallpaperSourceProperty, value); }
    public double SurfaceOpacity { get => GetValue(SurfaceOpacityProperty); set => SetValue(SurfaceOpacityProperty, value); }
    public WindowBackdropType WindowBackdropType { get => GetValue(WindowBackdropTypeProperty); set => SetValue(WindowBackdropTypeProperty, value); }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ExtendsContentIntoTitleBarProperty)
            ExtendClientAreaToDecorationsHint = ExtendsContentIntoTitleBar;
        else if (change.Property == WindowBackdropTypeProperty)
            ApplyBackdrop();
    }

    private void ApplyBackdrop()
    {
        TransparencyLevelHint = WindowBackdropType switch
        {
            WindowBackdropType.None => new[] { WindowTransparencyLevel.None },
            WindowBackdropType.Acrylic => new[] { WindowTransparencyLevel.AcrylicBlur, WindowTransparencyLevel.Blur, WindowTransparencyLevel.Transparent },
            _ => new[] { WindowTransparencyLevel.Mica, WindowTransparencyLevel.AcrylicBlur, WindowTransparencyLevel.Blur }
        };
        Background = WindowBackdropType == WindowBackdropType.None ? Brushes.White : Brushes.Transparent;
    }
}

/// <summary>支持拖动、最小化、最大化和关闭的自定义标题栏。</summary>
public class TitleBar : Grid
{
    public static readonly StyledProperty<string> TitleProperty =
        AvaloniaProperty.Register<TitleBar, string>(nameof(Title), string.Empty);
    public static readonly StyledProperty<object?> IconProperty =
        AvaloniaProperty.Register<TitleBar, object?>(nameof(Icon));
    public static readonly StyledProperty<object?> HeaderProperty =
        AvaloniaProperty.Register<TitleBar, object?>(nameof(Header));
    public static readonly StyledProperty<object?> TrailingContentProperty =
        AvaloniaProperty.Register<TitleBar, object?>(nameof(TrailingContent));
    public static readonly StyledProperty<bool> ShowMinimizeProperty =
        AvaloniaProperty.Register<TitleBar, bool>(nameof(ShowMinimize), true);
    public static readonly StyledProperty<bool> ShowMaximizeProperty =
        AvaloniaProperty.Register<TitleBar, bool>(nameof(ShowMaximize), true);
    public static readonly StyledProperty<bool> ShowCloseProperty =
        AvaloniaProperty.Register<TitleBar, bool>(nameof(ShowClose), true);

    private readonly ContentControl _icon = new();
    private readonly ContentControl _header = new();
    private readonly ContentControl _trailing = new();
    private readonly global::Avalonia.Controls.TextBlock _title = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _min = new() { Content = "—", Width = 46 };
    private readonly Button _max = new() { Content = "□", Width = 46 };
    private readonly Button _close = new() { Content = "×", Width = 46 };

    public TitleBar()
    {
        Height = 40;
        ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
        ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
        ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
        ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
        ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
        Children.Add(_icon);
        Grid.SetColumn(_title, 1); Children.Add(_title);
        Grid.SetColumn(_header, 2); Children.Add(_header);
        Grid.SetColumn(_trailing, 3); Children.Add(_trailing);
        var commands = new StackPanel { Orientation = Orientation.Horizontal, Children = { _min, _max, _close } };
        Grid.SetColumn(commands, 4); Children.Add(commands);
        _min.Click += (_, _) => { if (TopLevel.GetTopLevel(this) is Window w) w.WindowState = WindowState.Minimized; };
        _max.Click += (_, _) => ToggleMaximize();
        _close.Click += (_, _) => (TopLevel.GetTopLevel(this) as Window)?.Close();
        PointerPressed += OnPointerPressed;
        Apply();
    }

    public string Title { get => GetValue(TitleProperty); set => SetValue(TitleProperty, value); }
    public object? Icon { get => GetValue(IconProperty); set => SetValue(IconProperty, value); }
    public object? Header { get => GetValue(HeaderProperty); set => SetValue(HeaderProperty, value); }
    public object? TrailingContent { get => GetValue(TrailingContentProperty); set => SetValue(TrailingContentProperty, value); }
    public bool ShowMinimize { get => GetValue(ShowMinimizeProperty); set => SetValue(ShowMinimizeProperty, value); }
    public bool ShowMaximize { get => GetValue(ShowMaximizeProperty); set => SetValue(ShowMaximizeProperty, value); }
    public bool ShowClose { get => GetValue(ShowCloseProperty); set => SetValue(ShowCloseProperty, value); }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == TitleProperty || change.Property == IconProperty || change.Property == HeaderProperty ||
            change.Property == TrailingContentProperty || change.Property == ShowMinimizeProperty ||
            change.Property == ShowMaximizeProperty || change.Property == ShowCloseProperty) Apply();
    }

    private void Apply()
    {
        _title.Text = Title; _icon.Content = Icon; _header.Content = Header; _trailing.Content = TrailingContent;
        _min.IsVisible = ShowMinimize; _max.IsVisible = ShowMaximize; _close.IsVisible = ShowClose;
    }

    private void OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (TopLevel.GetTopLevel(this) is not Window window) return;
        if (e.ClickCount == 2 && ShowMaximize) ToggleMaximize();
        else if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) window.BeginMoveDrag(e);
    }

    private void ToggleMaximize()
    {
        if (TopLevel.GetTopLevel(this) is Window window)
            window.WindowState = window.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    }
}

/// <summary>最大化时为客户区自动增加安全边距。</summary>
public class ClientAreaBorder : Border
{
    public static readonly StyledProperty<Thickness> MaximizedPaddingProperty =
        AvaloniaProperty.Register<ClientAreaBorder, Thickness>(nameof(MaximizedPadding), new Thickness(8));
    private Thickness _normalPadding;

    public Thickness MaximizedPadding { get => GetValue(MaximizedPaddingProperty); set => SetValue(MaximizedPaddingProperty, value); }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _normalPadding = Padding;
        if (TopLevel.GetTopLevel(this) is Window window)
        {
            window.PropertyChanged += WindowChanged;
            Sync(window);
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        if (TopLevel.GetTopLevel(this) is Window window) window.PropertyChanged -= WindowChanged;
        base.OnDetachedFromVisualTree(e);
    }

    private void WindowChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (sender is Window window && e.Property == Window.WindowStateProperty) Sync(window);
    }

    private void Sync(Window window) => Padding = window.WindowState == WindowState.Maximized ? MaximizedPadding : _normalPadding;
}
