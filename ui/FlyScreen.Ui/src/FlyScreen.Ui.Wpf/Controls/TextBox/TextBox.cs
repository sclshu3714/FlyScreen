using System.Windows;

namespace FlyScreen.Ui.Controls;

/// <summary>带占位符与可选图标的文本框，对标 WPF-UI TextBox。</summary>
public class TextBox : System.Windows.Controls.TextBox
{
    static TextBox()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(TextBox),
            new FrameworkPropertyMetadata(typeof(TextBox)));
    }

    public static readonly DependencyProperty PlaceholderTextProperty =
        DependencyProperty.Register(nameof(PlaceholderText), typeof(string), typeof(TextBox),
            new PropertyMetadata(string.Empty));

    public static readonly DependencyProperty IconProperty =
        DependencyProperty.Register(nameof(Icon), typeof(object), typeof(TextBox),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public static readonly DependencyProperty IconPlacementProperty =
        DependencyProperty.Register(nameof(IconPlacement), typeof(IconPlacement), typeof(TextBox),
            new FrameworkPropertyMetadata(IconPlacement.Left, FrameworkPropertyMetadataOptions.AffectsArrange));

    public static readonly DependencyProperty CornerRadiusProperty =
        DependencyProperty.Register(nameof(CornerRadius), typeof(CornerRadius), typeof(TextBox),
            new PropertyMetadata(new CornerRadius(6)));

    public string PlaceholderText
    {
        get => (string)GetValue(PlaceholderTextProperty);
        set => SetValue(PlaceholderTextProperty, value);
    }

    public object? Icon
    {
        get => GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }

    /// <summary>图标在左侧或右侧；默认左侧。</summary>
    public IconPlacement IconPlacement
    {
        get => (IconPlacement)GetValue(IconPlacementProperty);
        set => SetValue(IconPlacementProperty, value);
    }

    public CornerRadius CornerRadius
    {
        get => (CornerRadius)GetValue(CornerRadiusProperty);
        set => SetValue(CornerRadiusProperty, value);
    }
}
