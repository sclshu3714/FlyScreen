using Avalonia;

namespace FlyScreen.Ui.Avalonia.Controls;

/// <summary>ListView 多列定义（Avalonia 侧简化 GridView 列）。</summary>
public class GridViewColumn : AvaloniaObject
{
    public static readonly StyledProperty<string?> HeaderProperty =
        AvaloniaProperty.Register<GridViewColumn, string?>(nameof(Header));

    public static readonly StyledProperty<double> WidthProperty =
        AvaloniaProperty.Register<GridViewColumn, double>(nameof(Width), 120);

    public static readonly StyledProperty<string?> DisplayMemberProperty =
        AvaloniaProperty.Register<GridViewColumn, string?>(nameof(DisplayMember));

    public string? Header
    {
        get => GetValue(HeaderProperty);
        set => SetValue(HeaderProperty, value);
    }

    public double Width
    {
        get => GetValue(WidthProperty);
        set => SetValue(WidthProperty, value);
    }

    /// <summary>绑定路径：数据项属性名。</summary>
    public string? DisplayMember
    {
        get => GetValue(DisplayMemberProperty);
        set => SetValue(DisplayMemberProperty, value);
    }
}
