using System.Globalization;
using System.Windows.Data;

namespace FlyScreen.Ui.Theme.Wpf.Icons;

/// <summary>将 <c>icon.*</c> 码转换为 WPF <see cref="System.Windows.Media.Geometry"/>。</summary>
public sealed class IconCodeToGeometryConverter : IValueConverter
{
    public static IconCodeToGeometryConverter Instance { get; } = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not string code || string.IsNullOrWhiteSpace(code))
            return null;
        try
        {
            return WpfIcon.GeometryOf(code);
        }
        catch
        {
            return null;
        }
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}