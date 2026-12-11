using System.Windows.Media;
using System.Windows.Shapes;
using FlyScreen.Ui.Icons;
using Brush = System.Windows.Media.Brush;

namespace FlyScreen;

/// <summary>
/// 图标码 → WPF <see cref="Path"/> 的构建工具（控件库 FlyScreen.Ui.Icons 提供图标码与路径数据，
/// 控件库未提供 WPF Path 工厂，故在业务侧保留这一层薄封装）。
/// </summary>
public static class WpfIcon
{
    public static Geometry GeometryOf(string iconCode)
        => Geometry.Parse(IconCatalog.GetPath(iconCode));

    public static Path Create(string iconCode, Brush fill, double size = 16)
        => new()
        {
            Data = GeometryOf(iconCode),
            Fill = fill,
            Stretch = Stretch.Uniform,
            Width = size,
            Height = size
        };
}