using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace FlyScreen.Ui.Controls;

/// <summary>色卡，对标 WPF-UI CardColor。</summary>
public class CardColor : ContentControl
{
    static CardColor()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(CardColor),
            new FrameworkPropertyMetadata(typeof(CardColor)));
    }

    public static readonly DependencyProperty ColorProperty =
        DependencyProperty.Register(nameof(Color), typeof(Color), typeof(CardColor),
            new PropertyMetadata(Colors.Transparent, OnColorChanged));

    public static readonly DependencyProperty ColorBrushProperty =
        DependencyProperty.Register(nameof(ColorBrush), typeof(Brush), typeof(CardColor),
            new PropertyMetadata(Brushes.Transparent));

    public static readonly DependencyProperty TitleProperty =
        DependencyProperty.Register(nameof(Title), typeof(string), typeof(CardColor),
            new PropertyMetadata(string.Empty));

    public static readonly DependencyProperty SubtitleProperty =
        DependencyProperty.Register(nameof(Subtitle), typeof(string), typeof(CardColor),
            new PropertyMetadata(string.Empty));

    public static readonly DependencyProperty CornerRadiusProperty =
        DependencyProperty.Register(nameof(CornerRadius), typeof(CornerRadius), typeof(CardColor),
            new PropertyMetadata(new CornerRadius(8)));

    public Color Color
    {
        get => (Color)GetValue(ColorProperty);
        set => SetValue(ColorProperty, value);
    }

    public Brush ColorBrush
    {
        get => (Brush)GetValue(ColorBrushProperty);
        private set => SetValue(ColorBrushProperty, value);
    }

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

    private static void OnColorChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is CardColor card)
            card.ColorBrush = new SolidColorBrush((Color)e.NewValue!);
    }
}
