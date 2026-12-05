using System.Globalization;

namespace FlyScreen.Ui.Theme;

/// <summary>图标相对文字的位置。各端按钮模板共用。</summary>
public enum ButtonIconPosition
{
    Left,
    Right,
    Top,
    Bottom
}

/// <summary>
/// 文字显示。Auto：有文字且未压缩时显示文字，压缩后只留正方形图标。
/// Always：始终显示文字。Never：只显示图标。
/// </summary>
public enum ButtonTextMode
{
    Auto,
    Always,
    Never
}

/// <summary>解析 <c>Left,4</c> 这种按钮内容排列。</summary>
public static class ButtonContentLayout
{
    public static (ButtonIconPosition Position, double Spacing) Parse(string? value)
    {
        var position = ButtonIconPosition.Left;
        var spacing = ThemeMetrics.SpaceXs;
        if (string.IsNullOrWhiteSpace(value))
            return (position, spacing);

        var parts = value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length > 0 && Enum.TryParse<ButtonIconPosition>(parts[0], true, out var parsed))
            position = parsed;
        if (parts.Length > 1 &&
            double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var spacingValue))
            spacing = spacingValue;
        return (position, spacing);
    }
}
