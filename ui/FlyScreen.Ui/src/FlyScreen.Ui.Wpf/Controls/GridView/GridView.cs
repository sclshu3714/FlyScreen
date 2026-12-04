using System.Windows;

namespace FlyScreen.Ui.Controls;

/// <summary>
/// 增强 GridView：主题列头 + 左右固定列计数（与 ListView 同步）。
/// </summary>
public class GridView : System.Windows.Controls.GridView
{
    static GridView()
    {
        var dict = new ResourceDictionary
        {
            Source = new Uri(
                "pack://application:,,,/FlyScreen.Ui.Wpf;component/Controls/GridView/GridView.xaml",
                UriKind.Absolute)
        };

        if (dict["FlyGridViewColumnHeaderStyle"] is Style defaultStyle)
        {
            ColumnHeaderContainerStyleProperty.OverrideMetadata(
                typeof(GridView),
                new FrameworkPropertyMetadata(defaultStyle));
        }
    }

    public static readonly DependencyProperty LeftFrozenColumnCountProperty =
        DependencyProperty.Register(nameof(LeftFrozenColumnCount), typeof(int), typeof(GridView),
            new FrameworkPropertyMetadata(0));

    public static readonly DependencyProperty RightFrozenColumnCountProperty =
        DependencyProperty.Register(nameof(RightFrozenColumnCount), typeof(int), typeof(GridView),
            new FrameworkPropertyMetadata(0));

    public int LeftFrozenColumnCount
    {
        get => (int)GetValue(LeftFrozenColumnCountProperty);
        set => SetValue(LeftFrozenColumnCountProperty, value);
    }

    public int RightFrozenColumnCount
    {
        get => (int)GetValue(RightFrozenColumnCountProperty);
        set => SetValue(RightFrozenColumnCountProperty, value);
    }
}
