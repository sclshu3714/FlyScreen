using FlyScreen.Ui.Contracts;
using FlyScreen.Ui.Icons;
using MauiLabel = Microsoft.Maui.Controls.Label;

namespace FlyScreen.Ui.Maui.Controls;

public enum InfoBarSeverity
{
    Informational,
    Success,
    Warning,
    Error
}

/// <summary>内联通知条，对标 WPF InfoBar（Severity / IsOpen / IsClosable）。</summary>
public class InfoBar : FlyContentView, IIconControl
{
    public static readonly BindableProperty TitleProperty =
        BindableProperty.Create(nameof(Title), typeof(string), typeof(InfoBar), string.Empty, propertyChanged: RefreshOnChanged);

    public static readonly BindableProperty MessageProperty =
        BindableProperty.Create(nameof(Message), typeof(string), typeof(InfoBar), string.Empty, propertyChanged: RefreshOnChanged);

    public static readonly BindableProperty SeverityProperty =
        BindableProperty.Create(nameof(Severity), typeof(InfoBarSeverity), typeof(InfoBar), InfoBarSeverity.Informational,
            propertyChanged: RefreshOnChanged);

    public static readonly BindableProperty IsOpenProperty =
        BindableProperty.Create(nameof(IsOpen), typeof(bool), typeof(InfoBar), true, BindingMode.TwoWay,
            propertyChanged: RefreshOnChanged);

    public static readonly BindableProperty IsClosableProperty =
        BindableProperty.Create(nameof(IsClosable), typeof(bool), typeof(InfoBar), true, propertyChanged: RefreshOnChanged);

    public static readonly BindableProperty IconProperty =
        BindableProperty.Create(nameof(Icon), typeof(object), typeof(InfoBar), propertyChanged: RefreshOnChanged);

    private readonly Border _root;
    private readonly ContentView _iconHost = new() { Margin = new Thickness(0, 1, 12, 0), VerticalOptions = LayoutOptions.Start };
    private readonly SymbolIcon _severityIcon = new() { IconSize = 18 };
    private readonly MauiLabel _title = new() { FontAttributes = FontAttributes.Bold };
    private readonly MauiLabel _message = new() { LineBreakMode = LineBreakMode.WordWrap, Margin = new Thickness(0, 4, 0, 0) };
    private readonly ContentPresenter _presenter = new() { Margin = new Thickness(0, 8, 0, 0) };
    private readonly Border _closeButton;
    private readonly SymbolIcon _closeIcon;

    public InfoBar()
    {
        _closeButton = FlyVisuals.CreateIconButton(Symbol.Close, () => IsOpen = false, out _closeIcon);
        _closeButton.Margin = new Thickness(12, 0, 0, 0);

        var body = new VerticalStackLayout
        {
            VerticalOptions = LayoutOptions.Center,
            Children = { _title, _message, _presenter }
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
        _root.Content = grid;
        Padding = new Thickness(12);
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

    public InfoBarSeverity Severity
    {
        get => (InfoBarSeverity)GetValue(SeverityProperty);
        set => SetValue(SeverityProperty, value);
    }

    public bool IsOpen
    {
        get => (bool)GetValue(IsOpenProperty);
        set => SetValue(IsOpenProperty, value);
    }

    public bool IsClosable
    {
        get => (bool)GetValue(IsClosableProperty);
        set => SetValue(IsClosableProperty, value);
    }

    public object? Icon
    {
        get => GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }

    public Symbol ResolveDefaultSymbol() => FlyVisuals.SeveritySymbol(Severity);

    protected override void OnPropertyChanged(string? propertyName = null)
    {
        base.OnPropertyChanged(propertyName);
        if (propertyName == nameof(Content))
            Refresh();
    }

    protected override void OnRefresh()
    {
        var key = FlyVisuals.SeverityKey(Severity);
        var accent = ThemeColors.Get(key, Colors.DodgerBlue);
        _root.IsVisible = IsOpen;
        _root.Padding = Padding;
        _root.BackgroundColor = ThemeColors.Get(key + "Background", Colors.AliceBlue);
        _root.Stroke = accent;

        _severityIcon.Symbol = ResolveDefaultSymbol();
        _severityIcon.Foreground = accent;
        _iconHost.Content = Icon is null ? _severityIcon : FlyVisuals.ToView(Icon);

        _title.Text = Title;
        _title.TextColor = ThemeColors.Get("TextPrimary", Colors.Black);
        _title.IsVisible = !string.IsNullOrEmpty(Title);
        _message.Text = Message;
        _message.TextColor = ThemeColors.Get("TextSecondary", Colors.Gray);
        _message.IsVisible = !string.IsNullOrEmpty(Message);
        _presenter.IsVisible = Content is not null;
        _closeButton.IsVisible = IsClosable;
        _closeIcon.Foreground = ThemeColors.Get("TextSecondary", Colors.Gray);
    }
}
