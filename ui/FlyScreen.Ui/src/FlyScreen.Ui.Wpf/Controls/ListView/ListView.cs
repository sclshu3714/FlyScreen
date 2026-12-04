using System.Windows;

namespace FlyScreen.Ui.Controls;

/// <summary>
/// 列表视图。严格 HandyControl ListView：卡片行 + GridView 表头；色板走 FlyScreen 主题。
/// </summary>
public class ListView : System.Windows.Controls.ListView
{
    static ListView()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(ListView),
            new FrameworkPropertyMetadata(typeof(ListView)));
    }

    public static readonly DependencyProperty CornerRadiusProperty =
        DependencyProperty.Register(nameof(CornerRadius), typeof(CornerRadius), typeof(ListView),
            new FrameworkPropertyMetadata(new CornerRadius(4)));

    public CornerRadius CornerRadius
    {
        get => (CornerRadius)GetValue(CornerRadiusProperty);
        set => SetValue(CornerRadiusProperty, value);
    }

    protected override DependencyObject GetContainerForItemOverride() => new ListViewItem();

    protected override bool IsItemItsOwnContainerOverride(object item) => item is ListViewItem;
}
