using System.Windows;
using System.Windows.Media;

namespace FlyScreen.Ui.Controls;

/// <summary>图片图标元素，对标 WPF-UI ImageIcon。</summary>
public class ImageIcon : IconElement
{
    static ImageIcon()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(ImageIcon),
            new FrameworkPropertyMetadata(typeof(ImageIcon)));
    }

    public static readonly DependencyProperty SourceProperty =
        DependencyProperty.Register(nameof(Source), typeof(ImageSource), typeof(ImageIcon));

    public ImageSource? Source
    {
        get => (ImageSource?)GetValue(SourceProperty);
        set => SetValue(SourceProperty, value);
    }
}
