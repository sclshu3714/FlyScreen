using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace FlyScreen.Ui.Avalonia.Controls;

/// <summary>列表行主题色与悬停：对标 WPF ListViewRowHover / ListViewRowSelected。</summary>
internal static class ListRowChrome
{
    public static readonly AttachedProperty<bool> IsHoveredProperty =
        AvaloniaProperty.RegisterAttached<Border, bool>("IsHovered", typeof(ListRowChrome));

    public static bool GetIsHovered(Border target) => target.GetValue(IsHoveredProperty);

    public static void SetIsHovered(Border target, bool value) => target.SetValue(IsHoveredProperty, value);

    public static IBrush Background(Control host, bool hovered, bool selected = false)
    {
        if (selected)
            return Brush(host, "AccentBrush") ?? Brushes.DodgerBlue;
        if (hovered)
            return Brush(host, "ListViewRowHoverBrush")
                   ?? Brush(host, "ControlFillHoverBrush")
                   ?? Brushes.Transparent;
        return Brush(host, "CardBackgroundBrush") ?? Brushes.Transparent;
    }

    public static IBrush Foreground(Control host, bool selected) =>
        selected
            ? Brush(host, "TextOnAccentBrush") ?? Brushes.White
            : Brush(host, "TextPrimaryBrush") ?? Brushes.Black;

    public static IBrush? GridLine(Control host) =>
        Brush(host, "ListViewGridLineBrush") ?? Brush(host, "StrokeSecondaryBrush");

    public static void WireHover(Border row, Action onChanged)
    {
        row.PointerEntered += (_, _) =>
        {
            SetIsHovered(row, true);
            onChanged();
        };
        row.PointerExited += (_, _) =>
        {
            SetIsHovered(row, false);
            onChanged();
        };
    }

    public static void ApplyLabels(IEnumerable<TextBlock> labels, Control host, bool selected)
    {
        var color = Foreground(host, selected);
        foreach (var label in labels)
            label.Foreground = color;
    }

    private static IBrush? Brush(Control host, string key)
    {
        var variant = host.ActualThemeVariant;
        if (global::Avalonia.Application.Current?.TryGetResource(key, variant, out var v) == true
            && v is IBrush b)
            return b;
        return null;
    }
}
