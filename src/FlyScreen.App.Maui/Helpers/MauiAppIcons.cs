using FlyScreen.Ui.Theme.Maui.Icons;
using Microsoft.Maui.Controls.Shapes;
using ShapePath = Microsoft.Maui.Controls.Shapes.Path;

namespace FlyScreen.AppMaui.Helpers;

/// <summary>主应用 Maui 按钮：Theme Path 图标 + 可选文案。</summary>
public static class MauiAppIcons
{
    /// <summary>与 13px 字 / 34 高按钮匹配。</summary>
    public const double DefaultButtonIcon = 16;

    public static void SetIconOnly(Button button, string iconCode, double iconSize = DefaultButtonIcon)
        => SetIconButton(button, iconCode, null, iconSize);

    public static void SetIconButton(Button button, string iconCode, string? label, double iconSize = DefaultButtonIcon, double spacing = 3)
    {
        var fill = MauiIconImage.NormalizeFill(button, button.TextColor);
        MauiIconImage.ApplyToButton(button, iconCode, fill, iconSize, label, spacing);
    }

    public static ShapePath CreateIcon(string iconCode, Color fill, double size = DefaultButtonIcon)
        => MauiIcon.Create(iconCode, fill, size);
}
