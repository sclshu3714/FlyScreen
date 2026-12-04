using System.Windows;

namespace FlyScreen.Ui.Controls;

/// <summary>HandyControl 式 ListView 行容器（卡片）。</summary>
public class ListViewItem : System.Windows.Controls.ListViewItem
{
    static ListViewItem()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(ListViewItem),
            new FrameworkPropertyMetadata(typeof(ListViewItem)));
    }

    public static readonly DependencyProperty CornerRadiusProperty =
        DependencyProperty.Register(nameof(CornerRadius), typeof(CornerRadius), typeof(ListViewItem),
            new FrameworkPropertyMetadata(new CornerRadius(4)));

    public CornerRadius CornerRadius
    {
        get => (CornerRadius)GetValue(CornerRadiusProperty);
        set => SetValue(CornerRadiusProperty, value);
    }
}
