using FlyScreen.Ui.Appearance;
using FlyScreen.Ui.Icons;
using Microsoft.Maui.Controls.Shapes;

namespace FlyScreen.Ui.Maui.Controls;

public enum WindowBackdropType
{
    None,
    Auto,
    Mica,
    Acrylic,
    Tabbed
}

/// <summary>
/// MAUI 的 FluentWindow 页面近似。MAUI 不公开跨平台客户区/系统背景材质 API，
/// 因此背景类型仅作为宿主平台可消费的状态。
/// </summary>
public class FluentWindow : ContentPage
{
    public static readonly BindableProperty ExtendsContentIntoTitleBarProperty =
        BindableProperty.Create(nameof(ExtendsContentIntoTitleBar), typeof(bool), typeof(FluentWindow), true);
    public static readonly BindableProperty WallpaperSourceProperty =
        BindableProperty.Create(nameof(WallpaperSource), typeof(ImageSource), typeof(FluentWindow), propertyChanged: Changed);
    public static readonly BindableProperty SurfaceOpacityProperty =
        BindableProperty.Create(nameof(SurfaceOpacity), typeof(double), typeof(FluentWindow), 1d, propertyChanged: Changed);
    public static readonly BindableProperty WindowBackdropTypeProperty =
        BindableProperty.Create(nameof(WindowBackdropType), typeof(WindowBackdropType), typeof(FluentWindow), WindowBackdropType.None);

    private readonly Grid _root = new();
    private readonly Microsoft.Maui.Controls.Image _wallpaper = new() { Aspect = Aspect.AspectFill };
    private readonly ContentView _surface = new();
    private object? _pageContent;

    public FluentWindow()
    {
        _root.Children.Add(_wallpaper);
        _root.Children.Add(_surface);
        base.Content = _root;
        FlyVisuals.TrackTheme(this, ApplyChrome);
    }

    public bool ExtendsContentIntoTitleBar { get => (bool)GetValue(ExtendsContentIntoTitleBarProperty); set => SetValue(ExtendsContentIntoTitleBarProperty, value); }
    public ImageSource? WallpaperSource { get => (ImageSource?)GetValue(WallpaperSourceProperty); set => SetValue(WallpaperSourceProperty, value); }
    public double SurfaceOpacity { get => (double)GetValue(SurfaceOpacityProperty); set => SetValue(SurfaceOpacityProperty, value); }
    public WindowBackdropType WindowBackdropType { get => (WindowBackdropType)GetValue(WindowBackdropTypeProperty); set => SetValue(WindowBackdropTypeProperty, value); }

    public new object? Content
    {
        get => _pageContent;
        set
        {
            if (ReferenceEquals(value, _root)) return;
            _pageContent = value;
            _surface.Content = FlyVisuals.ToView(value);
        }
    }

    private static void Changed(BindableObject bindable, object oldValue, object newValue) => ((FluentWindow)bindable).ApplyChrome();
    private void ApplyChrome()
    {
        _wallpaper.Source = WallpaperSource;
        _wallpaper.IsVisible = WallpaperSource is not null;
        _surface.Opacity = Math.Clamp(SurfaceOpacity, 0, 1);
        BackgroundColor = WindowBackdropType == WindowBackdropType.None
            ? ThemeColors.Get("Background", Colors.White)
            : Colors.Transparent;
    }
}

/// <summary>MAUI 页面内标题栏；窗口命令通过事件交给宿主处理。系统按钮 Bracket 贴顶共边；最大化/还原图标互切。</summary>
public class TitleBar : Grid
{
    public static readonly BindableProperty TitleProperty = BindableProperty.Create(nameof(Title), typeof(string), typeof(TitleBar), string.Empty, propertyChanged: Changed);
    public static readonly BindableProperty IconProperty = BindableProperty.Create(nameof(Icon), typeof(object), typeof(TitleBar), propertyChanged: Changed);
    public static readonly BindableProperty HeaderProperty = BindableProperty.Create(nameof(Header), typeof(object), typeof(TitleBar), propertyChanged: Changed);
    public static readonly BindableProperty TrailingContentProperty = BindableProperty.Create(nameof(TrailingContent), typeof(object), typeof(TitleBar), propertyChanged: Changed);
    public static readonly BindableProperty ShowMinimizeProperty = BindableProperty.Create(nameof(ShowMinimize), typeof(bool), typeof(TitleBar), true, propertyChanged: Changed);
    public static readonly BindableProperty ShowMaximizeProperty = BindableProperty.Create(nameof(ShowMaximize), typeof(bool), typeof(TitleBar), true, propertyChanged: Changed);
    public static readonly BindableProperty ShowCloseProperty = BindableProperty.Create(nameof(ShowClose), typeof(bool), typeof(TitleBar), true, propertyChanged: Changed);
    public static readonly BindableProperty IsMaximizedProperty = BindableProperty.Create(nameof(IsMaximized), typeof(bool), typeof(TitleBar), false, propertyChanged: OnMaximizedChanged);

    private readonly ContentView _icon = new();
    private readonly Label _title = new() { VerticalTextAlignment = TextAlignment.Center };
    private readonly ContentView _header = new();
    private readonly ContentView _trailing = new();
    private readonly Button _min = CreateCaptionButton(Symbol.WindowMinimize);
    private readonly Button _max = CreateCaptionButton(Symbol.WindowMaximize);
    private readonly Button _close = CreateCaptionButton(Symbol.Close);

    public TitleBar()
    {
        HeightRequest = 40;
        ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
        ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
        ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
        ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
        ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
        Children.Add(_icon);
        Grid.SetColumn(_title, 1); Children.Add(_title);
        Grid.SetColumn(_header, 2); Children.Add(_header);
        Grid.SetColumn(_trailing, 3); Children.Add(_trailing);
        var commands = new HorizontalStackLayout
        {
            Spacing = 0,
            VerticalOptions = LayoutOptions.Start,
            Children = { _min, _max, _close }
        };
        Grid.SetColumn(commands, 4); Children.Add(commands);
        _min.Clicked += (_, _) => MinimizeRequested?.Invoke(this, EventArgs.Empty);
        _max.Clicked += (_, _) =>
        {
            IsMaximized = !IsMaximized;
            MaximizeRequested?.Invoke(this, EventArgs.Empty);
        };
        _close.Clicked += (_, _) => CloseRequested?.Invoke(this, EventArgs.Empty);
        ThemeService.Changed += (_, _) => ApplyThemeChrome();
        Apply();
        SyncMaximizeIcon();
    }

    public string Title { get => (string)GetValue(TitleProperty); set => SetValue(TitleProperty, value); }
    public object? Icon { get => GetValue(IconProperty); set => SetValue(IconProperty, value); }
    public object? Header { get => GetValue(HeaderProperty); set => SetValue(HeaderProperty, value); }
    public object? TrailingContent { get => GetValue(TrailingContentProperty); set => SetValue(TrailingContentProperty, value); }
    public bool ShowMinimize { get => (bool)GetValue(ShowMinimizeProperty); set => SetValue(ShowMinimizeProperty, value); }
    public bool ShowMaximize { get => (bool)GetValue(ShowMaximizeProperty); set => SetValue(ShowMaximizeProperty, value); }
    public bool ShowClose { get => (bool)GetValue(ShowCloseProperty); set => SetValue(ShowCloseProperty, value); }
    /// <summary>宿主可绑定窗口最大化状态；点击最大化按钮也会本地切换以刷新图标。</summary>
    public bool IsMaximized { get => (bool)GetValue(IsMaximizedProperty); set => SetValue(IsMaximizedProperty, value); }
    public event EventHandler? MinimizeRequested;
    public event EventHandler? MaximizeRequested;
    public event EventHandler? CloseRequested;

    private static Button CreateCaptionButton(Symbol symbol) => new()
    {
        Appearance = ControlAppearance.Transparent,
        Bracket = ButtonBracketKind.Bottom,
        BracketRadius = 5,
        BracketStrokeThickness = 0,
        ShowContent = false,
        Icon = new SymbolIcon(symbol) { IconSize = 12 },
        WidthRequest = 46,
        HeightRequest = 28,
        Padding = new Thickness(0),
        VerticalOptions = LayoutOptions.Start
    };

    private static void Changed(BindableObject bindable, object oldValue, object newValue) => ((TitleBar)bindable).Apply();
    private static void OnMaximizedChanged(BindableObject bindable, object oldValue, object newValue) =>
        ((TitleBar)bindable).SyncMaximizeIcon();

    private void Apply()
    {
        _title.Text = Title; _icon.Content = FlyVisuals.ToView(Icon); _header.Content = FlyVisuals.ToView(Header); _trailing.Content = FlyVisuals.ToView(TrailingContent);
        _min.IsVisible = ShowMinimize; _max.IsVisible = ShowMaximize; _close.IsVisible = ShowClose;
        ApplyThemeChrome();
    }

    private void ApplyThemeChrome()
    {
        BackgroundColor = ThemeColors.Get("Layer", Colors.Transparent);
        _title.TextColor = ThemeColors.Get("TextPrimary", Colors.Black);
    }

    private void SyncMaximizeIcon()
    {
        if (_max.Icon is SymbolIcon icon)
            icon.Symbol = IsMaximized ? Symbol.WindowRestore : Symbol.WindowMaximize;
        else
            _max.Icon = new SymbolIcon(IsMaximized ? Symbol.WindowRestore : Symbol.WindowMaximize) { IconSize = 12 };
    }
}

/// <summary>客户区边框；MAUI 不暴露最大化非客户区，因此固定使用 Padding。</summary>
public class ClientAreaBorder : Border
{
    public static readonly BindableProperty MaximizedPaddingProperty =
        BindableProperty.Create(nameof(MaximizedPadding), typeof(Thickness), typeof(ClientAreaBorder), new Thickness(8));
    public Thickness MaximizedPadding { get => (Thickness)GetValue(MaximizedPaddingProperty); set => SetValue(MaximizedPaddingProperty, value); }

    public ClientAreaBorder()
    {
        StrokeThickness = 1;
        StrokeShape = new RoundRectangle { CornerRadius = 8 };
        FlyVisuals.TrackTheme(this, () => Stroke = ThemeColors.Get("StrokePrimary", Colors.Gray));
    }
}
