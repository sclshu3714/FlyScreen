namespace FlyScreen.Ui.Maui.Controls;

/// <summary>列表行主题色与悬停：对标 WPF ListViewRowHover / ListViewRowSelected。</summary>
internal static class ListRowChrome
{
    public static readonly BindableProperty IsHoveredProperty =
        BindableProperty.CreateAttached("IsHovered", typeof(bool), typeof(ListRowChrome), false);

    public static bool GetIsHovered(BindableObject target) =>
        (bool)target.GetValue(IsHoveredProperty);

    public static void SetIsHovered(BindableObject target, bool value) =>
        target.SetValue(IsHoveredProperty, value);

    public static Color Background(bool selected, bool hovered, bool selectionActive = true)
    {
        if (selected)
        {
            return selectionActive
                ? ThemeColors.Get("Accent", Colors.DodgerBlue)
                : ThemeColors.Get("ListViewRowSelected",
                    ThemeColors.Get("AccentLight", Color.FromArgb("#660078D4")));
        }

        if (hovered)
        {
            return ThemeColors.Get("ListViewRowHover",
                ThemeColors.Get("ControlFillHover", Color.FromArgb("#0A000000")));
        }

        return ThemeColors.Get("CardBackground", Colors.Transparent);
    }

    public static Color Foreground(bool selected) =>
        selected
            ? ThemeColors.Get("TextOnAccent", Colors.White)
            : ThemeColors.Get("TextPrimary", Colors.Black);

    public static void WireHover(Border row, Action onChanged)
    {
        var pointer = new PointerGestureRecognizer();
        pointer.PointerEntered += (_, _) =>
        {
            SetIsHovered(row, true);
            onChanged();
        };
        pointer.PointerExited += (_, _) =>
        {
            SetIsHovered(row, false);
            onChanged();
        };
        row.GestureRecognizers.Add(pointer);
    }

    public static void ApplyLabels(IEnumerable<Label> labels, bool selected)
    {
        var color = Foreground(selected);
        foreach (var label in labels)
            label.TextColor = color;
    }
}
