using FlyScreen.Ui.Appearance;
using MauiButton = Microsoft.Maui.Controls.Button;

namespace FlyScreen.Ui.Maui.Controls;

/// <summary>MessageBox 返回值，对标 WPF MessageBoxResult。</summary>
public enum MessageBoxResult
{
    None,
    Primary,
    Secondary
}

/// <summary>MessageBox 默认焦点按钮。</summary>
public enum MessageBoxButton
{
    Primary,
    Secondary,
    Close
}

/// <summary>
/// 主题化消息框，对标 WPF MessageBox。MAUI 无独立窗口，以页面覆盖层模态呈现。
/// 扩展：<see cref="Severity"/> 影响标题强调色；<see cref="Message"/> 便捷正文文本。
/// </summary>
public class MessageBox : OverlayDialogBase
{
    public static readonly BindableProperty TitleProperty =
        BindableProperty.Create(nameof(Title), typeof(string), typeof(MessageBox), string.Empty, propertyChanged: OnVisualChanged);

    public static readonly BindableProperty MessageProperty =
        BindableProperty.Create(nameof(Message), typeof(string), typeof(MessageBox), string.Empty, propertyChanged: OnVisualChanged);

    public static readonly BindableProperty ShowTitleProperty =
        BindableProperty.Create(nameof(ShowTitle), typeof(bool), typeof(MessageBox), true, propertyChanged: OnVisualChanged);

    public static readonly BindableProperty PrimaryButtonTextProperty =
        BindableProperty.Create(nameof(PrimaryButtonText), typeof(string), typeof(MessageBox), string.Empty, propertyChanged: OnVisualChanged);

    public static readonly BindableProperty SecondaryButtonTextProperty =
        BindableProperty.Create(nameof(SecondaryButtonText), typeof(string), typeof(MessageBox), string.Empty, propertyChanged: OnVisualChanged);

    public static readonly BindableProperty CloseButtonTextProperty =
        BindableProperty.Create(nameof(CloseButtonText), typeof(string), typeof(MessageBox), "关闭", propertyChanged: OnVisualChanged);

    public static readonly BindableProperty PrimaryButtonAppearanceProperty =
        BindableProperty.Create(nameof(PrimaryButtonAppearance), typeof(ControlAppearance), typeof(MessageBox),
            ControlAppearance.Primary, propertyChanged: OnVisualChanged);

    public static readonly BindableProperty SecondaryButtonAppearanceProperty =
        BindableProperty.Create(nameof(SecondaryButtonAppearance), typeof(ControlAppearance), typeof(MessageBox),
            ControlAppearance.Secondary, propertyChanged: OnVisualChanged);

    public static readonly BindableProperty CloseButtonAppearanceProperty =
        BindableProperty.Create(nameof(CloseButtonAppearance), typeof(ControlAppearance), typeof(MessageBox),
            ControlAppearance.Secondary, propertyChanged: OnVisualChanged);

    public static readonly BindableProperty IsPrimaryButtonEnabledProperty =
        BindableProperty.Create(nameof(IsPrimaryButtonEnabled), typeof(bool), typeof(MessageBox), true, propertyChanged: OnVisualChanged);

    public static readonly BindableProperty IsSecondaryButtonEnabledProperty =
        BindableProperty.Create(nameof(IsSecondaryButtonEnabled), typeof(bool), typeof(MessageBox), true, propertyChanged: OnVisualChanged);

    public static readonly BindableProperty IsCloseButtonEnabledProperty =
        BindableProperty.Create(nameof(IsCloseButtonEnabled), typeof(bool), typeof(MessageBox), true, propertyChanged: OnVisualChanged);

    public static readonly BindableProperty DefaultFocusedButtonProperty =
        BindableProperty.Create(nameof(DefaultFocusedButton), typeof(MessageBoxButton?), typeof(MessageBox));

    public static readonly BindableProperty SeverityProperty =
        BindableProperty.Create(nameof(Severity), typeof(InfoBarSeverity), typeof(MessageBox), InfoBarSeverity.Informational,
            propertyChanged: OnVisualChanged);

    private readonly MauiButton _primaryButton;
    private readonly MauiButton _secondaryButton;
    private readonly MauiButton _closeButton;
    private TaskCompletionSource<MessageBoxResult>? _tcs;

    public MessageBox()
    {
        _closeButton = FlyVisuals.CreateDialogButton(() => CloseWith(MessageBoxResult.None));
        _secondaryButton = FlyVisuals.CreateDialogButton(() => CloseWith(MessageBoxResult.Secondary));
        _primaryButton = FlyVisuals.CreateDialogButton(() => CloseWith(MessageBoxResult.Primary));
        ButtonRow.Children.Add(_closeButton);
        ButtonRow.Children.Add(_secondaryButton);
        ButtonRow.Children.Add(_primaryButton);
        FlyVisuals.TrackTheme(this, ApplyVisuals);
    }

    public string Title
    {
        get => (string)GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public string Message
    {
        get => (string)GetValue(MessageProperty);
        set => SetValue(MessageProperty, value);
    }

    public bool ShowTitle
    {
        get => (bool)GetValue(ShowTitleProperty);
        set => SetValue(ShowTitleProperty, value);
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

    public ControlAppearance PrimaryButtonAppearance
    {
        get => (ControlAppearance)GetValue(PrimaryButtonAppearanceProperty);
        set => SetValue(PrimaryButtonAppearanceProperty, value);
    }

    public ControlAppearance SecondaryButtonAppearance
    {
        get => (ControlAppearance)GetValue(SecondaryButtonAppearanceProperty);
        set => SetValue(SecondaryButtonAppearanceProperty, value);
    }

    public ControlAppearance CloseButtonAppearance
    {
        get => (ControlAppearance)GetValue(CloseButtonAppearanceProperty);
        set => SetValue(CloseButtonAppearanceProperty, value);
    }

    public bool IsPrimaryButtonEnabled
    {
        get => (bool)GetValue(IsPrimaryButtonEnabledProperty);
        set => SetValue(IsPrimaryButtonEnabledProperty, value);
    }

    public bool IsSecondaryButtonEnabled
    {
        get => (bool)GetValue(IsSecondaryButtonEnabledProperty);
        set => SetValue(IsSecondaryButtonEnabledProperty, value);
    }

    public bool IsCloseButtonEnabled
    {
        get => (bool)GetValue(IsCloseButtonEnabledProperty);
        set => SetValue(IsCloseButtonEnabledProperty, value);
    }

    public MessageBoxButton? DefaultFocusedButton
    {
        get => (MessageBoxButton?)GetValue(DefaultFocusedButtonProperty);
        set => SetValue(DefaultFocusedButtonProperty, value);
    }

    public InfoBarSeverity Severity
    {
        get => (InfoBarSeverity)GetValue(SeverityProperty);
        set => SetValue(SeverityProperty, value);
    }

    /// <summary>异步显示消息框并返回结果。</summary>
    public Task<MessageBoxResult> ShowDialogAsync()
    {
        ApplyVisuals();
        _tcs?.TrySetResult(MessageBoxResult.None);
        _tcs = new TaskCompletionSource<MessageBoxResult>();
        var task = _tcs.Task;
        OpenOverlay();
        var focus = DefaultFocusedButton switch
        {
            MessageBoxButton.Primary => _primaryButton,
            MessageBoxButton.Secondary => _secondaryButton,
            MessageBoxButton.Close => _closeButton,
            _ => null
        };
        focus?.Focus();
        return task;
    }

    /// <summary>快捷：标题 + 内容 + 主按钮。</summary>
    public static Task<MessageBoxResult> ShowAsync(string title, string content, string primaryText = "确定")
    {
        var box = new MessageBox
        {
            Title = title,
            Message = content,
            PrimaryButtonText = primaryText,
            CloseButtonText = "取消"
        };
        return box.ShowDialogAsync();
    }

    protected override void OnPropertyChanged(string? propertyName = null)
    {
        base.OnPropertyChanged(propertyName);
        if (propertyName == nameof(Content))
            ApplyVisuals();
    }

    private void CloseWith(MessageBoxResult result)
    {
        CloseOverlay();
        var tcs = _tcs;
        _tcs = null;
        tcs?.TrySetResult(result);
    }

    private static void OnVisualChanged(BindableObject bindable, object oldValue, object newValue) =>
        ((MessageBox)bindable).ApplyVisuals();

    private void ApplyVisuals()
    {
        if (_primaryButton is null) return;
        ApplySurface(false);
        TitleLabel.Text = Title;
        TitleLabel.IsVisible = ShowTitle && !string.IsNullOrEmpty(Title);
        TitleLabel.TextColor = Severity == InfoBarSeverity.Informational
            ? ThemeColors.Get("TextPrimary", Colors.Black)
            : ThemeColors.Get(FlyVisuals.SeverityKey(Severity), Colors.Black);
        MessageLabel.Text = Message;
        MessageLabel.IsVisible = !string.IsNullOrEmpty(Message);
        ContentSlot.IsVisible = Content is not null;
        ApplyButton(_closeButton, CloseButtonText, CloseButtonAppearance, IsCloseButtonEnabled);
        ApplyButton(_secondaryButton, SecondaryButtonText, SecondaryButtonAppearance, IsSecondaryButtonEnabled);
        ApplyButton(_primaryButton, PrimaryButtonText, PrimaryButtonAppearance, IsPrimaryButtonEnabled);
    }
}
