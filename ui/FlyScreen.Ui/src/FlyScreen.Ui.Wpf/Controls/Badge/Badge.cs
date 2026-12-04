using System.Windows;
using System.Windows.Controls;
using FlyScreen.Ui.Appearance;

namespace FlyScreen.Ui.Controls;

/// <summary>
/// 状态徽标，对标 WPF-UI Badge。
/// 扩展：<see cref="CornerRadius"/>。
/// </summary>
public class Badge : ContentControl
{
    static Badge()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(Badge),
            new FrameworkPropertyMetadata(typeof(Badge)));
    }

    public static readonly DependencyProperty AppearanceProperty =
        DependencyProperty.Register(nameof(Appearance), typeof(ControlAppearance), typeof(Badge),
            new PropertyMetadata(ControlAppearance.Primary));

    public static readonly DependencyProperty CornerRadiusProperty =
        DependencyProperty.Register(nameof(CornerRadius), typeof(CornerRadius), typeof(Badge),
            new PropertyMetadata(new CornerRadius(10)));

    public ControlAppearance Appearance
    {
        get => (ControlAppearance)GetValue(AppearanceProperty);
        set => SetValue(AppearanceProperty, value);
    }

    public CornerRadius CornerRadius
    {
        get => (CornerRadius)GetValue(CornerRadiusProperty);
        set => SetValue(CornerRadiusProperty, value);
    }
}
