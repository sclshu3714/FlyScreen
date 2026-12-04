namespace FlyScreen.Ui.Maui.Controls;

/// <summary>ListView 多列定义（MAUI 侧简化 GridView 列）。</summary>
public sealed class GridViewColumn
{
    public string? Header { get; set; }
    public double Width { get; set; } = 120;
    public string? DisplayMember { get; set; }
}
