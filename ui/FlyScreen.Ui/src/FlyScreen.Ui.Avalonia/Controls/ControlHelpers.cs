using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.VisualTree;
using FlyScreen.Ui.Appearance;
using FlyScreen.Ui.Icons;

namespace FlyScreen.Ui.Avalonia.Controls;

/// <summary>代码刷主题：挂到可视树期间跟随 <see cref="ThemeService.Changed"/>。</summary>
internal static class FlyTheme
{
    public static void Track(Control control, Action apply)
    {
        void OnChanged(object? _, Appearance.ApplicationTheme __) => apply();

        control.AttachedToVisualTree += (_, _) =>
        {
            ThemeService.Changed -= OnChanged;
            ThemeService.Changed += OnChanged;
            apply();
        };
        control.DetachedFromVisualTree += (_, _) => ThemeService.Changed -= OnChanged;

        if (control.IsAttachedToVisualTree())
        {
            ThemeService.Changed -= OnChanged;
            ThemeService.Changed += OnChanged;
            apply();
        }
    }
}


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
