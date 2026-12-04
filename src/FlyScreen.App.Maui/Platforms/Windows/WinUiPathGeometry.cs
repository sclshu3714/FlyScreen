#if WINDOWS
using Microsoft.UI.Xaml.Media;

namespace FlyScreen.AppMaui.Platforms.Windows;

/// <summary>转发到控件库。路径解析属于控件库，应用侧只保留原调用点。</summary>
internal static class WinUiPathGeometry
{
    public static Geometry? Parse(string? pathData)
        => FlyScreen.Ui.Maui.WinUiPathGeometry.Parse(pathData);
}
#endif
