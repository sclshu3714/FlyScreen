using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;
using FlyScreen.Ui.Icons;

namespace FlyScreen.Ui.Controls;

/// <summary>将 <c>icon.*</c> 码转为 WPF <see cref="Geometry"/>，供 Path.Data 绑定。</summary>
public sealed class IconCodeToGeometryConverter : IValueConverter
{
    public static IconCodeToGeometryConverter Instance { get; } = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not string code || string.IsNullOrWhiteSpace(code))
            return null;
        try
        {
            return Geometry.Parse(IconCatalog.GetPath(code));
        }
        catch
        {
            return null;
        }
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
