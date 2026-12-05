using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Layout;
using Avalonia.Media;
using FlyScreen.Ui.Contracts;

namespace FlyScreen.Ui.Avalonia.Controls;

/// <summary>空状态：标题 / 说明 / 可选图标与操作区。</summary>
public class EmptyState : Border, IIconControl
{
    public static readonly StyledProperty<string> TitleProperty =
        AvaloniaProperty.Register<EmptyState, string>(nameof(Title), string.Empty);

    public static readonly StyledProperty<string> DescriptionProperty =
        AvaloniaProperty.Register<EmptyState, string>(nameof(Description), string.Empty);

    public static readonly StyledProperty<object?> IconProperty =
        AvaloniaProperty.Register<EmptyState, object?>(nameof(Icon));

    public static readonly StyledProperty<object?> ActionProperty =
        AvaloniaProperty.Register<EmptyState, object?>(nameof(Action));

    public static readonly StyledProperty<object?> ContentProperty =
        ContentControl.ContentProperty.AddOwner<EmptyState>();

    private readonly StackPanel _stack = new() { Spacing = 0, MaxWidth = 420 };
    private readonly ContentPresenter _iconHost = new() { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 12) };
    private readonly TextBlock _title = new() { FontSize = 18, FontWeight = FontWeight.SemiBold, TextAlignment = TextAlignment.Center };
    private readonly TextBlock _description = new() { FontSize = 14, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 8, 0, 0), TextWrapping = TextWrapping.Wrap };
    private readonly ContentPresenter _actionHost = new() { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 16, 0, 0) };
    private readonly ContentPresenter _contentSlot = new() { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 12, 0, 0) };

    public EmptyState()
    {
        BorderThickness = new Thickness(0);
        Background = Brushes.Transparent;
        HorizontalAlignment = HorizontalAlignment.Center;
        VerticalAlignment = VerticalAlignment.Center;
        _stack.Children.Add(_iconHost);
        _stack.Children.Add(_title);
        _stack.Children.Add(_description);
        _stack.Children.Add(_actionHost);
        _stack.Children.Add(_contentSlot);
        Child = _stack;
        FlyTheme.Track(this, ApplyTheme);
    }

    public string Title
    {
        get => GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public string Description
    {
        get => GetValue(DescriptionProperty);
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

    public object? Content
    {
        get => GetValue(ContentProperty);
        set => SetValue(ContentProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == TitleProperty || change.Property == DescriptionProperty ||
            change.Property == IconProperty || change.Property == ActionProperty || change.Property == ContentProperty)
            ApplyTheme();
    }

    private void ApplyTheme()
    {
        var secondary = Brush("TextSecondaryBrush") ?? Brushes.Gray;
        _iconHost.Content = Icon;
        _iconHost.IsVisible = Icon is not null;
        _title.Text = Title;
        _title.Foreground = Brush("TextPrimaryBrush") ?? Brushes.Black;
        _title.IsVisible = !string.IsNullOrEmpty(Title);
        _description.Text = Description;
        _description.Foreground = secondary;
        _description.IsVisible = !string.IsNullOrEmpty(Description);
        _actionHost.Content = Action;
        _actionHost.IsVisible = Action is not null;
        _contentSlot.Content = Content;
        _contentSlot.IsVisible = Content is not null;
    }

    private IBrush? Brush(string key) =>
        global::Avalonia.Application.Current?.TryGetResource(key, ActualThemeVariant, out var r) == true ? r as IBrush : null;
}