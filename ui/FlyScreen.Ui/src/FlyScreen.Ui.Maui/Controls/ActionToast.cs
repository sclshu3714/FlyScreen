using FlyScreen.Ui.Appearance;
using FlyScreen.Ui.Icons;
using MauiLabel = Microsoft.Maui.Controls.Label;

namespace FlyScreen.Ui.Maui.Controls;

/// <summary>可操作浮层：标题/正文 + 主/次按钮，可选超时自动关闭。</summary>
public class ActionToast : FlyContentView
{
    public static readonly BindableProperty TitleProperty =
        BindableProperty.Create(nameof(Title), typeof(string), typeof(ActionToast), string.Empty,
            propertyChanged: RefreshOnChanged);

    public static readonly BindableProperty MessageProperty =
        BindableProperty.Create(nameof(Message), typeof(string), typeof(ActionToast), string.Empty,
            propertyChanged: RefreshOnChanged);

    public static readonly BindableProperty PrimaryButtonTextProperty =
        BindableProperty.Create(nameof(PrimaryButtonText), typeof(string), typeof(ActionToast), "同意",
            propertyChanged: RefreshOnChanged);

    public static readonly BindableProperty SecondaryButtonTextProperty =
        BindableProperty.Create(nameof(SecondaryButtonText), typeof(string), typeof(ActionToast), "拒绝",
            propertyChanged: RefreshOnChanged);

    public static readonly BindableProperty IsOpenProperty =
        BindableProperty.Create(nameof(IsOpen), typeof(bool), typeof(ActionToast), false, BindingMode.TwoWay,
            propertyChanged: (b, _, n) => ((ActionToast)b).OnIsOpenChanged((bool)n));

    public static readonly BindableProperty TimeoutProperty =
        BindableProperty.Create(nameof(Timeout), typeof(TimeSpan), typeof(ActionToast), TimeSpan.Zero);

    private readonly Border _root;
    private readonly Button _close;
    private readonly MauiLabel _title = new() { FontAttributes = FontAttributes.Bold, FontSize = 14 };
    private readonly MauiLabel _message = new() { FontSize = 14, Margin = new Thickness(0, 6, 0, 0) };
    private readonly ContentPresenter _contentSlot = new() { Margin = new Thickness(0, 10, 0, 0) };
    private readonly Button _primary;
    private readonly Button _secondary;
    private IDispatcherTimer? _timer;

    public ActionToast()
    {
        _close = new Button
        {
            Appearance = ControlAppearance.Transparent,
            HorizontalOptions = LayoutOptions.End,
            WidthRequest = 28,
            HeightRequest = 28,
            Padding = new Thickness(0),
            Margin = new Thickness(0, 0, 0, 4)
        };
        _close.SetContentForegroundOverride(null);
        _close.Icon = Symbol.Close;
        _close.Clicked += (_, _) => Close();

        _primary = new Button { Appearance = ControlAppearance.Primary, HeightRequest = 34, MinimumWidthRequest = 88 };
        _secondary = new Button { Appearance = ControlAppearance.Secondary, HeightRequest = 34, MinimumWidthRequest = 88, Margin = new Thickness(0, 0, 8, 0) };
        _primary.Clicked += (_, _) => { PrimaryClick?.Invoke(this, EventArgs.Empty); Close(); };
        _secondary.Clicked += (_, _) => { SecondaryClick?.Invoke(this, EventArgs.Empty); Close(); };

        var buttons = new HorizontalStackLayout
        {
            HorizontalOptions = LayoutOptions.End,
            Margin = new Thickness(0, 14, 0, 0),
            Spacing = 0,
            Children = { _secondary, _primary }
        };
        var body = new VerticalStackLayout { Children = { _title, _message, _contentSlot, buttons } };
        var grid = new Grid { RowDefinitions = { new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Auto) } };
        grid.Add(_close, 0, 0);
        grid.Add(body, 0, 1);

        _root = FlyVisuals.CreateBorder(12);
        _root.Padding = new Thickness(16);
        _root.MinimumWidthRequest = 320;
        _root.MaximumWidthRequest = 420;
        _root.Content = grid;
        HorizontalOptions = LayoutOptions.End;
        VerticalOptions = LayoutOptions.End;
        Margin = new Thickness(16);
        IsVisible = false;
        InitializeTemplate(_root);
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

    public bool IsOpen
    {
        get => (bool)GetValue(IsOpenProperty);
        set => SetValue(IsOpenProperty, value);
    }

    public TimeSpan Timeout
    {
        get => (TimeSpan)GetValue(TimeoutProperty);
        set => SetValue(TimeoutProperty, value);
    }

    public event EventHandler? PrimaryClick;
    public event EventHandler? SecondaryClick;
    public event EventHandler? Closed;

    public void Show() => IsOpen = true;
    public void Close() => IsOpen = false;

    private void OnIsOpenChanged(bool open)
    {
        IsVisible = open;
        _timer?.Stop();
        if (open && Timeout > TimeSpan.Zero)
        {
            var dispatcher = Dispatcher ?? Application.Current?.Dispatcher;
            if (dispatcher is not null)
            {
                _timer = dispatcher.CreateTimer();
                _timer.Interval = Timeout;
                _timer.IsRepeating = false;
                _timer.Tick += (_, _) => Close();
                _timer.Start();
            }
        }
        else if (!open)
            Closed?.Invoke(this, EventArgs.Empty);
        Refresh();
    }

    protected override void OnRefresh()
    {
        var fg = ThemeColors.Get("TextPrimary", Colors.Black);
        var secondary = ThemeColors.Get("TextSecondary", Colors.Gray);
        _root.BackgroundColor = ThemeColors.Get("PopupBackground", ThemeColors.Get("CardBackground", Colors.White));
        _root.Stroke = ThemeColors.Get("StrokeSecondary", Colors.LightGray);
        _title.Text = Title;
        _title.TextColor = fg;
        _title.IsVisible = !string.IsNullOrEmpty(Title);
        _message.Text = Message;
        _message.TextColor = secondary;
        _message.IsVisible = !string.IsNullOrEmpty(Message);
        _primary.Text = PrimaryButtonText;
        _secondary.Text = SecondaryButtonText;
        _contentSlot.Content = Content;
        _contentSlot.IsVisible = Content is not null;
        IsVisible = IsOpen;
    }
}