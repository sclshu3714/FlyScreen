using System.Globalization;
using FlyScreen.Ui.Theme.Maui.Icons;

namespace FlyScreen.AppMaui.Converters;

/// <summary>绑定 <c>icon.*</c> 码 → MAUI Path <see cref="Geometry"/>。</summary>
public sealed class IconCodeToGeometryConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is string code && !string.IsNullOrEmpty(code) ? MauiIcon.Parse(code) : null;

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}