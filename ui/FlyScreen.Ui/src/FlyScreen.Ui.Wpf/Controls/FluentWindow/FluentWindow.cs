using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shell;
using FlyScreen.Ui.Appearance;
using FlyScreen.Ui.Themes;

namespace FlyScreen.Ui.Controls;

/// <summary>窗口背景材质，对标 WPF-UI WindowBackdropType。</summary>
public enum WindowBackdropType
{
    None,
    Auto,
    Mica,
    Acrylic,
    Tabbed
}

/// <summary>Fluent 窗口基类，对标 WPF-UI FluentWindow；支持背景图主题壁纸层。</summary>
public class FluentWindow : Window
{
    private Grid? _root;
    private System.Windows.Controls.Image? _wallpaper;
    private Border? _surfaceTint;
    private Border? _backdropLayer;
    private Border? _windowBorder;
    private ContentPresenter? _contentHost;
    private bool _syncingContent;

    static FluentWindow()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(FluentWindow),
            new FrameworkPropertyMetadata(typeof(FluentWindow)));
    }

    public FluentWindow()
    {
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.CanResize;
        WindowChrome.SetWindowChrome(this, new WindowChrome
        {
            CaptionHeight = 0,
            CornerRadius = new CornerRadius(8),
            // 非 0：保留系统外框能力；主题描边仍由 _windowBorder 绘制
            GlassFrameThickness = new Thickness(1),
            ResizeBorderThickness = new Thickness(6),
            UseAeroCaptionButtons = false
        });
        Loaded += OnLoaded;
        StateChanged += (_, _) => SyncWindowBorder();
        SourceInitialized += (_, _) => ApplyWindowBackdrop();
    }

    public static readonly DependencyProperty ExtendsContentIntoTitleBarProperty =
        DependencyProperty.Register(nameof(ExtendsContentIntoTitleBar), typeof(bool), typeof(FluentWindow),
            new PropertyMetadata(true));

    public static readonly DependencyProperty WallpaperSourceProperty =
        DependencyProperty.Register(nameof(WallpaperSource), typeof(ImageSource), typeof(FluentWindow),
            new PropertyMetadata(null, OnWallpaperSourceChanged));

    /// <summary>
    /// 窗体内容表面默认不透明度（背景图主题下作用于半透明衬底；1=不透明）。
    /// </summary>
    public static readonly DependencyProperty SurfaceOpacityProperty =
        DependencyProperty.Register(nameof(SurfaceOpacity), typeof(double), typeof(FluentWindow),
            new PropertyMetadata(1d, OnSurfaceOpacityChanged));

    public static readonly DependencyProperty WindowBackdropTypeProperty =
        DependencyProperty.Register(nameof(WindowBackdropType), typeof(WindowBackdropType), typeof(FluentWindow),
            new PropertyMetadata(WindowBackdropType.None, OnBackdropChanged));

    public bool ExtendsContentIntoTitleBar
    {
        get => (bool)GetValue(ExtendsContentIntoTitleBarProperty);
        set => SetValue(ExtendsContentIntoTitleBarProperty, value);
    }

    /// <summary>本窗壁纸；为空时回退 <see cref="ThemeService.WallpaperImage"/>。</summary>
    public ImageSource? WallpaperSource
    {
        get => (ImageSource?)GetValue(WallpaperSourceProperty);
        set => SetValue(WallpaperSourceProperty, value);
    }

    public double SurfaceOpacity
    {
        get => (double)GetValue(SurfaceOpacityProperty);
        set => SetValue(SurfaceOpacityProperty, value);
    }

    public WindowBackdropType WindowBackdropType
    {
        get => (WindowBackdropType)GetValue(WindowBackdropTypeProperty);
        set => SetValue(WindowBackdropTypeProperty, value);
    }

    /// <summary>由 ThemeService 调用，刷新壁纸与表面色。</summary>
    public void ApplyThemeChrome(ApplicationTheme theme, ImageSource? globalWallpaper)
    {
        EnsureStructure();
        var image = WallpaperSource ?? globalWallpaper;
        var wallpaperMode = theme == ApplicationTheme.Wallpaper && image is not null;
        var backdrop = ResolveBackdrop();

        if (_wallpaper is not null)
        {
            _wallpaper.Source = wallpaperMode ? image : null;
            _wallpaper.Visibility = wallpaperMode ? Visibility.Visible : Visibility.Collapsed;
        }

        if (_backdropLayer is not null)
        {
            var useAcrylic = !wallpaperMode && backdrop is WindowBackdropType.Acrylic or WindowBackdropType.Auto;
            _backdropLayer.Effect = useAcrylic ? new BlurEffect { Radius = 40 } : null;
            _backdropLayer.Background = useAcrylic
                ? new SolidColorBrush(Color.FromArgb(0x66, 0xFF, 0xFF, 0xFF))
                : Brushes.Transparent;
            _backdropLayer.Visibility = useAcrylic ? Visibility.Visible : Visibility.Collapsed;
        }

        if (_surfaceTint is not null)
        {
            if (TryFindResource("BackgroundBrush") is Brush tint)
                _surfaceTint.Background = tint;
            _surfaceTint.Opacity = wallpaperMode ? Math.Clamp(SurfaceOpacity, 0, 1) : 1;
            _surfaceTint.Visibility = wallpaperMode ? Visibility.Visible : Visibility.Collapsed;
        }

        Background = wallpaperMode || backdrop != WindowBackdropType.None
            ? Brushes.Transparent
            : TryFindResource("BackgroundBrush") as Brush ?? Brushes.White;

        SyncWindowBorder();
        ApplyWindowBackdrop();
    }

    /// <summary>WindowStyle.None 时系统不画 BorderBrush，用客户区内描边接主题色；最大化隐藏。</summary>
    private void SyncWindowBorder()
    {
        if (_windowBorder is null) return;

        var brush = BorderBrush
                     ?? TryFindResource("StrokePrimaryBrush") as Brush
                     ?? Brushes.Gray;
        _windowBorder.BorderBrush = brush;

        var thickness = WindowState == WindowState.Maximized
            ? default
            : (BorderThickness == default ? new Thickness(1) : BorderThickness);
        _windowBorder.BorderThickness = thickness;
        _windowBorder.CornerRadius = WindowState == WindowState.Maximized
            ? default
            : new CornerRadius(8);
    }

    private WindowBackdropType ResolveBackdrop() =>
        WindowBackdropType == WindowBackdropType.Auto ? WindowBackdropType.Mica : WindowBackdropType;

    protected override void OnContentChanged(object oldContent, object newContent)
    {
        if (_syncingContent)
        {
            base.OnContentChanged(oldContent, newContent);
            return;
        }

        EnsureStructure();
        if (!ReferenceEquals(newContent, _root) && _contentHost is not null)
        {
            _contentHost.Content = newContent;
            _syncingContent = true;
            Content = _root;
            _syncingContent = false;
            return;
        }

        base.OnContentChanged(oldContent, newContent);
    }

    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property == BorderBrushProperty || e.Property == BorderThicknessProperty)
            SyncWindowBorder();
    }

    private void OnLoaded(object sender, RoutedEventArgs e) =>
        ApplyThemeChrome(ThemeService.Current, ThemeService.WallpaperImage);

    private static void OnWallpaperSourceChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is FluentWindow w)
            w.ApplyThemeChrome(ThemeService.Current, ThemeService.WallpaperImage);
    }

    private static void OnSurfaceOpacityChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is FluentWindow w && w._surfaceTint is not null && ThemeService.Current == ApplicationTheme.Wallpaper)
            w._surfaceTint.Opacity = Math.Clamp((double)e.NewValue, 0, 1);
    }

    private static void OnBackdropChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is FluentWindow w)
            w.ApplyThemeChrome(ThemeService.Current, ThemeService.WallpaperImage);
    }

    private void EnsureStructure()
    {
        if (_root is not null) return;

        _wallpaper = new System.Windows.Controls.Image
        {
            Stretch = Stretch.UniformToFill,
            Visibility = Visibility.Collapsed
        };
        _backdropLayer = new Border
        {
            Visibility = Visibility.Collapsed,
            IsHitTestVisible = false
        };
        _surfaceTint = new Border
        {
            Visibility = Visibility.Collapsed,
            IsHitTestVisible = false
        };
        _contentHost = new ContentPresenter();
        // 最上层描边：不挡命中，主题色随 BorderBrush / StrokePrimaryBrush
        _windowBorder = new Border
        {
            Background = Brushes.Transparent,
            IsHitTestVisible = false,
            SnapsToDevicePixels = true,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8)
        };
        _root = new Grid();
        _root.Children.Add(_wallpaper);
        _root.Children.Add(_backdropLayer);
        _root.Children.Add(_surfaceTint);
        _root.Children.Add(_contentHost);
        _root.Children.Add(_windowBorder);
        SyncWindowBorder();

        if (Content is not null && !ReferenceEquals(Content, _root))
        {
            var existing = Content;
            _syncingContent = true;
            _contentHost.Content = existing;
            Content = _root;
            _syncingContent = false;
        }
    }

    private void ApplyWindowBackdrop()
    {
        var backdrop = ResolveBackdrop();
        if (!IsInitialized || backdrop is WindowBackdropType.None or WindowBackdropType.Acrylic)
            return;

        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;

        // DWMWA_SYSTEMBACKDROP_TYPE = 38；1=Auto 2=None 3=Mica 4=Acrylic 5=Tabbed
        var value = backdrop switch
        {
            WindowBackdropType.Mica => 3,
            WindowBackdropType.Tabbed => 5,
            _ => 2
        };
        _ = DwmSetWindowAttribute(hwnd, 38, ref value, sizeof(int));
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
}
