using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using FlyScreen.Ui.Appearance;
using FlyScreen.Ui.Icons;

namespace FlyScreen.Ui.Avalonia.Controls;

/// <summary>可操作浮层：标题/正文 + 主/次按钮，可选超时自动关闭。</summary>
public class ActionToast : Border
{
    public static readonly StyledProperty<string> TitleProperty =
        AvaloniaProperty.Register<ActionToast, string>(nameof(Title), string.Empty);

    public static readonly StyledProperty<string> MessageProperty =
        AvaloniaProperty.Register<ActionToast, string>(nameof(Message), string.Empty);

    public static readonly StyledProperty<string> PrimaryButtonTextProperty =
        AvaloniaProperty.Register<ActionToast, string>(nameof(PrimaryButtonText), "同意");

    public static readonly StyledProperty<string> SecondaryButtonTextProperty =
        AvaloniaProperty.Register<ActionToast, string>(nameof(SecondaryButtonText), "拒绝");

    public static readonly StyledProperty<bool> IsOpenProperty =
        AvaloniaProperty.Register<ActionToast, bool>(nameof(IsOpen), defaultBindingMode: global::Avalonia.Data.BindingMode.TwoWay);

    public static readonly StyledProperty<TimeSpan> TimeoutProperty =
        AvaloniaProperty.Register<ActionToast, TimeSpan>(nameof(Timeout));

    public static readonly StyledProperty<object?> ContentProperty =
        ContentControl.ContentProperty.AddOwner<ActionToast>();

    private readonly Button _close;
    private readonly TextBlock _title = new() { FontWeight = FontWeight.SemiBold, FontSize = 14 };
    private readonly TextBlock _message = new() { FontSize = 14, Margin = new Thickness(0, 6, 0, 0), TextWrapping = TextWrapping.Wrap };
    private readonly ContentPresenter _contentSlot = new() { Margin = new Thickness(0, 10, 0, 0) };
    private readonly Button _primary;
    private readonly Button _secondary;
    private readonly DispatcherTimer _timer = new();

    public ActionToast()
    {
        CornerRadius = new CornerRadius(12);
        BorderThickness = new Thickness(1);
        Padding = new Thickness(16);
        MinWidth = 320;
        MaxWidth = 420;
        HorizontalAlignment = HorizontalAlignment.Right;
        VerticalAlignment = VerticalAlignment.Bottom;
        Margin = new Thickness(16);
        IsVisible = false;
        _timer.Tick += (_, _) => Close();

        _close = new Button
        {
            Appearance = ControlAppearance.Transparent,
            Icon = Symbol.Close,
            Width = 28,
            Height = 28,
            Padding = new Thickness(0),
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 0, 0, 4)
        };
        _close.Click += (_, _) => Close();

        _primary = new Button { Appearance = ControlAppearance.Primary, Height = 34, MinWidth = 88 };
        _secondary = new Button { Appearance = ControlAppearance.Secondary, Height = 34, MinWidth = 88, Margin = new Thickness(0, 0, 8, 0) };
        _primary.Click += (_, _) => { PrimaryClick?.Invoke(this, EventArgs.Empty); Close(); };
        _secondary.Click += (_, _) => { SecondaryClick?.Invoke(this, EventArgs.Empty); Close(); };

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 14, 0, 0),
            Spacing = 0,
            Children = { _secondary, _primary }
        };
        var body = new StackPanel { Children = { _title, _message, _contentSlot, buttons } };
        var root = new Grid { RowDefinitions = { new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Auto) } };
        root.Children.Add(_close);
        root.Children.Add(body);
        Grid.SetRow(body, 1);
        Child = root;
        FlyTheme.Track(this, ApplyTheme);
    }

    public string Title
    {
        get => GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public string Message
    {
        get => GetValue(MessageProperty);
        set => SetValue(MessageProperty, value);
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

    public bool IsOpen
    {
        get => GetValue(IsOpenProperty);
        set => SetValue(IsOpenProperty, value);
    }

    public TimeSpan Timeout
    {
        get => GetValue(TimeoutProperty);
        set => SetValue(TimeoutProperty, value);
    }

    public object? Content
    {
        get => GetValue(ContentProperty);
        set => SetValue(ContentProperty, value);
    }

    public event EventHandler? PrimaryClick;
    public event EventHandler? SecondaryClick;
    public event EventHandler? Closed;

    public void Show() => IsOpen = true;
    public void Close() => IsOpen = false;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsOpenProperty)
            OnIsOpenChanged((bool)change.NewValue!);
        else if (change.Property == TitleProperty || change.Property == MessageProperty ||
                 change.Property == PrimaryButtonTextProperty || change.Property == SecondaryButtonTextProperty ||
                 change.Property == ContentProperty)
            ApplyTheme();
    }

    private void OnIsOpenChanged(bool open)
    {
        IsVisible = open;
        _timer.Stop();
        if (open && Timeout > TimeSpan.Zero)
        {
            _timer.Interval = Timeout;
            _timer.Start();
        }
        else if (!open)
            Closed?.Invoke(this, EventArgs.Empty);
    }

    private void ApplyTheme()
    {
        Background = Brush("PopupBackgroundBrush") ?? Brush("CardBg") ?? Brushes.White;
        BorderBrush = Brush("StrokeSecondaryBrush") ?? Brushes.LightGray;
        _title.Text = Title;
        _title.Foreground = Brush("TextPrimaryBrush") ?? Brushes.Black;
        _title.IsVisible = !string.IsNullOrEmpty(Title);
        _message.Text = Message;
        _message.Foreground = Brush("TextSecondaryBrush") ?? Brushes.Gray;
        _message.IsVisible = !string.IsNullOrEmpty(Message);
        _primary.Content = PrimaryButtonText;
        _secondary.Content = SecondaryButtonText;
        _contentSlot.Content = Content;
        _contentSlot.IsVisible = Content is not null;
        IsVisible = IsOpen;
    }

    private IBrush? Brush(string key) =>
        global::Avalonia.Application.Current?.TryGetResource(key, ActualThemeVariant, out var r) == true ? r as IBrush : null;
}