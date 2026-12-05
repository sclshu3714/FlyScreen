using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Metadata;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using FlyScreen.Ui.Appearance;
using FlyScreen.Ui.Theme;

namespace FlyScreen.Ui.Avalonia.Controls;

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

/// <summary>
/// 应用内模态对话框，对标 WPF ContentDialog。
/// 已在视觉树中则原地显示；否则挂到当前 TopLevel 的 OverlayLayer。
/// </summary>
[TemplatePart("PART_DialogPanel", typeof(Border))]
[TemplatePart("PART_PrimaryButton", typeof(global::Avalonia.Controls.Button))]
[TemplatePart("PART_SecondaryButton", typeof(global::Avalonia.Controls.Button))]
[TemplatePart("PART_CloseButton", typeof(global::Avalonia.Controls.Button))]
public class ContentDialog : ContentControl
{
    public static readonly StyledProperty<object?> TitleProperty =
        AvaloniaProperty.Register<ContentDialog, object?>(nameof(Title));

    public static readonly StyledProperty<string> PrimaryButtonTextProperty =
        AvaloniaProperty.Register<ContentDialog, string>(nameof(PrimaryButtonText), "OK");

    public static readonly StyledProperty<string> SecondaryButtonTextProperty =
        AvaloniaProperty.Register<ContentDialog, string>(nameof(SecondaryButtonText), string.Empty);

    public static readonly StyledProperty<string> CloseButtonTextProperty =
        AvaloniaProperty.Register<ContentDialog, string>(nameof(CloseButtonText), "Cancel");

    public static readonly StyledProperty<ContentDialogButton> DefaultButtonProperty =
        AvaloniaProperty.Register<ContentDialog, ContentDialogButton>(nameof(DefaultButton), ContentDialogButton.Primary);

    public static readonly StyledProperty<bool> IsOpenProperty =
        AvaloniaProperty.Register<ContentDialog, bool>(nameof(IsOpen), defaultBindingMode: BindingMode.TwoWay);

    /// <summary>false（默认）弹窗实心；true 仅在 Wallpaper 主题下使用半透明表面。</summary>
    public static readonly StyledProperty<bool> UseWallpaperBackgroundProperty =
        AvaloniaProperty.Register<ContentDialog, bool>(nameof(UseWallpaperBackground));

    private TaskCompletionSource<ContentDialogResult>? _tcs;
    private Border? _panel;
    private global::Avalonia.Controls.Button? _primaryButton;
    private global::Avalonia.Controls.Button? _secondaryButton;
    private global::Avalonia.Controls.Button? _closeButton;
    private OverlayLayer? _overlay;

    public ContentDialog()
    {
        FlyTheme.Track(this, ApplyPanelSurface);
    }

    public object? Title
    {
        get => GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public string PrimaryButtonText
    {
        get => GetValue(PrimaryButtonTextProperty);
        set => SetValue(PrimaryButtonTextProperty, value);
    }

    public string SecondaryButtonText
    {
        get => GetValue(SecondaryButtonTextProperty);
        set => SetValue(SecondaryButtonTextProperty, value);
    }

    public string CloseButtonText
    {
        get => GetValue(CloseButtonTextProperty);
        set => SetValue(CloseButtonTextProperty, value);
    }

    public ContentDialogButton DefaultButton
    {
        get => GetValue(DefaultButtonProperty);
        set => SetValue(DefaultButtonProperty, value);
    }

    public bool IsOpen
    {
        get => GetValue(IsOpenProperty);
        set => SetValue(IsOpenProperty, value);
    }

    public bool UseWallpaperBackground
    {
        get => GetValue(UseWallpaperBackgroundProperty);
        set => SetValue(UseWallpaperBackgroundProperty, value);
    }

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        Unhook(_primaryButton, OnPrimaryClick);
        Unhook(_secondaryButton, OnSecondaryClick);
        Unhook(_closeButton, OnCloseClick);

        base.OnApplyTemplate(e);
        _panel = e.NameScope.Find<Border>("PART_DialogPanel");
        _primaryButton = Hook(e, "PART_PrimaryButton", OnPrimaryClick);
        _secondaryButton = Hook(e, "PART_SecondaryButton", OnSecondaryClick);
        _closeButton = Hook(e, "PART_CloseButton", OnCloseClick);
        ApplyPanelSurface();
        ApplyDefaultButton();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == DefaultButtonProperty)
            ApplyDefaultButton();
        else if (change.Property == UseWallpaperBackgroundProperty)
            ApplyPanelSurface();
    }

    public Task<ContentDialogResult> ShowAsync()
    {
        if (VisualRoot is null)
            AttachToOverlay();

        ApplyPanelSurface();
        _tcs?.TrySetResult(ContentDialogResult.None);
        _tcs = new TaskCompletionSource<ContentDialogResult>();
        var task = _tcs.Task;
        SetCurrentValue(IsOpenProperty, true);
        IsVisible = true;
        Focus();
        DefaultButtonControl()?.Focus();
        return task;
    }

    /// <summary>在指定宿主上显示（窗口级隔离）。</summary>
    public Task<ContentDialogResult> ShowAsync(ContentDialogHost host)
    {
        ArgumentNullException.ThrowIfNull(host);
        return host.ShowAsync(this);
    }

    public void Hide() => Complete(ContentDialogResult.None);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key != Key.Escape || !IsOpen) return;
        Complete(ContentDialogResult.Close);
        e.Handled = true;
    }

    private void Complete(ContentDialogResult result)
    {
        SetCurrentValue(IsOpenProperty, false);
        IsVisible = false;
        DetachFromOverlay();
        var tcs = _tcs;
        _tcs = null;
        tcs?.TrySetResult(result);
    }

    private void ApplyPanelSurface()
    {
        if (_panel is null) return;

        // 默认清本地值，走模板 DynamicResource PopupBackgroundBrush；壁纸模式才挂 Card
        var useWallpaperSurface = UseWallpaperBackground && ThemeService.Current == ApplicationTheme.Wallpaper;
        if (!useWallpaperSurface)
        {
            _panel.ClearValue(Border.BackgroundProperty);
            return;
        }

        if (this.TryFindResource("CardBackgroundBrush", out var resource) && resource is IBrush brush)
            _panel.Background = brush;
    }

    private void ApplyDefaultButton()
    {
        if (_primaryButton is not null) _primaryButton.IsDefault = DefaultButton == ContentDialogButton.Primary;
        if (_secondaryButton is not null) _secondaryButton.IsDefault = DefaultButton == ContentDialogButton.Secondary;
        if (_closeButton is not null) _closeButton.IsDefault = DefaultButton == ContentDialogButton.Close;
    }

    private global::Avalonia.Controls.Button? DefaultButtonControl() => DefaultButton switch
    {
        ContentDialogButton.Primary => _primaryButton,
        ContentDialogButton.Secondary => _secondaryButton,
        ContentDialogButton.Close => _closeButton,
        _ => null
    };

    private void AttachToOverlay()
    {
        var topLevel = ResolveTopLevel();
        if (topLevel is null || OverlayLayer.GetOverlayLayer(topLevel) is not { } layer)
            throw new InvalidOperationException("ContentDialog 未在视觉树中，且找不到可用的 TopLevel/OverlayLayer。");

        _overlay = layer;
        layer.Children.Add(this);
        SizeToOverlay();
        layer.PropertyChanged += OnOverlayPropertyChanged;
    }

    private void DetachFromOverlay()
    {
        if (_overlay is null) return;
        _overlay.PropertyChanged -= OnOverlayPropertyChanged;
        _overlay.Children.Remove(this);
        _overlay = null;
    }

    private void OnOverlayPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == BoundsProperty)
            SizeToOverlay();
    }

    private void SizeToOverlay()
    {
        if (_overlay is null) return;
        Width = _overlay.Bounds.Width;
        Height = _overlay.Bounds.Height;
    }

    internal static TopLevel? ResolveTopLevel() => Application.Current?.ApplicationLifetime switch
    {
        IClassicDesktopStyleApplicationLifetime desktop =>
            desktop.Windows.FirstOrDefault(w => w.IsActive) ?? desktop.MainWindow,
        ISingleViewApplicationLifetime single when single.MainView is not null =>
            TopLevel.GetTopLevel(single.MainView),
        _ => null
    };

    private void OnPrimaryClick(object? sender, RoutedEventArgs e) => Complete(ContentDialogResult.Primary);

    private void OnSecondaryClick(object? sender, RoutedEventArgs e) => Complete(ContentDialogResult.Secondary);

    private void OnCloseClick(object? sender, RoutedEventArgs e) => Complete(ContentDialogResult.Close);

    private static global::Avalonia.Controls.Button? Hook(TemplateAppliedEventArgs e, string name,
        EventHandler<RoutedEventArgs> handler)
    {
        var button = e.NameScope.Find<global::Avalonia.Controls.Button>(name);
        if (button is not null)
            button.Click += handler;
        return button;
    }

    private static void Unhook(global::Avalonia.Controls.Button? button, EventHandler<RoutedEventArgs> handler)
    {
        if (button is not null)
            button.Click -= handler;
    }
}

/// <summary>对话框宿主层，对标 WPF ContentDialogHost（置于窗口根 Grid 顶层）。</summary>
public class ContentDialogHost : Grid
{
    private ContentDialog? _current;

    public ContentDialogHost()
    {
        IsHitTestVisible = false;
    }

    public async Task<ContentDialogResult> ShowAsync(ContentDialog dialog)
    {
        ArgumentNullException.ThrowIfNull(dialog);

        if (_current is not null && !ReferenceEquals(_current, dialog))
            _current.Hide();

        if (!Children.Contains(dialog))
            Children.Add(dialog);

        _current = dialog;
        IsHitTestVisible = true;
        try
        {
            return await dialog.ShowAsync();
        }
        finally
        {
            if (ReferenceEquals(_current, dialog))
                _current = null;
            IsHitTestVisible = Children.OfType<ContentDialog>().Any(d => d.IsOpen);
        }
    }
}

/// <summary>可选服务入口：绑定到窗口级 <see cref="ContentDialogHost"/>。</summary>
public sealed class ContentDialogService
{
    public ContentDialogHost? DialogHost { get; set; }

    public Task<ContentDialogResult> ShowAsync(ContentDialog dialog)
    {
        if (DialogHost is null)
            throw new InvalidOperationException("ContentDialogService.DialogHost 未设置。");
        return DialogHost.ShowAsync(dialog);
    }
}
