using System.Windows.Input;
using FlyScreen.Ui.Contracts;
using FlyScreen.Ui.Icons;
using MauiLabel = Microsoft.Maui.Controls.Label;

namespace FlyScreen.Ui.Maui.Controls;

/// <summary>卡片容器，对标 WPF Card（Content + Footer）。</summary>
public class Card : FlyContentView
{
    public static readonly BindableProperty FooterProperty =
        BindableProperty.Create(nameof(Footer), typeof(object), typeof(Card), propertyChanged: RefreshOnChanged);

    public static readonly BindableProperty CornerRadiusProperty =
        BindableProperty.Create(nameof(CornerRadius), typeof(CornerRadius), typeof(Card), new CornerRadius(8),
            propertyChanged: RefreshOnChanged);

    private readonly Border _root;
    private readonly ContentView _footerHost = new() { Margin = new Thickness(0, 12, 0, 0) };

    public Card()
    {
        var grid = new Grid
        {
            RowDefinitions = { new RowDefinition(GridLength.Star), new RowDefinition(GridLength.Auto) }
        };
        grid.Add(new ContentPresenter(), 0, 0);
        grid.Add(_footerHost, 0, 1);
        _root = FlyVisuals.CreateBorder(8);
        _root.Content = grid;
        Padding = new Thickness(16);
        InitializeTemplate(_root);
    }

    public object? Footer
    {
        get => GetValue(FooterProperty);
        set => SetValue(FooterProperty, value);
    }

    public CornerRadius CornerRadius
    {
        get => (CornerRadius)GetValue(CornerRadiusProperty);
        set => SetValue(CornerRadiusProperty, value);
    }

    protected override void OnRefresh()
    {
        _root.Padding = Padding;
        _root.BackgroundColor = ThemeColors.Get("CardBackground", Colors.White);
        _root.Stroke = ThemeColors.Get("StrokeSecondary", Colors.LightGray);
        FlyVisuals.SetCornerRadius(_root, CornerRadius);
        _footerHost.Content = FlyVisuals.ToView(Footer, ThemeColors.Get("TextSecondary"));
        _footerHost.IsVisible = Footer is not null;
    }
}

/// <summary>带 Header/Icon 的卡片，对标 WPF CardControl（Content 位于右侧）。</summary>
public class CardControl : FlyContentView, IIconControl
{
    public static readonly BindableProperty HeaderProperty =
        BindableProperty.Create(nameof(Header), typeof(object), typeof(CardControl), propertyChanged: RefreshOnChanged);

    public static readonly BindableProperty IconProperty =
        BindableProperty.Create(nameof(Icon), typeof(object), typeof(CardControl), propertyChanged: RefreshOnChanged);

    public static readonly BindableProperty CornerRadiusProperty =
        BindableProperty.Create(nameof(CornerRadius), typeof(CornerRadius), typeof(CardControl), new CornerRadius(8),
            propertyChanged: RefreshOnChanged);

    private readonly Border _root;
    private readonly ContentView _iconHost = new() { Margin = new Thickness(0, 0, 12, 0), VerticalOptions = LayoutOptions.Center };
    private readonly ContentView _headerHost = new() { VerticalOptions = LayoutOptions.Center };
    private bool _hover;

    public CardControl()
    {
        var left = new HorizontalStackLayout
        {
            VerticalOptions = LayoutOptions.Center,
            Margin = new Thickness(0, 0, 12, 0),
            Children = { _iconHost, _headerHost }
        };
        var grid = new Grid
        {
            ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) }
        };
        grid.Add(left, 0, 0);
        grid.Add(new ContentPresenter { HorizontalOptions = LayoutOptions.End, VerticalOptions = LayoutOptions.Center }, 1, 0);

        _root = FlyVisuals.CreateBorder(8);
        _root.Content = grid;
        var pointer = new PointerGestureRecognizer();
        pointer.PointerEntered += (_, _) => { _hover = true; Refresh(); };
        pointer.PointerExited += (_, _) => { _hover = false; Refresh(); };
        _root.GestureRecognizers.Add(pointer);

        Padding = new Thickness(16);
        InitializeTemplate(_root);
    }

    public object? Header
    {
        get => GetValue(HeaderProperty);
        set => SetValue(HeaderProperty, value);
    }

    public object? Icon
    {
        get => GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }

    public CornerRadius CornerRadius
    {
        get => (CornerRadius)GetValue(CornerRadiusProperty);
        set => SetValue(CornerRadiusProperty, value);
    }

    protected override void OnPropertyChanged(string? propertyName = null)
    {
        base.OnPropertyChanged(propertyName);
        if (propertyName == nameof(IsEnabled))
            Opacity = IsEnabled ? 1 : 0.45;
    }

    protected override void OnRefresh()
    {
        _root.Padding = Padding;
        _root.BackgroundColor = ThemeColors.Get("CardBackground", Colors.White);
        _root.Stroke = ThemeColors.Get(_hover ? "StrokePrimary" : "StrokeSecondary", Colors.LightGray);
        FlyVisuals.SetCornerRadius(_root, CornerRadius);
        _iconHost.Content = FlyVisuals.ToView(Icon);
        _iconHost.IsVisible = Icon is not null;
        _headerHost.Content = FlyVisuals.ToView(Header);
    }
}

/// <summary>可点击卡片行，对标 WPF CardAction。扩展：<see cref="Text"/> 便捷文本。</summary>
public class CardAction : FlyContentView, IIconControl
{
    public static readonly BindableProperty IconProperty =
        BindableProperty.Create(nameof(Icon), typeof(object), typeof(CardAction), propertyChanged: RefreshOnChanged);

    public static readonly BindableProperty IsChevronVisibleProperty =
        BindableProperty.Create(nameof(IsChevronVisible), typeof(bool), typeof(CardAction), true,
            propertyChanged: RefreshOnChanged);

    public static readonly BindableProperty TextProperty =
        BindableProperty.Create(nameof(Text), typeof(string), typeof(CardAction), string.Empty,
            propertyChanged: RefreshOnChanged);

    public static readonly BindableProperty CommandProperty =
        BindableProperty.Create(nameof(Command), typeof(ICommand), typeof(CardAction));

    public static readonly BindableProperty CommandParameterProperty =
        BindableProperty.Create(nameof(CommandParameter), typeof(object), typeof(CardAction));

    public static readonly BindableProperty CornerRadiusProperty =
        BindableProperty.Create(nameof(CornerRadius), typeof(CornerRadius), typeof(CardAction), new CornerRadius(8),
            propertyChanged: RefreshOnChanged);

    private readonly Border _root;
    private readonly ContentView _iconHost = new() { Margin = new Thickness(0, 0, 12, 0), VerticalOptions = LayoutOptions.Center };
    private readonly MauiLabel _text = new() { VerticalTextAlignment = TextAlignment.Center };
    private readonly SymbolIcon _chevron = new(Symbol.ChevronRight) { Margin = new Thickness(12, 0, 0, 0) };
    private bool _hover;
    private bool _pressed;

    public CardAction()
    {
        var center = new Grid { VerticalOptions = LayoutOptions.Center };
        center.Add(_text);
        center.Add(new ContentPresenter());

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
        grid.Add(center, 1, 0);
        grid.Add(_chevron, 2, 0);

        _root = FlyVisuals.CreateBorder(8);
        _root.Content = grid;

        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) => OnClicked();
        _root.GestureRecognizers.Add(tap);
        var pointer = new PointerGestureRecognizer();
        pointer.PointerEntered += (_, _) => { _hover = true; Refresh(); };
        pointer.PointerExited += (_, _) => { _hover = false; _pressed = false; Refresh(); };
        pointer.PointerPressed += (_, _) => { _pressed = true; Refresh(); };
        pointer.PointerReleased += (_, _) => { _pressed = false; Refresh(); };
        _root.GestureRecognizers.Add(pointer);

        Padding = new Thickness(16);
        InitializeTemplate(_root);
    }

    public event EventHandler? Clicked;

    public object? Icon
    {
        get => GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }

    public bool IsChevronVisible
    {
        get => (bool)GetValue(IsChevronVisibleProperty);
        set => SetValue(IsChevronVisibleProperty, value);
    }

    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public ICommand? Command
    {
        get => (ICommand?)GetValue(CommandProperty);
        set => SetValue(CommandProperty, value);
    }

    public object? CommandParameter
    {
        get => GetValue(CommandParameterProperty);
        set => SetValue(CommandParameterProperty, value);
    }

    public CornerRadius CornerRadius
    {
        get => (CornerRadius)GetValue(CornerRadiusProperty);
        set => SetValue(CornerRadiusProperty, value);
    }

    protected override void OnPropertyChanged(string? propertyName = null)
    {
        base.OnPropertyChanged(propertyName);
        if (propertyName == nameof(IsEnabled))
            Opacity = IsEnabled ? 1 : 0.45;
    }

    private void OnClicked()
    {
        if (!IsEnabled) return;
        Clicked?.Invoke(this, EventArgs.Empty);
        if (Command?.CanExecute(CommandParameter) == true)
            Command.Execute(CommandParameter);
    }

    protected override void OnRefresh()
    {
        _root.Padding = Padding;
        _root.BackgroundColor = ThemeColors.Get(
            _pressed ? "ControlFillPressed" : _hover ? "ControlFillHover" : "CardBackground", Colors.White);
        _root.Stroke = ThemeColors.Get("StrokeSecondary", Colors.LightGray);
        FlyVisuals.SetCornerRadius(_root, CornerRadius);
        _iconHost.Content = FlyVisuals.ToView(Icon);
        _iconHost.IsVisible = Icon is not null;
        _text.Text = Text;
        _text.TextColor = ThemeColors.Get("TextPrimary", Colors.Black);
        _text.IsVisible = !string.IsNullOrEmpty(Text);
        _chevron.Foreground = ThemeColors.Get("TextSecondary", Colors.Gray);
        _chevron.IsVisible = IsChevronVisible;
    }
}

/// <summary>可展开卡片，对标 WPF CardExpander。</summary>
public class CardExpander : FlyContentView, IIconControl
{
    public static readonly BindableProperty HeaderProperty =
        BindableProperty.Create(nameof(Header), typeof(object), typeof(CardExpander), propertyChanged: RefreshOnChanged);

    public static readonly BindableProperty IconProperty =
        BindableProperty.Create(nameof(Icon), typeof(object), typeof(CardExpander), propertyChanged: RefreshOnChanged);

    public static readonly BindableProperty IsExpandedProperty =
        BindableProperty.Create(nameof(IsExpanded), typeof(bool), typeof(CardExpander), false, BindingMode.TwoWay,
            propertyChanged: (b, _, _) => ((CardExpander)b).OnIsExpandedChanged());

    public static readonly BindableProperty CornerRadiusProperty =
        BindableProperty.Create(nameof(CornerRadius), typeof(CornerRadius), typeof(CardExpander), new CornerRadius(8),
            propertyChanged: RefreshOnChanged);

    private readonly Border _root;
    private readonly Grid _header;
    private readonly ContentView _iconHost = new() { Margin = new Thickness(0, 0, 12, 0), VerticalOptions = LayoutOptions.Center };
    private readonly ContentView _headerHost = new() { VerticalOptions = LayoutOptions.Center };
    private readonly SymbolIcon _chevron = new(Symbol.ChevronDown) { Margin = new Thickness(12, 0, 0, 0) };
    private readonly BoxView _divider = new() { HeightRequest = 1 };
    private readonly ContentView _contentHost = new();
    private bool _hover;

    public CardExpander()
    {
        _header = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto)
            },
            BackgroundColor = Colors.Transparent
        };
        _header.Add(_iconHost, 0, 0);
        _header.Add(_headerHost, 1, 0);
        _header.Add(_chevron, 2, 0);
        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) => { if (IsEnabled) IsExpanded = !IsExpanded; };
        _header.GestureRecognizers.Add(tap);
        var pointer = new PointerGestureRecognizer();
        pointer.PointerEntered += (_, _) => { _hover = true; Refresh(); };
        pointer.PointerExited += (_, _) => { _hover = false; Refresh(); };
        _header.GestureRecognizers.Add(pointer);

        _contentHost.Content = new ContentPresenter();

        var stack = new VerticalStackLayout { Spacing = 0, Children = { _header, _divider, _contentHost } };
        _root = FlyVisuals.CreateBorder(8);
        _root.Content = stack;

        Padding = new Thickness(16);
        InitializeTemplate(_root);
        OnIsExpandedChanged();
    }

    public object? Header
    {
        get => GetValue(HeaderProperty);
        set => SetValue(HeaderProperty, value);
    }

    public object? Icon
    {
        get => GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }

    public bool IsExpanded
    {
        get => (bool)GetValue(IsExpandedProperty);
        set => SetValue(IsExpandedProperty, value);
    }

    public CornerRadius CornerRadius
    {
        get => (CornerRadius)GetValue(CornerRadiusProperty);
        set => SetValue(CornerRadiusProperty, value);
    }

    protected override void OnPropertyChanged(string? propertyName = null)
    {
        base.OnPropertyChanged(propertyName);
        if (propertyName == nameof(IsEnabled))
            Opacity = IsEnabled ? 1 : 0.45;
    }

    private void OnIsExpandedChanged()
    {
        _divider.IsVisible = IsExpanded;
        _contentHost.IsVisible = IsExpanded;
        _chevron.Rotation = IsExpanded ? 180 : 0;
    }

    protected override void OnRefresh()
    {
        _header.Padding = Padding;
        _contentHost.Padding = Padding;
        _header.BackgroundColor = _hover ? ThemeColors.Get("ControlFillHover", Colors.Transparent) : Colors.Transparent;
        _root.BackgroundColor = ThemeColors.Get("CardBackground", Colors.White);
        _root.Stroke = ThemeColors.Get(_hover ? "StrokePrimary" : "StrokeSecondary", Colors.LightGray);
        _divider.Color = ThemeColors.Get("StrokeSecondary", Colors.LightGray);
        FlyVisuals.SetCornerRadius(_root, CornerRadius);
        _iconHost.Content = FlyVisuals.ToView(Icon);
        _iconHost.IsVisible = Icon is not null;
        _headerHost.Content = FlyVisuals.ToView(Header);
        _chevron.Foreground = ThemeColors.Get("TextSecondary", Colors.Gray);
    }
}
