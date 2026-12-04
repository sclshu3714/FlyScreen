using System.Windows;
using FlyScreen.Ui.Contracts;

namespace FlyScreen.Ui.Controls;

/// <summary>带图标的菜单项，对标 WPF-UI MenuItem。</summary>
public class MenuItem : System.Windows.Controls.MenuItem, IIconControl
{
    static MenuItem()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(MenuItem),
            new FrameworkPropertyMetadata(typeof(MenuItem)));
    }

    object? IIconControl.Icon
    {
        get => Icon;
        set => Icon = value;
    }
}