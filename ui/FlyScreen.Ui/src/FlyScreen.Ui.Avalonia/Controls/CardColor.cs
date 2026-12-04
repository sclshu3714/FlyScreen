using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace FlyScreen.Ui.Avalonia.Controls;

/// <summary>色卡，对标 WPF CardColor。</summary>
public class CardColor : ContentControl
{
    public static readonly StyledProperty<Color> ColorProperty =
        AvaloniaProperty.Register<CardColor, Color>(nameof(Color), Colors.Transparent);

    public static readonly DirectProperty<CardColor, IBrush> ColorBrushProperty =
        AvaloniaProperty.RegisterDirect<CardColor, IBrush>(nameof(ColorBrush), o => o.ColorBrush);

    public static readonly StyledProperty<string> TitleProperty =
        AvaloniaProperty.Register<CardColor, string>(nameof(Title), string.Empty);

    public static readonly StyledProperty<string> SubtitleProperty =
        AvaloniaProperty.Register<CardColor, string>(nameof(Subtitle), string.Empty);

    private IBrush _colorBrush = Brushes.Transparent;

    public Color Color
    {
        get => GetValue(ColorProperty);
        set => SetValue(ColorProperty, value);
    }

    public IBrush ColorBrush
    {
        get => _colorBrush;
        private set => SetAndRaise(ColorBrushProperty, ref _colorBrush, value);
    }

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

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ColorProperty)
            ColorBrush = new SolidColorBrush(Color);
    }
}
