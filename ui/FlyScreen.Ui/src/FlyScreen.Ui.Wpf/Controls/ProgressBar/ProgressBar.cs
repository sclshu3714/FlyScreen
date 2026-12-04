using System.Windows;
using System.Windows.Controls;

namespace FlyScreen.Ui.Controls;

/// <summary>主题化进度条，对标 WPF-UI ProgressBar。</summary>
public class ProgressBar : System.Windows.Controls.ProgressBar
{
    static ProgressBar()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(ProgressBar),
            new FrameworkPropertyMetadata(typeof(ProgressBar)));
    }

    public static readonly DependencyProperty CornerRadiusProperty =
        DependencyProperty.Register(nameof(CornerRadius), typeof(CornerRadius), typeof(ProgressBar),
            new PropertyMetadata(new CornerRadius(3)));

    public CornerRadius CornerRadius
    {
        get => (CornerRadius)GetValue(CornerRadiusProperty);
        set => SetValue(CornerRadiusProperty, value);
    }
}