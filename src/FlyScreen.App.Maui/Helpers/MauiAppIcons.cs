using FlyScreen.MauiCompat;
using FlyScreen.Ui.Maui;
using Microsoft.Maui.Controls.Shapes;
using ShapePath = Microsoft.Maui.Controls.Shapes.Path;
using UiButton = FlyScreen.Ui.Maui.Controls.Button;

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

    /// <summary>控件库 Button（Border 派生，自带 Icon 槽）的图标设置。</summary>
    public static void SetIconOnly(UiButton button, string iconCode, double iconSize = DefaultButtonIcon)
    {
        button.Icon = MauiIcon.Create(iconCode, ResolveForeground(), iconSize);
        button.ShowContent = false;
    }

    public static void SetIconButton(UiButton button, string iconCode, string? label, double iconSize = DefaultButtonIcon, double spacing = 3)
    {
        button.Icon = MauiIcon.Create(iconCode, ResolveForeground(), iconSize);
        button.Text = label ?? string.Empty;
        button.ShowContent = label is not null;
    }

    public static ShapePath CreateIcon(string iconCode, Color fill, double size = DefaultButtonIcon)
        => MauiIcon.Create(iconCode, fill, size);

    private static Color ResolveForeground()
    {
        if (Application.Current?.Resources.TryGetValue("Text", out var value) == true && value is Color color)
            return color;

        return Colors.Gray;
    }
}