#if WINDOWS
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using WinPath = Microsoft.UI.Xaml.Shapes.Path;

namespace FlyScreen.AppMaui.Platforms.Windows;

/// <summary>WinUI Path Data 字符串 → <see cref="Geometry"/>（WinUI 无 WPF 式 Geometry.Parse）。</summary>
internal static class WinUiPathGeometry
{
    private const string PathXaml =
        "<Path xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' Data='{0}'/>";

    public static Geometry? Parse(string? pathData)
    {
        if (string.IsNullOrWhiteSpace(pathData)) return null;
        try
        {
            var xaml = string.Format(PathXaml, Escape(pathData));
            if (XamlReader.Load(xaml) is WinPath path)
                return path.Data;
        }
        catch
        {
            /* ignore */
        }

        return null;
    }

    private static string Escape(string data)
        => data.Replace("'", "&#39;");
}
#endif