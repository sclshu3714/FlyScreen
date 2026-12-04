using MauiLabel = Microsoft.Maui.Controls.Label;

namespace FlyScreen.Ui.Maui.Controls;

/// <summary>色卡，对标 WPF CardColor（Color / Title / Subtitle）。</summary>
public class CardColor : FlyContentView
{
    public static readonly BindableProperty ColorProperty =
        BindableProperty.Create(nameof(Color), typeof(Color), typeof(CardColor), Colors.Transparent,
            propertyChanged: (b, _, n) => ((CardColor)b).OnColorChanged((Color)n));

    private static readonly BindablePropertyKey ColorBrushPropertyKey =
        BindableProperty.CreateReadOnly(nameof(ColorBrush), typeof(Brush), typeof(CardColor), Brush.Transparent);

    public static readonly BindableProperty ColorBrushProperty = ColorBrushPropertyKey.BindableProperty;

    public static readonly BindableProperty TitleProperty =
        BindableProperty.Create(nameof(Title), typeof(string), typeof(CardColor), string.Empty,
            propertyChanged: RefreshOnChanged);

    public static readonly BindableProperty SubtitleProperty =
        BindableProperty.Create(nameof(Subtitle), typeof(string), typeof(CardColor), string.Empty,
            propertyChanged: RefreshOnChanged);

    public static readonly BindableProperty CornerRadiusProperty =
        BindableProperty.Create(nameof(CornerRadius), typeof(CornerRadius), typeof(CardColor), new CornerRadius(8),
            propertyChanged: RefreshOnChanged);

    private readonly Border _root;
    private readonly BoxView _swatch = new() { HeightRequest = 72 };
    private readonly MauiLabel _title = new() { FontAttributes = FontAttributes.Bold, FontSize = 14 };
    private readonly MauiLabel _subtitle = new() { FontSize = 12, Margin = new Thickness(0, 4, 0, 0) };
    private readonly ContentPresenter _presenter = new() { Margin = new Thickness(0, 8, 0, 0) };

    public CardColor()
    {
        MinimumWidthRequest = 160;
        var body = new VerticalStackLayout
        {
            Margin = new Thickness(12),
            Children = { _title, _subtitle, _presenter }
        };
        var grid = new Grid
        {
            RowDefinitions = { new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Auto) }
        };
        grid.Add(_swatch, 0, 0);
        grid.Add(body, 0, 1);
        _root = FlyVisuals.CreateBorder(8);
        _root.Content = grid;
        InitializeTemplate(_root);
    }

    public Color Color
    {
        get => (Color)GetValue(ColorProperty);
        set => SetValue(ColorProperty, value);
    }

    public Brush ColorBrush => (Brush)GetValue(ColorBrushProperty);

    public string Title
    {
        get => (string)GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public string Subtitle
    {
        get => (string)GetValue(SubtitleProperty);
        set => SetValue(SubtitleProperty, value);
    }

    public CornerRadius CornerRadius
    {
        get => (CornerRadius)GetValue(CornerRadiusProperty);
        set => SetValue(CornerRadiusProperty, value);
    }

    private void OnColorChanged(Color color)
    {
        SetValue(ColorBrushPropertyKey, new SolidColorBrush(color));
        _swatch.Color = color;
    }

    protected override void OnRefresh()
    {
        _root.BackgroundColor = ThemeColors.Get("CardBackground", Colors.White);
        _root.Stroke = ThemeColors.Get("StrokeSecondary", Colors.LightGray);
        FlyVisuals.SetCornerRadius(_root, CornerRadius);
        _swatch.Color = Color;
        _title.Text = Title;
        _title.TextColor = ThemeColors.Get("TextPrimary", Colors.Black);
        _subtitle.Text = Subtitle;
        _subtitle.TextColor = ThemeColors.Get("TextSecondary", Colors.Gray);
        _subtitle.IsVisible = !string.IsNullOrEmpty(Subtitle);
        _presenter.IsVisible = Content is not null;
    }

    protected override void OnPropertyChanged(string? propertyName = null)
    {
        base.OnPropertyChanged(propertyName);
        if (propertyName == nameof(Content))
            Refresh();
    }
}
