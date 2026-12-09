#if WINDOWS
using FlyScreen.Ui.Theme.Icons;
using WinPath = Microsoft.UI.Xaml.Shapes.Path;
using WinBrush = Microsoft.UI.Xaml.Media.Brush;
using WinButton = Microsoft.UI.Xaml.Controls.Button;

namespace FlyScreen.AppMaui.Platforms.Windows;

internal static class WinUiThemeIcon
{
    public static WinPath Create(string iconCode, WinBrush fill, double size = 14)
    {
        var path = new WinPath
        {
            Fill = fill,
            Width = size,
            Height = size,
            Stretch = global::Microsoft.UI.Xaml.Media.Stretch.Uniform,
            HorizontalAlignment = Microsoft.UI.Xaml.HorizontalAlignment.Center,
            VerticalAlignment = Microsoft.UI.Xaml.VerticalAlignment.Center
        };
        TrySetData(path, IconCatalog.GetPath(iconCode));
        return path;
    }

    public static WinButton CreateChromeButton(string iconCode, double width, Action click, WinBrush? fill = null)
    {
        fill ??= new global::Microsoft.UI.Xaml.Media.SolidColorBrush(
            global::Windows.UI.Color.FromArgb(255, 0xD1, 0xD5, 0xDB));
        var btn = new WinButton
        {
            Content = Create(iconCode, fill, 14),
            Width = width,
            Height = 32,
            Background = new global::Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent),
            BorderThickness = new global::Microsoft.UI.Xaml.Thickness(0),
            Padding = new global::Microsoft.UI.Xaml.Thickness(0),
            IsTabStop = false,
            AllowFocusOnInteraction = false
        };
        btn.Click += (_, _) => click();
        return btn;
    }

    public static void SetButtonIcon(WinButton button, string iconCode, WinBrush? fill = null)
    {
        fill ??= new global::Microsoft.UI.Xaml.Media.SolidColorBrush(
            global::Windows.UI.Color.FromArgb(255, 0xD1, 0xD5, 0xDB));
        if (button.Content is WinPath path)
        {
            TrySetData(path, IconCatalog.GetPath(iconCode));
            path.Fill = fill;
            return;
        }

        button.Content = Create(iconCode, fill, 14);
    }

    private static void TrySetData(WinPath path, string pathData)
    {
        try
        {
            // 每次 Parse 新 Geometry；勿复用已挂到其他 Path 的实例
            path.Data = WinUiPathGeometry.Parse(pathData);
        }
        catch
        {
            path.Data = null;
        }
    }
}
#endif
