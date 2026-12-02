using FlyScreen.Ui.Theme.Maui.Icons;
using Microsoft.Maui.Controls.Shapes;
using ShapePath = Microsoft.Maui.Controls.Shapes.Path;

namespace FlyScreen.AppMaui.Helpers;

/// <summary>主应用 Maui 按钮：Theme Path 图标 + 可选文案。</summary>
public static class MauiAppIcons
{
    public static void SetIconOnly(Button button, string iconCode, double iconSize = 18)
        => SetIconButton(button, iconCode, null, iconSize);

    public static void SetIconButton(Button button, string iconCode, string? label, double iconSize = 16, double spacing = 6)
    {
        var fill = button.TextColor;
        button.Text = string.Empty;
        var row = new HorizontalStackLayout
        {
            Spacing = spacing,
            VerticalOptions = LayoutOptions.Center,
            HorizontalOptions = LayoutOptions.Center
        };
        row.Children.Add(MauiIcon.Create(iconCode, fill, iconSize));
        if (!string.IsNullOrEmpty(label))
        {
            row.Children.Add(new Label
            {
                Text = label,
                TextColor = fill,
                FontSize = button.FontSize,
                VerticalOptions = LayoutOptions.Center,
                VerticalTextAlignment = TextAlignment.Center
            });
        }

        button.SetValue(ContentView.ContentProperty, row);
    }

    public static ShapePath CreateIcon(string iconCode, Color fill, double size = 16)
        => MauiIcon.Create(iconCode, fill, size);
}