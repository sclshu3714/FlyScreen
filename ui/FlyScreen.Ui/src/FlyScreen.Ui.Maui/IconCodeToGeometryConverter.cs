using System.Globalization;
using FlyScreen.Ui.Icons;
using Microsoft.Maui.Controls.Shapes;

namespace FlyScreen.Ui.Maui;

/// <summary>绑定 <c>icon.*</c> 码 → MAUI Path <see cref="Geometry"/>。</summary>
public sealed class IconCodeToGeometryConverter : IValueConverter
{
    private static readonly PathGeometryConverter Converter = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not string code || string.IsNullOrWhiteSpace(code))
            return null;
        try
        {
            return Converter.ConvertFromInvariantString(IconCatalog.GetPath(code)) as Geometry;
        }
        catch
        {
            return null;
        }
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
