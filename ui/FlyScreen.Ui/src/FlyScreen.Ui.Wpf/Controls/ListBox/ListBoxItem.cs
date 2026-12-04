using System.Windows;

namespace FlyScreen.Ui.Controls;

/// <summary>
/// ListBox 项容器。控件结构对标 HandyControl ListBoxItem；色板使用主题资源。
/// </summary>
public class ListBoxItem : System.Windows.Controls.ListBoxItem
{
    static ListBoxItem()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(ListBoxItem),
            new FrameworkPropertyMetadata(typeof(ListBoxItem)));
    }

    public static readonly DependencyProperty CornerRadiusProperty =
        DependencyProperty.Register(nameof(CornerRadius), typeof(CornerRadius), typeof(ListBoxItem),
            new FrameworkPropertyMetadata(new CornerRadius(4)));

    public CornerRadius CornerRadius
    {
        get => (CornerRadius)GetValue(CornerRadiusProperty);
        set => SetValue(CornerRadiusProperty, value);
    }
}
