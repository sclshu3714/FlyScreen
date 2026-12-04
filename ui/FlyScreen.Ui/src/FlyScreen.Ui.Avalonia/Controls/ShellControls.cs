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
        // None：不覆盖宿主 Background（Gallery 用主题 BackgroundBrush）；其它模式透明以露出 backdrop
        if (WindowBackdropType != WindowBackdropType.None)
            Background = Brushes.Transparent;
    }
}

/// <summary>支持拖动、最小化、最大化和关闭的自定义标题栏。</summary>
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
    private readonly ContentControl _trailing = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly global::Avalonia.Controls.TextBlock _title = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly TitleBarCaptionButton _min = new("─");
    private readonly TitleBarCaptionButton _max = new("☐");
    private readonly TitleBarCaptionButton _close = new("✕", isClose: true);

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
        var commands = new StackPanel { Orientation = Orientation.Horizontal, Children = { _min, _max, _close } };
        Grid.SetColumn(commands, 4); root.Children.Add(commands);
        Child = root;
        _min.Click += (_, _) => { if (TopLevel.GetTopLevel(this) is Window w) w.WindowState = WindowState.Minimized; };
        _max.Click += (_, _) => ToggleMaximize();
        _close.Click += (_, _) => (TopLevel.GetTopLevel(this) as Window)?.Close();
        PointerPressed += OnPointerPressed;
        AttachedToVisualTree += (_, _) =>
        {
            ThemeService.Changed += OnThemeChanged;
            ApplyThemeChrome();
        };
        DetachedFromVisualTree += (_, _) => ThemeService.Changed -= OnThemeChanged;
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

    private void OnThemeChanged(object? sender, Appearance.ApplicationTheme theme) => ApplyThemeChrome();

    private void Apply()
    {
        _title.Text = Title; _icon.Content = Icon; _header.Content = Header; _trailing.Content = TrailingContent;
        _min.IsVisible = ShowMinimize; _max.IsVisible = ShowMaximize; _close.IsVisible = ShowClose;
        ApplyThemeChrome();
    }

    private void ApplyThemeChrome()
    {
        // 未显式设背景时跟 Layer，与 WPF TitleBar 默认一致
        if (GetValue(BackgroundProperty) is null)
            Background = ResolveBrush("LayerBrush") ?? Brushes.Transparent;
        _title.Foreground = ResolveBrush("TextPrimaryBrush") ?? Brushes.Black;
        _min.RefreshTheme();
        _max.RefreshTheme();
        _close.RefreshTheme();
    }

    private IBrush? ResolveBrush(string key)
    {
        if (global::Avalonia.Application.Current?.TryGetResource(key, ActualThemeVariant, out var v) == true
            && v is IBrush b)
            return b;
        return null;
    }

    private void OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (TopLevel.GetTopLevel(this) is not Window window) return;
        // 标题栏按钮 / 主题切换等交互区不拖窗
        if (e.Source is InputElement el && el.GetVisualAncestors().Concat(new[] { el }).Any(v =>
                v is TitleBarCaptionButton or Button or TextBox or ComboBox
                    or global::Avalonia.Controls.Primitives.ToggleButton))
            return;
        if (e.ClickCount == 2 && ShowMaximize) ToggleMaximize();
        else if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) window.BeginMoveDrag(e);
    }

    private void ToggleMaximize()
    {
        if (TopLevel.GetTopLevel(this) is Window window)
            window.WindowState = window.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    }
}

/// <summary>标题栏系统按钮：透明底 + 主题悬停，对标 WPF FlyTitleBarCaptionButtonStyle。</summary>
internal sealed class TitleBarCaptionButton : Border
{
    private readonly global::Avalonia.Controls.TextBlock _glyph;
    private readonly bool _isClose;
    private bool _hovered;
    private bool _pressed;

    public TitleBarCaptionButton(string glyph, bool isClose = false)
    {
        _isClose = isClose;
        Width = 46;
        Height = 40;
        Cursor = new Cursor(StandardCursorType.Hand);
        Background = Brushes.Transparent;
        Child = _glyph = new global::Avalonia.Controls.TextBlock
        {
            Text = glyph,
            FontSize = 10,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };

        PointerEntered += (_, _) => { _hovered = true; ApplyState(); };
        PointerExited += (_, _) => { _hovered = false; _pressed = false; ApplyState(); };
        PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
            _pressed = true;
            ApplyState();
            e.Handled = true;
        };
        PointerReleased += (_, e) =>
        {
            var wasPressed = _pressed;
            _pressed = false;
            ApplyState();
            if (wasPressed && _hovered)
                Click?.Invoke(this, EventArgs.Empty);
            e.Handled = true;
        };
        RefreshTheme();
    }

    public event EventHandler? Click;

    public void RefreshTheme() => ApplyState();

    private void ApplyState()
    {
        var text = Resolve("TextPrimaryBrush") ?? Brushes.Black;
        var hover = Resolve("ControlFillHoverBrush") ?? new SolidColorBrush(Color.FromArgb(20, 0, 0, 0));
        var pressed = Resolve("ControlFillPressedBrush") ?? new SolidColorBrush(Color.FromArgb(40, 0, 0, 0));
        var danger = Resolve("DangerBrush") ?? Brushes.IndianRed;
        var onAccent = Resolve("TextOnAccentBrush") ?? Brushes.White;

        if (_isClose && (_hovered || _pressed))
        {
            Background = danger;
            _glyph.Foreground = onAccent;
            Opacity = _pressed ? 0.85 : 1;
            return;
        }

        Opacity = 1;
        _glyph.Foreground = text;
        Background = _pressed ? pressed : _hovered ? hover : Brushes.Transparent;
    }

    private IBrush? Resolve(string key)
    {
        if (global::Avalonia.Application.Current?.TryGetResource(key, ActualThemeVariant, out var v) == true
            && v is IBrush b)
            return b;
        return null;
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
