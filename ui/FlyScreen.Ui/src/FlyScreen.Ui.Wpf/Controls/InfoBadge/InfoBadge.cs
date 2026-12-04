using System.Windows;
using System.Windows.Controls;

namespace FlyScreen.Ui.Controls;

public enum InfoBadgeSeverity
{
    Attention,
    Informational,
    Success,
    Caution,
    Critical
}

/// <summary>信息徽标，对标 WPF-UI InfoBadge。</summary>
public class InfoBadge : Control
{
    static InfoBadge()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(InfoBadge),
            new FrameworkPropertyMetadata(typeof(InfoBadge)));
    }

    public static readonly DependencyProperty ValueProperty =
        DependencyProperty.Register(nameof(Value), typeof(string), typeof(InfoBadge),
            new PropertyMetadata(string.Empty));

    public static readonly DependencyProperty SeverityProperty =
        DependencyProperty.Register(nameof(Severity), typeof(InfoBadgeSeverity), typeof(InfoBadge),
            new PropertyMetadata(InfoBadgeSeverity.Informational));

    public static readonly DependencyProperty IconProperty =
        DependencyProperty.Register(nameof(Icon), typeof(object), typeof(InfoBadge));

    public static readonly DependencyProperty CornerRadiusProperty =
        DependencyProperty.Register(nameof(CornerRadius), typeof(CornerRadius), typeof(InfoBadge),
            new PropertyMetadata(new CornerRadius(8)));

    public string Value
    {
        get => (string)GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    public InfoBadgeSeverity Severity
    {
        get => (InfoBadgeSeverity)GetValue(SeverityProperty);
        set => SetValue(SeverityProperty, value);
    }

    public object? Icon
    {
        get => GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }

    public CornerRadius CornerRadius
    {
        get => (CornerRadius)GetValue(CornerRadiusProperty);
        set => SetValue(CornerRadiusProperty, value);
    }
}
