using FlyScreen.Ui.Appearance;
using FlyScreen.Ui.Contracts;
using MauiLabel = Microsoft.Maui.Controls.Label;

namespace FlyScreen.Ui.Maui.Controls;

/// <summary>
/// 状态徽标，对标 WPF Badge（Appearance + CornerRadius）。
/// 扩展：<see cref="Text"/> 便捷文本（MAUI Content 仅接受 View）。
/// </summary>
public class Badge : FlyContentView, IAppearanceControl
{
    public static readonly BindableProperty AppearanceProperty =
        BindableProperty.Create(nameof(Appearance), typeof(ControlAppearance), typeof(Badge), ControlAppearance.Primary,
            propertyChanged: RefreshOnChanged);

    public static readonly BindableProperty CornerRadiusProperty =
        BindableProperty.Create(nameof(CornerRadius), typeof(CornerRadius), typeof(Badge), new CornerRadius(10),
            propertyChanged: RefreshOnChanged);

    public static readonly BindableProperty TextProperty =
        BindableProperty.Create(nameof(Text), typeof(string), typeof(Badge), string.Empty, propertyChanged: RefreshOnChanged);

    private readonly Border _root;
    private readonly MauiLabel _text = new()
    {
        FontSize = 12,
        HorizontalTextAlignment = TextAlignment.Center,
        VerticalTextAlignment = TextAlignment.Center
    };

    public Badge()
    {
        HorizontalOptions = LayoutOptions.Start;
        VerticalOptions = LayoutOptions.Center;
        var grid = new Grid { Children = { _text, new ContentPresenter() } };
        _root = FlyVisuals.CreateBorder(10, 0);
        _root.Content = grid;
        Padding = new Thickness(8, 2);
        InitializeTemplate(_root);
    }

    public ControlAppearance Appearance
    {
        get => (ControlAppearance)GetValue(AppearanceProperty);
        set => SetValue(AppearanceProperty, value);
    }

    public CornerRadius CornerRadius
    {
        get => (CornerRadius)GetValue(CornerRadiusProperty);
        set => SetValue(CornerRadiusProperty, value);
    }

    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    protected override void OnRefresh()
    {
        var (background, foreground, _) = Appearance switch
        {
            ControlAppearance.Light or ControlAppearance.Dark => FlyVisuals.Appearance(ControlAppearance.Primary),
            _ => FlyVisuals.Appearance(Appearance)
        };
        _root.Padding = Padding;
        _root.BackgroundColor = background;
        FlyVisuals.SetCornerRadius(_root, CornerRadius);
        _text.Text = Text;
        _text.TextColor = foreground;
        _text.IsVisible = !string.IsNullOrEmpty(Text);
    }
}

public enum InfoBadgeSeverity
{
    Attention,
    Informational,
    Success,
    Caution,
    Critical
}

/// <summary>信息徽标，对标 WPF InfoBadge（Severity + Value + Icon）。</summary>
public class InfoBadge : ContentView, IIconControl
{
    public static readonly BindableProperty ValueProperty =
        BindableProperty.Create(nameof(Value), typeof(string), typeof(InfoBadge), string.Empty,
            propertyChanged: (b, _, _) => ((InfoBadge)b).Apply());

    public static readonly BindableProperty SeverityProperty =
        BindableProperty.Create(nameof(Severity), typeof(InfoBadgeSeverity), typeof(InfoBadge), InfoBadgeSeverity.Informational,
            propertyChanged: (b, _, _) => ((InfoBadge)b).Apply());

    public static readonly BindableProperty IconProperty =
        BindableProperty.Create(nameof(Icon), typeof(object), typeof(InfoBadge),
            propertyChanged: (b, _, _) => ((InfoBadge)b).Apply());

    public static readonly BindableProperty CornerRadiusProperty =
        BindableProperty.Create(nameof(CornerRadius), typeof(CornerRadius), typeof(InfoBadge), new CornerRadius(8),
            propertyChanged: (b, _, _) => ((InfoBadge)b).Apply());

    private readonly Border _root;
    private readonly ContentView _iconHost = new() { WidthRequest = 12, HeightRequest = 12 };
    private readonly MauiLabel _value = new()
    {
        FontSize = 11,
        FontAttributes = FontAttributes.Bold,
        VerticalTextAlignment = TextAlignment.Center
    };

    public InfoBadge()
    {
        HorizontalOptions = LayoutOptions.Start;
        VerticalOptions = LayoutOptions.Center;
        _root = FlyVisuals.CreateBorder(8, 0);
        _root.Padding = new Thickness(6, 2);
        _root.MinimumWidthRequest = 16;
        _root.MinimumHeightRequest = 16;
        _root.Content = new HorizontalStackLayout
        {
            Spacing = 4,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
            Children = { _iconHost, _value }
        };
        Content = _root;
        FlyVisuals.TrackTheme(this, Apply);
    }

    public string Value
    {
        get => (string)GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    public InfoBadgeSeverity Severity
    {
        get => (InfoBadgeSeverity)GetValue(SeverityProperty);
        set => SetValue(SeverityProperty, value);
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

    private void Apply()
    {
        if (_root is null) return;
        var key = Severity switch
        {
            InfoBadgeSeverity.Attention => "Accent",
            InfoBadgeSeverity.Success => "Success",
            InfoBadgeSeverity.Caution => "Caution",
            InfoBadgeSeverity.Critical => "Danger",
            _ => "Info"
        };
        _root.BackgroundColor = ThemeColors.Get(key, Colors.DodgerBlue);
        FlyVisuals.SetCornerRadius(_root, CornerRadius);
        _iconHost.Content = FlyVisuals.ToView(Icon, Colors.White, 11);
        _iconHost.IsVisible = Icon is not null;
        _value.Text = Value;
        _value.TextColor = Colors.White;
        _value.IsVisible = !string.IsNullOrEmpty(Value);
    }
}
