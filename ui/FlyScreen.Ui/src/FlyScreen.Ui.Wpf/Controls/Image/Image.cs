using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace FlyScreen.Ui.Controls;

/// <summary>主题化图片，对标 WPF-UI Image（圆角裁剪）。</summary>
public class Image : Control
{
    static Image()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(Image),
            new FrameworkPropertyMetadata(typeof(Image)));
    }

    public static readonly DependencyProperty SourceProperty =
        DependencyProperty.Register(nameof(Source), typeof(ImageSource), typeof(Image));

    public static readonly DependencyProperty StretchProperty =
        DependencyProperty.Register(nameof(Stretch), typeof(Stretch), typeof(Image),
            new PropertyMetadata(Stretch.Uniform));

    public static readonly DependencyProperty CornerRadiusProperty =
        DependencyProperty.Register(nameof(CornerRadius), typeof(CornerRadius), typeof(Image),
            new PropertyMetadata(new CornerRadius(0)));

    public ImageSource? Source
    {
        get => (ImageSource?)GetValue(SourceProperty);
        set => SetValue(SourceProperty, value);
    }

    public Stretch Stretch
    {
        get => (Stretch)GetValue(StretchProperty);
        set => SetValue(StretchProperty, value);
    }

    public CornerRadius CornerRadius
    {
        get => (CornerRadius)GetValue(CornerRadiusProperty);
        set => SetValue(CornerRadiusProperty, value);
    }
}
