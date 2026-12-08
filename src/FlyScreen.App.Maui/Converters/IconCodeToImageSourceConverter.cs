using System.Globalization;
using FlyScreen.Ui.Theme.Maui.Icons;

namespace FlyScreen.AppMaui.Converters;

/// <summary>绑定 <c>icon.*</c> 码 → <see cref="ImageSource"/>（供按钮 ImageSource，避免 Path 叠层挡触控）。</summary>
public sealed class IconCodeToImageSourceConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not string code || string.IsNullOrWhiteSpace(code))
            return null;

        var fill = ResolveFill(parameter);
        var size = 16d;
        if (parameter is string p && p.Contains('|', StringComparison.Ordinal))
        {
            var parts = p.Split('|');
            fill = ResolveFill(parts[0]);
            if (parts.Length > 1 && double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var s) && s > 0)
                size = s;
        }

        return MauiIconImage.Create(code, fill, size);
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();

    private static Color ResolveFill(object? parameter)
    {
        var key = parameter as string;
        if (!string.IsNullOrEmpty(key) && key.Contains('|', StringComparison.Ordinal))
            key = key.Split('|')[0];

        if (!string.IsNullOrEmpty(key)
            && Application.Current?.Resources.TryGetValue(key, out var v) == true
            && v is Color c
            && c.Alpha > 0.05)
            return c;

        if (parameter is Color direct)
            return direct;

        return Colors.White;
    }
}
