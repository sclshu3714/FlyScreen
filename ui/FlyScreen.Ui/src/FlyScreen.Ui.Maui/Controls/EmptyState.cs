using FlyScreen.Ui.Contracts;
using MauiLabel = Microsoft.Maui.Controls.Label;

namespace FlyScreen.Ui.Maui.Controls;

/// <summary>空状态：标题 / 说明 / 可选图标与操作区。</summary>
public class EmptyState : FlyContentView, IIconControl
{
    public static readonly BindableProperty TitleProperty =
        BindableProperty.Create(nameof(Title), typeof(string), typeof(EmptyState), string.Empty,
            propertyChanged: RefreshOnChanged);

    public static readonly BindableProperty DescriptionProperty =
        BindableProperty.Create(nameof(Description), typeof(string), typeof(EmptyState), string.Empty,
            propertyChanged: RefreshOnChanged);

    public static readonly BindableProperty IconProperty =
        BindableProperty.Create(nameof(Icon), typeof(object), typeof(EmptyState), propertyChanged: RefreshOnChanged);

    public static readonly BindableProperty ActionProperty =
        BindableProperty.Create(nameof(Action), typeof(object), typeof(EmptyState), propertyChanged: RefreshOnChanged);

    private readonly VerticalStackLayout _stack = new() { Spacing = 0, MaximumWidthRequest = 420 };
    private readonly ContentView _iconHost = new() { HorizontalOptions = LayoutOptions.Center, Margin = new Thickness(0, 0, 0, 12) };
    private readonly MauiLabel _title = new() { FontSize = 18, FontAttributes = FontAttributes.Bold, HorizontalTextAlignment = TextAlignment.Center };
    private readonly MauiLabel _description = new() { FontSize = 14, HorizontalTextAlignment = TextAlignment.Center, Margin = new Thickness(0, 8, 0, 0) };
    private readonly ContentView _actionHost = new() { HorizontalOptions = LayoutOptions.Center, Margin = new Thickness(0, 16, 0, 0) };
    private readonly ContentPresenter _contentSlot = new() { HorizontalOptions = LayoutOptions.Center, Margin = new Thickness(0, 12, 0, 0) };

    public EmptyState()
    {
        _stack.Children.Add(_iconHost);
        _stack.Children.Add(_title);
        _stack.Children.Add(_description);
        _stack.Children.Add(_actionHost);
        _stack.Children.Add(_contentSlot);
        HorizontalOptions = VerticalOptions = LayoutOptions.Center;
        InitializeTemplate(_stack);
    }

    public string Title
    {
        get => (string)GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public string Description
    {
        get => (string)GetValue(DescriptionProperty);
        set => SetValue(DescriptionProperty, value);
    }

    public object? Icon
    {
        get => GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }

    public object? Action
    {
        get => GetValue(ActionProperty);
        set => SetValue(ActionProperty, value);
    }

    protected override void OnRefresh()
    {
        var secondary = ThemeColors.Get("TextSecondary", Colors.Gray);
        _iconHost.Content = FlyVisuals.ToView(Icon, secondary, 32);
        _iconHost.IsVisible = Icon is not null;
        _title.Text = Title;
        _title.TextColor = ThemeColors.Get("TextPrimary", Colors.Black);
        _title.IsVisible = !string.IsNullOrEmpty(Title);
        _description.Text = Description;
        _description.TextColor = secondary;
        _description.IsVisible = !string.IsNullOrEmpty(Description);
        _actionHost.Content = FlyVisuals.ToView(Action);
        _actionHost.IsVisible = Action is not null;
        _contentSlot.Content = Content;
        _contentSlot.IsVisible = Content is not null;
    }
}