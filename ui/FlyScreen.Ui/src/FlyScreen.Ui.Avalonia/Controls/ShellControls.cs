using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.VisualTree;
using FlyScreen.Ui.Appearance;
using FlyScreen.Ui.Icons;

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
        // None：不覆盖宿主 Background（Gallery 用主题 BackgroundBrush）；其它模式透明以露出 backdrop
        if (WindowBackdropType != WindowBackdropType.None)
            Background = Brushes.Transparent;
    }
}

/// <summary>支持拖动、最小化、最大化和关闭的自定义标题栏。系统按钮 Bracket 贴顶共边；最大化/还原图标互切。</summary>
public class TitleBar : Border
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

    private readonly ContentControl _icon = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 8, 0) };
    private readonly ContentControl _header = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly ContentControl _trailing = new() { VerticalAlignment = VerticalAlignment.Top };
    private readonly global::Avalonia.Controls.TextBlock _title = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _min = CreateCaptionButton(Symbol.WindowMinimize);
    private readonly Button _max = CreateCaptionButton(Symbol.WindowMaximize);
    private readonly Button _close = CreateCaptionButton(Symbol.Close);
    private Window? _hostWindow;

    public TitleBar()
    {
        Height = 40;
        var root = new Grid();
        root.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
        root.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
        root.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
        root.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
        root.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
        root.Children.Add(_icon);
        Grid.SetColumn(_title, 1); root.Children.Add(_title);
        Grid.SetColumn(_header, 2); root.Children.Add(_header);
        Grid.SetColumn(_trailing, 3); root.Children.Add(_trailing);
        var commands = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Top,
            Children = { _min, _max, _close }
        };
        Grid.SetColumn(commands, 4); root.Children.Add(commands);
        Child = root;
        _min.Click += (_, _) => { if (TopLevel.GetTopLevel(this) is Window w) w.WindowState = WindowState.Minimized; };
        _max.Click += (_, _) => ToggleMaximize();
        _close.Click += (_, _) => (TopLevel.GetTopLevel(this) as Window)?.Close();
        _close.PointerEntered += (_, _) => _close.Appearance = ControlAppearance.Danger;
        _close.PointerExited += (_, _) => _close.Appearance = ControlAppearance.Transparent;
        PointerPressed += OnPointerPressed;
        AttachedToVisualTree += (_, _) =>
        {
            ThemeService.Changed += OnThemeChanged;
            AttachHostWindow();
            ApplyThemeChrome();
        };
        DetachedFromVisualTree += (_, _) =>
        {
            ThemeService.Changed -= OnThemeChanged;
            DetachHostWindow();
        };
        Apply();
        SyncMaximizeIcon();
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

    private static Button CreateCaptionButton(Symbol symbol) => new()
    {
        Appearance = ControlAppearance.Transparent,
        Bracket = ButtonBracketKind.Bottom,
        BracketRadius = 5,
        BracketStrokeThickness = 0,
        BorderThickness = new Thickness(0),
        ShowContent = false,
        Icon = new SymbolIcon { Symbol = symbol, IconSize = 12 },
        Width = 46,
        Height = 28,
        Padding = new Thickness(0),
        VerticalAlignment = VerticalAlignment.Top,
        Focusable = false
    };

    private void OnThemeChanged(object? sender, Appearance.ApplicationTheme theme) => ApplyThemeChrome();

    private void Apply()
    {
        _title.Text = Title; _icon.Content = Icon; _header.Content = Header; _trailing.Content = TrailingContent;
        _min.IsVisible = ShowMinimize; _max.IsVisible = ShowMaximize; _close.IsVisible = ShowClose;
        ApplyThemeChrome();
    }

    private void ApplyThemeChrome()
    {
        if (GetValue(BackgroundProperty) is null)
            Background = ResolveBrush("LayerBrush") ?? Brushes.Transparent;
        _title.Foreground = ResolveBrush("TextPrimaryBrush") ?? Brushes.Black;
    }

    private IBrush? ResolveBrush(string key)
    {
        if (global::Avalonia.Application.Current?.TryGetResource(key, ActualThemeVariant, out var v) == true
            && v is IBrush b)
            return b;
        return null;
    }

    private void AttachHostWindow()
    {
        DetachHostWindow();
        _hostWindow = TopLevel.GetTopLevel(this) as Window;
        if (_hostWindow is null) return;
        _hostWindow.PropertyChanged += OnHostPropertyChanged;
        SyncMaximizeIcon();
    }

    private void DetachHostWindow()
    {
        if (_hostWindow is not null)
            _hostWindow.PropertyChanged -= OnHostPropertyChanged;
        _hostWindow = null;
    }

    private void OnHostPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == Window.WindowStateProperty)
            SyncMaximizeIcon();
    }

    private void OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (TopLevel.GetTopLevel(this) is not Window window) return;
        if (e.Source is InputElement el && el.GetVisualAncestors().Concat(new[] { el }).Any(v =>
                v is Button or TextBox or ComboBox
                    or global::Avalonia.Controls.Primitives.ToggleButton))
            return;
        if (e.ClickCount == 2 && ShowMaximize) ToggleMaximize();
        else if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) window.BeginMoveDrag(e);
    }

    private void ToggleMaximize()
    {
        if (TopLevel.GetTopLevel(this) is Window window)
            window.WindowState = window.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        SyncMaximizeIcon();
    }

    private void SyncMaximizeIcon()
    {
        var maximized = (_hostWindow ?? TopLevel.GetTopLevel(this) as Window)?.WindowState == WindowState.Maximized;
        if (_max.Icon is SymbolIcon icon)
            icon.Symbol = maximized ? Symbol.WindowRestore : Symbol.WindowMaximize;
        else
            _max.Icon = new SymbolIcon
            {
                Symbol = maximized ? Symbol.WindowRestore : Symbol.WindowMaximize,
                IconSize = 12
            };
        ToolTip.SetTip(_max, maximized ? "还原" : "最大化");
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
