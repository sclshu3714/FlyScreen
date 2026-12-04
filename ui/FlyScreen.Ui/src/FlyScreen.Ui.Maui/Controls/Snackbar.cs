using FlyScreen.Ui.Appearance;
using FlyScreen.Ui.Contracts;
using FlyScreen.Ui.Icons;
using MauiLabel = Microsoft.Maui.Controls.Label;

namespace FlyScreen.Ui.Maui.Controls;

/// <summary>Snackbar 宿主，对标 WPF SnackbarPresenter（置于页面根 Grid 顶层，底部居中）。</summary>
public class SnackbarPresenter : ContentView
{
    public SnackbarPresenter()
    {
        HorizontalOptions = LayoutOptions.Center;
        VerticalOptions = LayoutOptions.End;
        Margin = new Thickness(24);
    }
}

/// <summary>
/// 临时底部通知，对标 WPF Snackbar（ShowAsync + Timeout + Appearance + 关闭按钮）。
/// 扩展：<see cref="Message"/> 便捷正文文本（MAUI Content 仅接受 View）。
/// </summary>
public class Snackbar : FlyContentView, IAppearanceControl, IIconControl
{
    public static readonly BindableProperty TitleProperty =
        BindableProperty.Create(nameof(Title), typeof(string), typeof(Snackbar), string.Empty, propertyChanged: RefreshOnChanged);

    public static readonly BindableProperty MessageProperty =
        BindableProperty.Create(nameof(Message), typeof(string), typeof(Snackbar), string.Empty, propertyChanged: RefreshOnChanged);

    public static readonly BindableProperty AppearanceProperty =
        BindableProperty.Create(nameof(Appearance), typeof(ControlAppearance), typeof(Snackbar), ControlAppearance.Secondary,
            propertyChanged: RefreshOnChanged);

    public static readonly BindableProperty IconProperty =
        BindableProperty.Create(nameof(Icon), typeof(object), typeof(Snackbar), propertyChanged: RefreshOnChanged);

    public static readonly BindableProperty TimeoutProperty =
        BindableProperty.Create(nameof(Timeout), typeof(TimeSpan), typeof(Snackbar), TimeSpan.FromSeconds(3));

    public static readonly BindableProperty IsOpenProperty =
        BindableProperty.Create(nameof(IsOpen), typeof(bool), typeof(Snackbar), false, BindingMode.TwoWay,
            propertyChanged: RefreshOnChanged);

    public static readonly BindableProperty IsCloseButtonEnabledProperty =
        BindableProperty.Create(nameof(IsCloseButtonEnabled), typeof(bool), typeof(Snackbar), true,
            propertyChanged: RefreshOnChanged);

    private readonly SnackbarPresenter? _presenter;
    private readonly Border _root;
    private readonly ContentView _iconHost = new() { Margin = new Thickness(0, 0, 12, 0), VerticalOptions = LayoutOptions.Center };
    private readonly MauiLabel _title = new() { FontAttributes = FontAttributes.Bold };
    private readonly MauiLabel _message = new() { LineBreakMode = LineBreakMode.WordWrap, Margin = new Thickness(0, 4, 0, 0) };
    private readonly ContentPresenter _presenterSlot = new() { Margin = new Thickness(0, 4, 0, 0) };
    private readonly Border _closeButton;
    private readonly SymbolIcon _closeIcon;
    private IDispatcherTimer? _timer;
    private TaskCompletionSource? _tcs;

    public Snackbar()
    {
        _closeButton = FlyVisuals.CreateIconButton(Symbol.Close, Close, out _closeIcon);
        _closeButton.Margin = new Thickness(12, 0, 0, 0);

        var body = new VerticalStackLayout
        {
            VerticalOptions = LayoutOptions.Center,
            Children = { _title, _message, _presenterSlot }
        };
        var grid = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto)
            }
        };
        grid.Add(_iconHost, 0, 0);
        grid.Add(body, 1, 0);
        grid.Add(_closeButton, 2, 0);

        _root = FlyVisuals.CreateBorder(8);
        _root.MinimumWidthRequest = 280;
        _root.Shadow = new Shadow { Brush = Colors.Black, Opacity = 0.15f, Radius = 16, Offset = new Point(0, 4) };
        _root.Content = grid;
        Padding = new Thickness(16, 12);
        InitializeTemplate(_root);
    }

    public Snackbar(SnackbarPresenter presenter) : this() => _presenter = presenter;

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

    public ControlAppearance Appearance
    {
        get => (ControlAppearance)GetValue(AppearanceProperty);
        set => SetValue(AppearanceProperty, value);
    }

    public object? Icon
    {
        get => GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }

    public TimeSpan Timeout
    {
        get => (TimeSpan)GetValue(TimeoutProperty);
        set => SetValue(TimeoutProperty, value);
    }

    public bool IsOpen
    {
        get => (bool)GetValue(IsOpenProperty);
        set => SetValue(IsOpenProperty, value);
    }

    public bool IsCloseButtonEnabled
    {
        get => (bool)GetValue(IsCloseButtonEnabledProperty);
        set => SetValue(IsCloseButtonEnabledProperty, value);
    }

    public Task ShowAsync()
    {
        if (_presenter is not null)
            _presenter.Content = this;

        _tcs?.TrySetResult();
        IsOpen = true;
        _tcs = new TaskCompletionSource();
        _timer?.Stop();
        var dispatcher = Dispatcher ?? Application.Current?.Dispatcher;
        if (Timeout > TimeSpan.Zero && dispatcher is not null)
        {
            _timer = dispatcher.CreateTimer();
            _timer.Interval = Timeout;
            _timer.IsRepeating = false;
            _timer.Tick += (_, _) => Close();
            _timer.Start();
        }

        return _tcs.Task;
    }

    public void Close()
    {
        _timer?.Stop();
        IsOpen = false;
        if (_presenter is not null && ReferenceEquals(_presenter.Content, this))
            _presenter.Content = null;
        _tcs?.TrySetResult();
        _tcs = null;
    }

    protected override void OnPropertyChanged(string? propertyName = null)
    {
        base.OnPropertyChanged(propertyName);
        if (propertyName == nameof(Content))
            Refresh();
    }

    protected override void OnRefresh()
    {
        Color background, foreground, stroke;
        if (Appearance is ControlAppearance.Secondary or ControlAppearance.Transparent)
        {
            background = ThemeColors.Get("Layer", Colors.White);
            foreground = ThemeColors.Get("TextPrimary", Colors.Black);
            stroke = ThemeColors.Get("StrokePrimary", Colors.LightGray);
        }
        else
        {
            (background, _, stroke) = FlyVisuals.Appearance(Appearance);
            foreground = Colors.White;
        }

        _root.IsVisible = IsOpen;
        _root.Padding = Padding;
        _root.BackgroundColor = background;
        _root.Stroke = stroke;
        _iconHost.Content = FlyVisuals.ToView(Icon, foreground);
        _iconHost.IsVisible = Icon is not null;
        _title.Text = Title;
        _title.TextColor = foreground;
        _title.IsVisible = !string.IsNullOrEmpty(Title);
        _message.Text = Message;
        _message.TextColor = foreground;
        _message.IsVisible = !string.IsNullOrEmpty(Message);
        _presenterSlot.IsVisible = Content is not null;
        _closeButton.IsVisible = IsCloseButtonEnabled;
        _closeIcon.Foreground = foreground;
    }
}
