using System.Globalization;
using Avalonia;
using Avalonia.Data.Converters;
using Avalonia.Media;
using FlyScreen.Models;

namespace FlyScreen.DesktopUi.Converters;

/// <summary>布局卡片状态 → 前景色：本机/双向=绿，单向=蓝，未连接=灰。</summary>
public sealed class SlotStatusBrushConverter : IValueConverter
{
    public static readonly SlotStatusBrushConverter Instance = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var key = value is MachineSlot slot
            ? slot.IsLinkActive ? "Success" : slot.IsLinkOneWay ? "Blue" : "Muted"
            : "Muted";
        if (Application.Current is { } app
            && app.Resources.TryGetResource(key, null, out var res)
            && res is IBrush brush)
            return brush;
        return new SolidColorBrush(Color.Parse(key switch
        {
            "Success" => "#22C55E",
            "Blue" => "#3B82F6",
            _ => "#94A3B8"
        }));
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
