using Avalonia.Controls;
using Avalonia.Media;

namespace FlyScreen.Ui.Avalonia;

/// <summary>兼容旧命名空间：转发到 <see cref="Controls.AvaloniaIcon"/>。</summary>
public static class AvaloniaIcon
{
    public static StreamGeometry Parse(string iconCode)
        => Controls.AvaloniaIcon.Parse(iconCode);

    public static global::Avalonia.Controls.Shapes.Path Create(string iconCode, IBrush fill, double size = 16)
        => Controls.AvaloniaIcon.Create(iconCode, fill, size);

    public static void RegisterTo(IResourceDictionary resources)
        => Controls.AvaloniaIcon.RegisterTo(resources);

    public static void RegisterToApplication()
        => Controls.AvaloniaIcon.RegisterToApplication();
}
