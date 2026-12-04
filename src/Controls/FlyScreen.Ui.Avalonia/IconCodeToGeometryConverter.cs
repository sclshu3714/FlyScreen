using System.Globalization;
using Avalonia.Data.Converters;

namespace FlyScreen.Ui.Avalonia;

/// <summary>将 Theme <c>icon.*</c> 码转为 <see cref="Avalonia.Media.StreamGeometry"/>，供 Path.Data 绑定。</summary>
public sealed class IconCodeToGeometryConverter : IValueConverter
{
    public static readonly IconCodeToGeometryConverter Instance = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not string code || string.IsNullOrWhiteSpace(code))
            return null;
        try
        {
            return AvaloniaIcon.Parse(code);
        }
        catch
        {
            return null;
        }
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}