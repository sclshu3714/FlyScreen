using System.Windows;

namespace FlyScreen.Ui.Controls;

/// <summary>字体图标，对标 WPF-UI FontIcon。</summary>
public class FontIcon : IconElement
{
    static FontIcon()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(FontIcon),
            new FrameworkPropertyMetadata(typeof(FontIcon)));
        FontFamilyProperty.OverrideMetadata(typeof(FontIcon),
            new FrameworkPropertyMetadata(new System.Windows.Media.FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets")));
    }

    public static readonly DependencyProperty GlyphProperty =
        DependencyProperty.Register(nameof(Glyph), typeof(string), typeof(FontIcon),
            new PropertyMetadata(string.Empty));

    public string Glyph
    {
        get => (string)GetValue(GlyphProperty);
        set => SetValue(GlyphProperty, value);
    }
}
