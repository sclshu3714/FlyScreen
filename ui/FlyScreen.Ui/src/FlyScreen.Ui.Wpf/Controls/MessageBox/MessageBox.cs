using System.Windows;
using System.Windows.Input;
using FlyScreen.Ui.Appearance;

namespace FlyScreen.Ui.Controls;

/// <summary>
/// 主题化消息框窗口，对标 WPF-UI MessageBox。
/// 扩展：<see cref="Severity"/> 影响标题强调色。
/// </summary>
public class MessageBox : Window
{
    private TaskCompletionSource<MessageBoxResult>? _tcs;

    static MessageBox()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(MessageBox),
            new FrameworkPropertyMetadata(typeof(MessageBox)));
    }

    public MessageBox()
    {
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = System.Windows.Media.Brushes.Transparent;
        Width = 420;
        SizeToContent = SizeToContent.Height;
        CommandBindings.Add(new CommandBinding(PrimaryCommand, (_, _) => CloseWith(MessageBoxResult.Primary)));
        CommandBindings.Add(new CommandBinding(SecondaryCommand, (_, _) => CloseWith(MessageBoxResult.Secondary)));
        CommandBindings.Add(new CommandBinding(CloseCommand, (_, _) => CloseWith(MessageBoxResult.None)));
    }

    public static readonly RoutedCommand PrimaryCommand = new(nameof(PrimaryCommand), typeof(MessageBox));
    public static readonly RoutedCommand SecondaryCommand = new(nameof(SecondaryCommand), typeof(MessageBox));
    public static readonly RoutedCommand CloseCommand = new(nameof(CloseCommand), typeof(MessageBox));

    public static readonly DependencyProperty ShowTitleProperty =
        DependencyProperty.Register(nameof(ShowTitle), typeof(bool), typeof(MessageBox),
            new PropertyMetadata(true));

    public static readonly DependencyProperty PrimaryButtonTextProperty =
        DependencyProperty.Register(nameof(PrimaryButtonText), typeof(string), typeof(MessageBox),
            new PropertyMetadata(string.Empty));

    public static readonly DependencyProperty SecondaryButtonTextProperty =
        DependencyProperty.Register(nameof(SecondaryButtonText), typeof(string), typeof(MessageBox),
            new PropertyMetadata(string.Empty));

    public static readonly DependencyProperty CloseButtonTextProperty =
        DependencyProperty.Register(nameof(CloseButtonText), typeof(string), typeof(MessageBox),
            new PropertyMetadata("关闭"));

    public static readonly DependencyProperty PrimaryButtonAppearanceProperty =
        DependencyProperty.Register(nameof(PrimaryButtonAppearance), typeof(ControlAppearance), typeof(MessageBox),
            new PropertyMetadata(ControlAppearance.Primary));

    public static readonly DependencyProperty SecondaryButtonAppearanceProperty =
        DependencyProperty.Register(nameof(SecondaryButtonAppearance), typeof(ControlAppearance), typeof(MessageBox),
            new PropertyMetadata(ControlAppearance.Secondary));

    public static readonly DependencyProperty CloseButtonAppearanceProperty =
        DependencyProperty.Register(nameof(CloseButtonAppearance), typeof(ControlAppearance), typeof(MessageBox),
            new PropertyMetadata(ControlAppearance.Secondary));

    public static readonly DependencyProperty IsPrimaryButtonEnabledProperty =
        DependencyProperty.Register(nameof(IsPrimaryButtonEnabled), typeof(bool), typeof(MessageBox),
            new PropertyMetadata(true));

    public static readonly DependencyProperty IsSecondaryButtonEnabledProperty =
        DependencyProperty.Register(nameof(IsSecondaryButtonEnabled), typeof(bool), typeof(MessageBox),
            new PropertyMetadata(true));

    public static readonly DependencyProperty IsCloseButtonEnabledProperty =
        DependencyProperty.Register(nameof(IsCloseButtonEnabled), typeof(bool), typeof(MessageBox),
            new PropertyMetadata(true));

    public static readonly DependencyProperty DefaultFocusedButtonProperty =
        DependencyProperty.Register(nameof(DefaultFocusedButton), typeof(MessageBoxButton?), typeof(MessageBox),
            new PropertyMetadata(null));

    /// <summary>扩展：标题旁严重级别强调（Informational 默认）。</summary>
    public static readonly DependencyProperty SeverityProperty =
        DependencyProperty.Register(nameof(Severity), typeof(InfoBarSeverity), typeof(MessageBox),
            new PropertyMetadata(InfoBarSeverity.Informational));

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

    /// <summary>异步显示对话框并返回结果。</summary>
    public Task<MessageBoxResult> ShowDialogAsync()
    {
        _tcs = new TaskCompletionSource<MessageBoxResult>();
        // ShowDialog 返回前 Closed 已把 _tcs 置空，必须先抓住 Task
        var task = _tcs.Task;
        if (Owner is null && Application.Current?.MainWindow is { IsLoaded: true } main)
            Owner = main;

        Closed += OnClosedOnce;
        ShowDialog();
        return task;
    }

    /// <summary>快捷：标题 + 内容 + 主按钮。</summary>
    public static async Task<MessageBoxResult> ShowAsync(string title, string content, string primaryText = "确定")
    {
        var box = new MessageBox
        {
            Title = title,
            Content = content,
            PrimaryButtonText = primaryText,
            CloseButtonText = "取消"
        };
        return await box.ShowDialogAsync();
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
}
