using System.Windows;
using FlyScreen.Ui.Contracts;

namespace FlyScreen.Ui.Controls;

/// <summary>带可选图标的下拉项；图标在列表与选中展示中共用。</summary>
public class ComboBoxItem : System.Windows.Controls.ComboBoxItem, IIconControl
{
    static ComboBoxItem()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(ComboBoxItem),
            new FrameworkPropertyMetadata(typeof(ComboBoxItem)));
    }

    public static readonly DependencyProperty IconProperty =
        DependencyProperty.Register(nameof(Icon), typeof(object), typeof(ComboBoxItem),
            new PropertyMetadata(null));

    /// <summary>可选图标；为 null 时不占位。</summary>
    public object? Icon
    {
        get => GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }
}
