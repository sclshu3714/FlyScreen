using System.Globalization;
using Avalonia.Controls;
using Avalonia.Data.Converters;
using FlyScreen.Ui.Appearance;
using FlyScreen.Ui.Icons;

namespace FlyScreen.Ui.Avalonia.Controls;

/// <summary>模板内 Icon 转换：<see cref="Symbol"/> → <see cref="SymbolIcon"/>，其余原样返回。</summary>
public sealed class IconConverter : IValueConverter
{
    public static readonly IconConverter Instance = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is Symbol symbol ? new SymbolIcon { Symbol = symbol } : value;

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

internal static class AppearancePseudoClasses
{
    private static readonly (ControlAppearance Appearance, string PseudoClass)[] Map =
    {
        (ControlAppearance.Primary, ":primary"),
        (ControlAppearance.Secondary, ":secondary"),
        (ControlAppearance.Info, ":info"),
        (ControlAppearance.Success, ":success"),
        (ControlAppearance.Caution, ":caution"),
        (ControlAppearance.Danger, ":danger"),
        (ControlAppearance.Light, ":light"),
        (ControlAppearance.Dark, ":dark"),
        (ControlAppearance.Transparent, ":transparent")
    };

    public static void Apply(IPseudoClasses classes, ControlAppearance appearance)
    {
        foreach (var (a, pc) in Map)
            classes.Set(pc, a == appearance);
    }
}
