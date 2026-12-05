using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Layout;
using Avalonia.Media;
using FlyScreen.Ui.Appearance;
using FlyScreen.Ui.Contracts;
using FlyScreen.Ui.Icons;

namespace FlyScreen.Ui.Avalonia.Controls;

/// <summary>工具卡：图标 / 标题 / 状态 / 进度 / 更多菜单。</summary>
public class ToolCard : Border, IIconControl
{
    public static readonly StyledProperty<string> TitleProperty =
        AvaloniaProperty.Register<ToolCard, string>(nameof(Title), string.Empty);

    public static readonly StyledProperty<string> SubtitleProperty =
        AvaloniaProperty.Register<ToolCard, string>(nameof(Subtitle), string.Empty);

    public static readonly StyledProperty<object?> IconProperty =
        AvaloniaProperty.Register<ToolCard, object?>(nameof(Icon));

    public static readonly StyledProperty<IBrush?> StatusBrushProperty =
        AvaloniaProperty.Register<ToolCard, IBrush?>(nameof(StatusBrush));

    public static readonly StyledProperty<double> ProgressProperty =
        AvaloniaProperty.Register<ToolCard, double>(nameof(Progress));

    public static readonly StyledProperty<bool> IsProgressVisibleProperty =
        AvaloniaProperty.Register<ToolCard, bool>(nameof(IsProgressVisible));

    public static readonly StyledProperty<ICommand?> MoreCommandProperty =
        AvaloniaProperty.Register<ToolCard, ICommand?>(nameof(MoreCommand));

    public static readonly StyledProperty<object?> ContentProperty =
        ContentControl.ContentProperty.AddOwner<ToolCard>();

    private readonly Border _iconPlate;
    private readonly ContentPresenter _iconHost = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _title = new() { FontWeight = FontWeight.SemiBold, FontSize = 14 };
    private readonly TextBlock _subtitle = new() { FontSize = 12, Margin = new Thickness(0, 2, 0, 0) };
    private readonly Button _more;
    private readonly ProgressBar _progress;
    private readonly ContentPresenter _contentSlot = new() { Margin = new Thickness(0, 10, 0, 0) };

    public ToolCard()
    {
        CornerRadius = new CornerRadius(12);
        BorderThickness = new Thickness(1);
        Padding = new Thickness(14);
        _iconPlate = new Border
        {
            Width = 40,
            Height = 40,
            CornerRadius = new CornerRadius(10),
            Margin = new Thickness(0, 0, 12, 0),
            Child = _iconHost
        };
        _more = new Button
        {
            Appearance = ControlAppearance.Transparent,
            Icon = Symbol.MoreVertical,
            Width = 28,
            Height = 28,
            Padding = new Thickness(0)
        };
        _more.Click += (_, _) => OnMoreClick();

        var header = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto)
            }
        };
        var titles = new StackPanel { Spacing = 0, VerticalAlignment = VerticalAlignment.Center, Children = { _title, _subtitle } };
        header.Children.Add(_iconPlate);
        header.Children.Add(titles);
        header.Children.Add(_more);
        Grid.SetColumn(titles, 1);
        Grid.SetColumn(_more, 2);

        _progress = new ProgressBar { Height = 4, Margin = new Thickness(0, 10, 0, 0) };

        Child = new StackPanel
        {
            Spacing = 0,
            Children = { header, _progress, _contentSlot }
        };
        FlyTheme.Track(this, ApplyTheme);
    }

    public event EventHandler? MoreClick;

    public string Title
    {
        get => GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public string Subtitle
    {
        get => GetValue(SubtitleProperty);
        set => SetValue(SubtitleProperty, value);
    }

    public object? Icon
    {
        get => GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }

    public IBrush? StatusBrush
    {
        get => GetValue(StatusBrushProperty);
        set => SetValue(StatusBrushProperty, value);
    }

    public double Progress
    {
        get => GetValue(ProgressProperty);
        set => SetValue(ProgressProperty, value);
    }

    public bool IsProgressVisible
    {
        get => GetValue(IsProgressVisibleProperty);
        set => SetValue(IsProgressVisibleProperty, value);
    }

    public ICommand? MoreCommand
    {
        get => GetValue(MoreCommandProperty);
        set => SetValue(MoreCommandProperty, value);
    }

    public object? Content
    {
        get => GetValue(ContentProperty);
        set => SetValue(ContentProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == TitleProperty || change.Property == SubtitleProperty ||
            change.Property == IconProperty || change.Property == StatusBrushProperty ||
            change.Property == ProgressProperty || change.Property == IsProgressVisibleProperty || change.Property == ContentProperty)
            ApplyTheme();
    }

    private void OnMoreClick()
    {
        if (MoreCommand?.CanExecute(null) == true)
            MoreCommand.Execute(null);
        MoreClick?.Invoke(this, EventArgs.Empty);
    }

    private void ApplyTheme()
    {
        Background = Brush("CardBg") ?? Brush("CardBackgroundBrush") ?? Brushes.White;
        BorderBrush = Brush("Line") ?? Brush("StrokeSecondaryBrush") ?? Brushes.LightGray;
        _iconPlate.Background = StatusBrush ?? Brush("SubtleBg") ?? Brush("FillTertiaryBrush") ?? Brushes.Gainsboro;
        _iconHost.Content = Icon;
        _title.Text = Title;
        _title.Foreground = Brush("TextPrimaryBrush") ?? Brushes.Black;
        _subtitle.Text = Subtitle;
        _subtitle.Foreground = Brush("TextSecondaryBrush") ?? Brushes.Gray;
        _subtitle.IsVisible = !string.IsNullOrEmpty(Subtitle);
        _progress.Value = Progress;
        _progress.Maximum = 100;
        _progress.IsVisible = IsProgressVisible;
        _contentSlot.Content = Content;
        _contentSlot.IsVisible = Content is not null;
    }

    private IBrush? Brush(string key) =>
        global::Avalonia.Application.Current?.TryGetResource(key, ActualThemeVariant, out var r) == true ? r as IBrush : null;
}