using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Metadata;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using FlyScreen.Ui.Appearance;

namespace FlyScreen.Ui.Avalonia.Controls;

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
/// 主题化消息框窗口，对标 WPF MessageBox（无系统边框，可拖动）。
/// 扩展：<see cref="Severity"/> 影响标题强调色。
/// </summary>
[TemplatePart("PART_PrimaryButton", typeof(global::Avalonia.Controls.Button))]
[TemplatePart("PART_SecondaryButton", typeof(global::Avalonia.Controls.Button))]
[TemplatePart("PART_CloseButton", typeof(global::Avalonia.Controls.Button))]
[PseudoClasses(":informational", ":success", ":warning", ":error")]
public class MessageBox : Window
{
    public static readonly StyledProperty<bool> ShowTitleProperty =
        AvaloniaProperty.Register<MessageBox, bool>(nameof(ShowTitle), true);

    public static readonly StyledProperty<string> PrimaryButtonTextProperty =
        AvaloniaProperty.Register<MessageBox, string>(nameof(PrimaryButtonText), string.Empty);

    public static readonly StyledProperty<string> SecondaryButtonTextProperty =
        AvaloniaProperty.Register<MessageBox, string>(nameof(SecondaryButtonText), string.Empty);

    public static readonly StyledProperty<string> CloseButtonTextProperty =
        AvaloniaProperty.Register<MessageBox, string>(nameof(CloseButtonText), "关闭");

    public static readonly StyledProperty<ControlAppearance> PrimaryButtonAppearanceProperty =
        AvaloniaProperty.Register<MessageBox, ControlAppearance>(nameof(PrimaryButtonAppearance), ControlAppearance.Primary);

    public static readonly StyledProperty<ControlAppearance> SecondaryButtonAppearanceProperty =
        AvaloniaProperty.Register<MessageBox, ControlAppearance>(nameof(SecondaryButtonAppearance), ControlAppearance.Secondary);

    public static readonly StyledProperty<ControlAppearance> CloseButtonAppearanceProperty =
        AvaloniaProperty.Register<MessageBox, ControlAppearance>(nameof(CloseButtonAppearance), ControlAppearance.Secondary);

    public static readonly StyledProperty<bool> IsPrimaryButtonEnabledProperty =
        AvaloniaProperty.Register<MessageBox, bool>(nameof(IsPrimaryButtonEnabled), true);

    public static readonly StyledProperty<bool> IsSecondaryButtonEnabledProperty =
        AvaloniaProperty.Register<MessageBox, bool>(nameof(IsSecondaryButtonEnabled), true);

    public static readonly StyledProperty<bool> IsCloseButtonEnabledProperty =
        AvaloniaProperty.Register<MessageBox, bool>(nameof(IsCloseButtonEnabled), true);

    public static readonly StyledProperty<MessageBoxButton?> DefaultFocusedButtonProperty =
        AvaloniaProperty.Register<MessageBox, MessageBoxButton?>(nameof(DefaultFocusedButton));

    public static readonly StyledProperty<InfoBarSeverity> SeverityProperty =
        AvaloniaProperty.Register<MessageBox, InfoBarSeverity>(nameof(Severity));

    private TaskCompletionSource<MessageBoxResult>? _tcs;
    private global::Avalonia.Controls.Button? _primaryButton;
    private global::Avalonia.Controls.Button? _secondaryButton;
    private global::Avalonia.Controls.Button? _closeButton;

    public MessageBox()
    {
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        CanResize = false;
        ShowInTaskbar = false;
        SystemDecorations = SystemDecorations.BorderOnly;
        Width = 420;
        SizeToContent = SizeToContent.Height;
        UpdateSeverity();
    }

    public bool ShowTitle
    {
        get => GetValue(ShowTitleProperty);
        set => SetValue(ShowTitleProperty, value);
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

    public ControlAppearance PrimaryButtonAppearance
    {
        get => GetValue(PrimaryButtonAppearanceProperty);
        set => SetValue(PrimaryButtonAppearanceProperty, value);
    }

    public ControlAppearance SecondaryButtonAppearance
    {
        get => GetValue(SecondaryButtonAppearanceProperty);
        set => SetValue(SecondaryButtonAppearanceProperty, value);
    }

    public ControlAppearance CloseButtonAppearance
    {
        get => GetValue(CloseButtonAppearanceProperty);
        set => SetValue(CloseButtonAppearanceProperty, value);
    }

    public bool IsPrimaryButtonEnabled
    {
        get => GetValue(IsPrimaryButtonEnabledProperty);
        set => SetValue(IsPrimaryButtonEnabledProperty, value);
    }

    public bool IsSecondaryButtonEnabled
    {
        get => GetValue(IsSecondaryButtonEnabledProperty);
        set => SetValue(IsSecondaryButtonEnabledProperty, value);
    }

    public bool IsCloseButtonEnabled
    {
        get => GetValue(IsCloseButtonEnabledProperty);
        set => SetValue(IsCloseButtonEnabledProperty, value);
    }

    public MessageBoxButton? DefaultFocusedButton
    {
        get => GetValue(DefaultFocusedButtonProperty);
        set => SetValue(DefaultFocusedButtonProperty, value);
    }

    public InfoBarSeverity Severity
    {
        get => GetValue(SeverityProperty);
        set => SetValue(SeverityProperty, value);
    }

    /// <summary>异步显示对话框并返回结果；owner 为空时取当前活动窗口。</summary>
    public Task<MessageBoxResult> ShowDialogAsync(Window? owner = null)
    {
        _tcs = new TaskCompletionSource<MessageBoxResult>();
        var task = _tcs.Task;
        owner ??= ContentDialog.ResolveTopLevel() as Window;
        Closed += OnClosedOnce;
        if (owner is not null && !ReferenceEquals(owner, this))
            _ = ShowDialog(owner);
        else
        {
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Show();
        }

        return task;
    }

    /// <summary>快捷：标题 + 内容 + 主按钮。</summary>
    public static Task<MessageBoxResult> ShowAsync(string title, string content, string primaryText = "确定")
    {
        var box = new MessageBox
        {
            Title = title,
            Content = content,
            PrimaryButtonText = primaryText,
            CloseButtonText = "取消"
        };
        return box.ShowDialogAsync();
    }

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        Unhook(_primaryButton, OnPrimaryClick);
        Unhook(_secondaryButton, OnSecondaryClick);
        Unhook(_closeButton, OnCloseClick);

        base.OnApplyTemplate(e);
        _primaryButton = Hook(e, "PART_PrimaryButton", OnPrimaryClick);
        _secondaryButton = Hook(e, "PART_SecondaryButton", OnSecondaryClick);
        _closeButton = Hook(e, "PART_CloseButton", OnCloseClick);
    }

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        var target = DefaultFocusedButton switch
        {
            MessageBoxButton.Primary => _primaryButton,
            MessageBoxButton.Secondary => _secondaryButton,
            MessageBoxButton.Close => _closeButton,
            _ => null
        };
        target?.Focus();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == SeverityProperty)
            UpdateSeverity();
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.Handled && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            BeginMoveDrag(e);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key != Key.Escape) return;
        CloseWith(MessageBoxResult.None);
        e.Handled = true;
    }

    private void UpdateSeverity()
    {
        PseudoClasses.Set(":informational", Severity == InfoBarSeverity.Informational);
        PseudoClasses.Set(":success", Severity == InfoBarSeverity.Success);
        PseudoClasses.Set(":warning", Severity == InfoBarSeverity.Warning);
        PseudoClasses.Set(":error", Severity == InfoBarSeverity.Error);
    }

    private void OnClosedOnce(object? sender, EventArgs e)
    {
        Closed -= OnClosedOnce;
        // 未点按钮直接关窗时回 None；已 CloseWith 则 _tcs 已空
        _tcs?.TrySetResult(MessageBoxResult.None);
        _tcs = null;
    }

    private void CloseWith(MessageBoxResult result)
    {
        var tcs = _tcs;
        _tcs = null;
        tcs?.TrySetResult(result);
        Close();
    }

    private void OnPrimaryClick(object? sender, RoutedEventArgs e) => CloseWith(MessageBoxResult.Primary);

    private void OnSecondaryClick(object? sender, RoutedEventArgs e) => CloseWith(MessageBoxResult.Secondary);

    private void OnCloseClick(object? sender, RoutedEventArgs e) => CloseWith(MessageBoxResult.None);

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
