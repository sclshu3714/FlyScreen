using FlyScreen.Ui.Appearance;
using MauiButton = Microsoft.Maui.Controls.Button;

namespace FlyScreen.Ui.Maui.Controls;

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
/// 已在页面中则原地显示；否则自动挂到当前页面覆盖层。
/// 扩展：<see cref="Message"/> 便捷正文文本（MAUI Content 仅接受 View）。
/// </summary>
public class ContentDialog : OverlayDialogBase
{
    public static readonly BindableProperty TitleProperty =
        BindableProperty.Create(nameof(Title), typeof(object), typeof(ContentDialog), propertyChanged: OnVisualChanged);

    public static readonly BindableProperty MessageProperty =
        BindableProperty.Create(nameof(Message), typeof(string), typeof(ContentDialog), string.Empty, propertyChanged: OnVisualChanged);

    public static readonly BindableProperty PrimaryButtonTextProperty =
        BindableProperty.Create(nameof(PrimaryButtonText), typeof(string), typeof(ContentDialog), "OK", propertyChanged: OnVisualChanged);

    public static readonly BindableProperty SecondaryButtonTextProperty =
        BindableProperty.Create(nameof(SecondaryButtonText), typeof(string), typeof(ContentDialog), string.Empty, propertyChanged: OnVisualChanged);

    public static readonly BindableProperty CloseButtonTextProperty =
        BindableProperty.Create(nameof(CloseButtonText), typeof(string), typeof(ContentDialog), "Cancel", propertyChanged: OnVisualChanged);

    public static readonly BindableProperty DefaultButtonProperty =
        BindableProperty.Create(nameof(DefaultButton), typeof(ContentDialogButton), typeof(ContentDialog), ContentDialogButton.Primary);

    public static readonly BindableProperty IsOpenProperty =
        BindableProperty.Create(nameof(IsOpen), typeof(bool), typeof(ContentDialog), false, BindingMode.TwoWay);

    /// <summary>false（默认）弹窗实心；true 仅在 Wallpaper 主题下使用半透明表面。</summary>
    public static readonly BindableProperty UseWallpaperBackgroundProperty =
        BindableProperty.Create(nameof(UseWallpaperBackground), typeof(bool), typeof(ContentDialog), false, propertyChanged: OnVisualChanged);

    private readonly MauiButton _primaryButton;
    private readonly MauiButton _secondaryButton;
    private readonly MauiButton _closeButton;
    private readonly ContentView _titleHost = new() { Margin = new Thickness(0, 0, 0, 12) };
    private TaskCompletionSource<ContentDialogResult>? _tcs;

    public ContentDialog()
    {
        _closeButton = FlyVisuals.CreateDialogButton(() => Complete(ContentDialogResult.Close));
        _secondaryButton = FlyVisuals.CreateDialogButton(() => Complete(ContentDialogResult.Secondary));
        _primaryButton = FlyVisuals.CreateDialogButton(() => Complete(ContentDialogResult.Primary));
        ButtonRow.Children.Add(_closeButton);
        ButtonRow.Children.Add(_secondaryButton);
        ButtonRow.Children.Add(_primaryButton);
        TitleLabel.IsVisible = false;
        Body.Children.Insert(0, _titleHost);
        FlyVisuals.TrackTheme(this, ApplyVisuals);
    }

    public object? Title
    {
        get => GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public string Message
    {
        get => (string)GetValue(MessageProperty);
        set => SetValue(MessageProperty, value);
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

    public Task<ContentDialogResult> ShowAsync()
    {
        ApplyVisuals();
        _tcs?.TrySetResult(ContentDialogResult.None);
        _tcs = new TaskCompletionSource<ContentDialogResult>();
        var task = _tcs.Task;
        OpenOverlay();
        IsOpen = true;
        DefaultButtonControl()?.Focus();
        return task;
    }

    /// <summary>在指定宿主上显示（页面级隔离）。</summary>
    public Task<ContentDialogResult> ShowAsync(ContentDialogHost host)
    {
        ArgumentNullException.ThrowIfNull(host);
        return host.ShowAsync(this);
    }

    public void Hide() => Complete(ContentDialogResult.None);

    protected override void OnPropertyChanged(string? propertyName = null)
    {
        base.OnPropertyChanged(propertyName);
        if (propertyName == nameof(Content))
            ApplyVisuals();
    }

    private void Complete(ContentDialogResult result)
    {
        IsOpen = false;
        CloseOverlay();
        var tcs = _tcs;
        _tcs = null;
        tcs?.TrySetResult(result);
    }

    private MauiButton? DefaultButtonControl() => DefaultButton switch
    {
        ContentDialogButton.Primary => _primaryButton,
        ContentDialogButton.Secondary => _secondaryButton,
        ContentDialogButton.Close => _closeButton,
        _ => null
    };

    private static void OnVisualChanged(BindableObject bindable, object oldValue, object newValue) =>
        ((ContentDialog)bindable).ApplyVisuals();

    private void ApplyVisuals()
    {
        if (_titleHost is null) return;
        ApplySurface(UseWallpaperBackground);
        var textPrimary = ThemeColors.Get("TextPrimary", Colors.Black);
        _titleHost.Content = Title is string title
            ? new Microsoft.Maui.Controls.Label { Text = title, FontSize = 20, FontAttributes = FontAttributes.Bold, TextColor = textPrimary }
            : FlyVisuals.ToView(Title, textPrimary, 20);
        _titleHost.IsVisible = Title is not null;
        MessageLabel.Text = Message;
        MessageLabel.IsVisible = !string.IsNullOrEmpty(Message);
        ContentSlot.IsVisible = Content is not null;
        ApplyButton(_closeButton, CloseButtonText, ControlAppearance.Secondary);
        ApplyButton(_secondaryButton, SecondaryButtonText, ControlAppearance.Secondary);
        ApplyButton(_primaryButton, PrimaryButtonText, ControlAppearance.Primary);
    }
}

/// <summary>对话框宿主层，对标 WPF ContentDialogHost（置于页面根 Grid 顶层并铺满）。</summary>
public class ContentDialogHost : Grid
{
    private ContentDialog? _current;

    public ContentDialogHost()
    {
        InputTransparent = true;
        CascadeInputTransparent = false;
    }

    public async Task<ContentDialogResult> ShowAsync(ContentDialog dialog)
    {
        ArgumentNullException.ThrowIfNull(dialog);

        if (_current is not null && !ReferenceEquals(_current, dialog))
            _current.Hide();

        if (!Children.Contains(dialog))
            Children.Add(dialog);

        _current = dialog;
        InputTransparent = false;
        try
        {
            return await dialog.ShowAsync();
        }
        finally
        {
            if (ReferenceEquals(_current, dialog))
                _current = null;
            InputTransparent = !Children.OfType<ContentDialog>().Any(d => d.IsOpen);
        }
    }
}

/// <summary>可选服务入口：绑定到页面级 <see cref="ContentDialogHost"/>。</summary>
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
