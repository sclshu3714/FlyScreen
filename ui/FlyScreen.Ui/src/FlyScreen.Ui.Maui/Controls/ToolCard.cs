using System.Windows.Input;
using FlyScreen.Ui.Appearance;
using FlyScreen.Ui.Contracts;
using FlyScreen.Ui.Icons;
using MauiLabel = Microsoft.Maui.Controls.Label;

namespace FlyScreen.Ui.Maui.Controls;

/// <summary>工具卡：图标 / 标题 / 状态 / 进度 / 更多菜单。</summary>
public class ToolCard : FlyContentView, IIconControl
{
    public static readonly BindableProperty TitleProperty =
        BindableProperty.Create(nameof(Title), typeof(string), typeof(ToolCard), string.Empty,
            propertyChanged: RefreshOnChanged);

    public static readonly BindableProperty SubtitleProperty =
        BindableProperty.Create(nameof(Subtitle), typeof(string), typeof(ToolCard), string.Empty,
            propertyChanged: RefreshOnChanged);

    public static readonly BindableProperty IconProperty =
        BindableProperty.Create(nameof(Icon), typeof(object), typeof(ToolCard), propertyChanged: RefreshOnChanged);

    public static readonly BindableProperty StatusBrushProperty =
        BindableProperty.Create(nameof(StatusBrush), typeof(Color), typeof(ToolCard), propertyChanged: RefreshOnChanged);

    public static readonly BindableProperty ProgressProperty =
        BindableProperty.Create(nameof(Progress), typeof(double), typeof(ToolCard), 0d,
            propertyChanged: RefreshOnChanged);

    public static readonly BindableProperty IsProgressVisibleProperty =
        BindableProperty.Create(nameof(IsProgressVisible), typeof(bool), typeof(ToolCard), false,
            propertyChanged: RefreshOnChanged);

    public static readonly BindableProperty MoreCommandProperty =
        BindableProperty.Create(nameof(MoreCommand), typeof(ICommand), typeof(ToolCard));

    private readonly Border _root;
    private readonly Border _iconPlate;
    private readonly ContentView _iconHost = new() { HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center };
    private readonly MauiLabel _title = new() { FontAttributes = FontAttributes.Bold, FontSize = 14 };
    private readonly MauiLabel _subtitle = new() { FontSize = 12, Margin = new Thickness(0, 2, 0, 0) };
    private readonly Button _more;
    private readonly ProgressBar _progress;
    private readonly ContentPresenter _contentSlot = new() { Margin = new Thickness(0, 10, 0, 0) };

    public ToolCard()
    {
        _iconPlate = new Border
        {
            WidthRequest = 40,
            HeightRequest = 40,
            StrokeThickness = 0,
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 10 },
            Margin = new Thickness(0, 0, 12, 0),
            Content = _iconHost
        };
        _more = new Button
        {
            Appearance = ControlAppearance.Transparent,
            Icon = Symbol.MoreVertical,
            WidthRequest = 28,
            HeightRequest = 28,
            Padding = new Thickness(0)
        };
        _more.Clicked += (_, _) => OnMoreClick();

        var header = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto)
            }
        };
        var titles = new VerticalStackLayout { VerticalOptions = LayoutOptions.Center, Children = { _title, _subtitle } };
        header.Add(_iconPlate, 0, 0);
        header.Add(titles, 1, 0);
        header.Add(_more, 2, 0);

        _progress = new ProgressBar { HeightRequest = 4, Margin = new Thickness(0, 10, 0, 0) };

        var stack = new VerticalStackLayout { Spacing = 0, Children = { header, _progress, _contentSlot } };
        _root = FlyVisuals.CreateBorder(12);
        _root.Content = stack;
        Padding = new Thickness(14);
        InitializeTemplate(_root);
    }

    public event EventHandler? MoreClick;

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

    public object? Icon
    {
        get => GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }

    public Color StatusBrush
    {
        get => (Color)GetValue(StatusBrushProperty);
        set => SetValue(StatusBrushProperty, value);
    }

    public double Progress
    {
        get => (double)GetValue(ProgressProperty);
        set => SetValue(ProgressProperty, value);
    }

    public bool IsProgressVisible
    {
        get => (bool)GetValue(IsProgressVisibleProperty);
        set => SetValue(IsProgressVisibleProperty, value);
    }

    public ICommand? MoreCommand
    {
        get => (ICommand?)GetValue(MoreCommandProperty);
        set => SetValue(MoreCommandProperty, value);
    }

    private void OnMoreClick()
    {
        if (MoreCommand?.CanExecute(null) == true)
            MoreCommand.Execute(null);
        MoreClick?.Invoke(this, EventArgs.Empty);
    }

    protected override void OnRefresh()
    {
        _root.Padding = Padding;
        _root.BackgroundColor = ThemeColors.Get("CardBg", ThemeColors.Get("CardBackground", Colors.White));
        _root.Stroke = ThemeColors.Get("Line", ThemeColors.Get("StrokeSecondary", Colors.LightGray));
        _iconPlate.BackgroundColor = StatusBrush != default
            ? StatusBrush
            : ThemeColors.Get("SubtleBg", ThemeColors.Get("FillTertiary", Colors.LightGray));
        _iconHost.Content = FlyVisuals.ToView(Icon);
        _title.Text = Title;
        _title.TextColor = ThemeColors.Get("TextPrimary", Colors.Black);
        _subtitle.Text = Subtitle;
        _subtitle.TextColor = ThemeColors.Get("TextSecondary", Colors.Gray);
        _subtitle.IsVisible = !string.IsNullOrEmpty(Subtitle);
        _progress.Value = Progress;
        _progress.IsVisible = IsProgressVisible;
        _contentSlot.Content = Content;
        _contentSlot.IsVisible = Content is not null;
    }
}