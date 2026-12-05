using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using FlyScreen.Ui.Appearance;
using FlyScreen.Ui.Themes;

namespace FlyScreen.Ui.Controls;

public enum ContentDialogResult
{
    None,
    Primary,
    Secondary,
    Close
}

public enum ContentDialogButton
{
    None,
    Primary,
    Secondary,
    Close
}

/// <summary>应用内模态对话框，对标 WPF-UI ContentDialog。</summary>
public class ContentDialog : ContentControl
{
    static ContentDialog()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(ContentDialog),
            new FrameworkPropertyMetadata(typeof(ContentDialog)));
    }

    private TaskCompletionSource<ContentDialogResult>? _tcs;
    private Border? _panel;

    public static readonly DependencyProperty TitleProperty =
        DependencyProperty.Register(nameof(Title), typeof(object), typeof(ContentDialog));

    public static readonly DependencyProperty PrimaryButtonTextProperty =
        DependencyProperty.Register(nameof(PrimaryButtonText), typeof(string), typeof(ContentDialog),
            new PropertyMetadata("OK"));

    public static readonly DependencyProperty SecondaryButtonTextProperty =
        DependencyProperty.Register(nameof(SecondaryButtonText), typeof(string), typeof(ContentDialog),
            new PropertyMetadata(string.Empty));

    public static readonly DependencyProperty CloseButtonTextProperty =
        DependencyProperty.Register(nameof(CloseButtonText), typeof(string), typeof(ContentDialog),
            new PropertyMetadata("Cancel"));

    public static readonly DependencyProperty DefaultButtonProperty =
        DependencyProperty.Register(nameof(DefaultButton), typeof(ContentDialogButton), typeof(ContentDialog),
            new PropertyMetadata(ContentDialogButton.Primary));

    public static readonly DependencyProperty IsOpenProperty =
        DependencyProperty.Register(nameof(IsOpen), typeof(bool), typeof(ContentDialog),
            new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));

    /// <summary>
    /// 是否使用背景图主题的半透明表面。
    /// false（默认）：弹窗强制实心，不允许透明；
    /// true：仅在 Wallpaper 主题下使用半透明（控件亦跟随透明表面）。
    /// </summary>
    public static readonly DependencyProperty UseWallpaperBackgroundProperty =
        DependencyProperty.Register(nameof(UseWallpaperBackground), typeof(bool), typeof(ContentDialog),
            new PropertyMetadata(false, (d, _) => ((ContentDialog)d).ApplyPanelSurface()));

    public object? Title
    {
        get => GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public string PrimaryButtonText
    {
        get => (string)GetValue(PrimaryButtonTextProperty);
        set => SetValue(PrimaryButtonTextProperty, value);
    }

    public string SecondaryButtonText
    {
        get => (string)GetValue(SecondaryButtonTextProperty);
        set => SetValue(SecondaryButtonTextProperty, value);
    }

    public string CloseButtonText
    {
        get => (string)GetValue(CloseButtonTextProperty);
        set => SetValue(CloseButtonTextProperty, value);
    }

    public ContentDialogButton DefaultButton
    {
        get => (ContentDialogButton)GetValue(DefaultButtonProperty);
        set => SetValue(DefaultButtonProperty, value);
    }

    public bool IsOpen
    {
        get => (bool)GetValue(IsOpenProperty);
        set => SetValue(IsOpenProperty, value);
    }

    public bool UseWallpaperBackground
    {
        get => (bool)GetValue(UseWallpaperBackgroundProperty);
        set => SetValue(UseWallpaperBackgroundProperty, value);
    }

    public ContentDialog()
    {
        Loaded += (_, _) =>
        {
            ThemeService.Changed -= OnThemeChanged;
            ThemeService.Changed += OnThemeChanged;
            ApplyPanelSurface();
        };
        Unloaded += (_, _) => ThemeService.Changed -= OnThemeChanged;
    }

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        _panel = GetTemplateChild("PART_DialogPanel") as Border;
        Hook("PART_PrimaryButton", ContentDialogResult.Primary);
        Hook("PART_SecondaryButton", ContentDialogResult.Secondary);
        Hook("PART_CloseButton", ContentDialogResult.Close);
        ApplyPanelSurface();
    }

    private void OnThemeChanged(object? sender, ApplicationTheme theme) => ApplyPanelSurface();

    private void Hook(string name, ContentDialogResult result)
    {
        if (GetTemplateChild(name) is System.Windows.Controls.Button btn)
            btn.Click += (_, _) => Complete(result);
    }

    public Task<ContentDialogResult> ShowAsync()
    {
        ApplyPanelSurface();
        _tcs = new TaskCompletionSource<ContentDialogResult>();
        IsOpen = true;
        Visibility = Visibility.Visible;
        Focus();
        return _tcs.Task;
    }

    /// <summary>在指定宿主上显示（推荐用于窗口级隔离）。</summary>
    public Task<ContentDialogResult> ShowAsync(ContentDialogHost host)
    {
        ArgumentNullException.ThrowIfNull(host);
        return host.ShowAsync(this);
    }

    public void Hide() => Complete(ContentDialogResult.None);

    private void ApplyPanelSurface()
    {
        if (_panel is null)
            return;

        // 禁止写入本地 SolidColorBrush（会锁死首次颜色，且与 ThemesDictionary 不同步时 Current 可能仍是 Light）
        var useWallpaperSurface = UseWallpaperBackground && ThemeService.Current == ApplicationTheme.Wallpaper;
        _panel.SetResourceReference(
            Border.BackgroundProperty,
            useWallpaperSurface ? "CardBackgroundBrush" : "PopupBackgroundBrush");
        _panel.Opacity = 1;
        ThemeAssist.SetIsFlyout(_panel, !useWallpaperSurface);
    }

    private void Complete(ContentDialogResult result)
    {
        IsOpen = false;
        Visibility = Visibility.Collapsed;
        _tcs?.TrySetResult(result);
        _tcs = null;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key == Key.Escape)
        {
            Complete(ContentDialogResult.Close);
            e.Handled = true;
        }
    }
}
