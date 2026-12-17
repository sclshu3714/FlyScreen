using FlyScreen.Ui.Maui;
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
    /// <remarks>
    /// 用位图 ImageSource 而不是 MAUI Path：Path 只有 Fill，16dp 下细线/小面积几何（Minus、Close）
    /// 在 Android 抗锯齿里会被抹成空白方块。MauiIconImage 走 Skia 渲染并补 1.25px 描边。
    /// </remarks>
    public static void SetIconOnly(UiButton button, string iconCode, double iconSize = DefaultButtonIcon)
    {
        button.Icon = CreateIconSource(iconCode, iconSize);
        button.ShowContent = false;
    }

    public static void SetIconButton(UiButton button, string iconCode, string? label, double iconSize = DefaultButtonIcon, double spacing = 3)
    {
        button.Icon = CreateIconSource(iconCode, iconSize);
        button.Text = label ?? string.Empty;
        button.ShowContent = label is not null;
    }

    private static ImageSource CreateIconSource(string iconCode, double iconSize)
    {
        var fill = ResolveForeground();
        if (fill.Alpha < 0.05)
            fill = Colors.Gray;
        return MauiIconImage.Create(iconCode, fill, iconSize);
    }

    public static ShapePath CreateIcon(string iconCode, Color fill, double size = DefaultButtonIcon)
        => MauiIcon.Create(iconCode, fill, size);

    /// <summary>
    /// 直接产出主题着色的图标位图（供 XAML 模板绑定用，避免模板里再声明转换器/资源字典）。
    /// </summary>
    public static ImageSource CreateThemedIcon(string iconCode, string? colorKey = null, double size = DefaultButtonIcon)
    {
        var fill = colorKey is not null
            && Application.Current?.Resources.TryGetValue(colorKey, out var value) == true
            && value is Color color
            && color.Alpha > 0.05
                ? color
                : ResolveForeground();

        if (fill.Alpha < 0.05)
            fill = Colors.Gray;

        return MauiIconImage.Create(iconCode, fill, size);
    }

    private static Color ResolveForeground()
    {
        if (Application.Current?.Resources.TryGetValue("Text", out var value) == true && value is Color color)
            return color;

        return Colors.Gray;
    }
}