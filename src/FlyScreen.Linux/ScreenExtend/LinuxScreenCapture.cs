using FlyScreen.Linux.Environment;

namespace FlyScreen.Linux.ScreenExtend;

/// <summary>
/// Linux 投影采集门面：X11 → <see cref="X11ScreenCapture"/>；
/// Wayland → <see cref="PipeWireScreenCapture"/>（grim/ffmpeg）；有 DISPLAY 时 Wayland 也可回落 X11。
/// </summary>
public static class LinuxScreenCapture
{
    public readonly record struct Frame(byte[] Jpeg, int Width, int Height, string Backend);
    public readonly record struct RawFrame(byte[] Bgra, int Width, int Height, int Stride, string Backend);

    public static bool CanCapture
        => X11ScreenCapture.IsAvailable || PipeWireScreenCapture.IsAvailable;

    public static string DescribeBackend()
    {
        if (X11ScreenCapture.IsAvailable && PipeWireScreenCapture.IsAvailable)
            return "X11 + PipeWire/grim";
        if (X11ScreenCapture.IsAvailable) return "X11";
        if (PipeWireScreenCapture.IsAvailable) return "PipeWire/grim";
        return "unavailable";
    }

    public static IReadOnlyList<LinuxDisplayRect> ListMonitors()
    {
        if (X11ScreenCapture.IsAvailable)
        {
            var list = X11ScreenCapture.ListMonitors();
            if (list.Count > 0) return list;
        }

        // Wayland 无 Xinerama：先给一个虚拟全屏矩形，具体裁切交给 grim -g
        if (PipeWireScreenCapture.IsAvailable)
            return [new LinuxDisplayRect(0, 0, 1920, 1080, true, "Wayland-0")];

        return [];
    }

    public static LinuxDisplayRect? FindPrimary()
    {
        var all = ListMonitors();
        if (all.Count == 0) return null;
        foreach (var m in all)
        {
            if (m.IsPrimary) return m;
        }

        return all[0];
    }

    public static LinuxDisplayRect? FindSecondary()
    {
        var all = ListMonitors();
        foreach (var m in all)
        {
            if (!m.IsPrimary) return m;
        }

        return null;
    }

    public static Frame? Capture(LinuxDisplayRect monitor, int jpegQuality, int maxEdge, bool drawCursor)
    {
        if (!LinuxRuntimeEnvironment.IsLinux) return null;

        // Wayland 会话：优先 PipeWire/grim（能采到真实桌面）；XGetImage 在纯 Wayland 上常只能看到 XWayland 窗
        var preferPipeWire = !string.IsNullOrWhiteSpace(LinuxRuntimeEnvironment.WaylandDisplay)
            || string.Equals(LinuxRuntimeEnvironment.XdgSessionType, "wayland",
                StringComparison.OrdinalIgnoreCase);

        if (preferPipeWire && PipeWireScreenCapture.IsAvailable)
        {
            var pw = PipeWireScreenCapture.Capture(monitor, jpegQuality, maxEdge, drawCursor);
            if (pw is { Jpeg.Length: > 0 })
                return new Frame(pw.Value.Jpeg, pw.Value.Width, pw.Value.Height, "pipewire");
        }

        if (X11ScreenCapture.IsAvailable)
        {
            var x11 = X11ScreenCapture.Capture(monitor, jpegQuality, maxEdge, drawCursor);
            if (x11 is { Jpeg.Length: > 0 })
                return new Frame(x11.Value.Jpeg, x11.Value.Width, x11.Value.Height, "x11");
        }

        if (!preferPipeWire && PipeWireScreenCapture.IsAvailable)
        {
            var pw = PipeWireScreenCapture.Capture(monitor, jpegQuality, maxEdge, drawCursor);
            if (pw is { Jpeg.Length: > 0 })
                return new Frame(pw.Value.Jpeg, pw.Value.Width, pw.Value.Height, "pipewire");
        }

        return null;
    }

    public static RawFrame? CaptureBgra(LinuxDisplayRect monitor, int maxEdge, bool drawCursor)
    {
        if (!LinuxRuntimeEnvironment.IsLinux) return null;

        var preferPipeWire = !string.IsNullOrWhiteSpace(LinuxRuntimeEnvironment.WaylandDisplay)
            || string.Equals(LinuxRuntimeEnvironment.XdgSessionType, "wayland",
                StringComparison.OrdinalIgnoreCase);

        if (preferPipeWire && PipeWireScreenCapture.IsAvailable)
        {
            var pw = PipeWireScreenCapture.CaptureBgra(monitor, maxEdge, drawCursor);
            if (pw != null)
                return new RawFrame(pw.Value.Bgra, pw.Value.Width, pw.Value.Height, pw.Value.Stride, "pipewire");
        }

        if (X11ScreenCapture.IsAvailable)
        {
            var x11 = X11ScreenCapture.CaptureBgra(monitor, maxEdge, drawCursor);
            if (x11 != null)
                return new RawFrame(x11.Value.Bgra, x11.Value.Width, x11.Value.Height, x11.Value.Stride, "x11");
        }

        if (!preferPipeWire && PipeWireScreenCapture.IsAvailable)
        {
            var pw = PipeWireScreenCapture.CaptureBgra(monitor, maxEdge, drawCursor);
            if (pw != null)
                return new RawFrame(pw.Value.Bgra, pw.Value.Width, pw.Value.Height, pw.Value.Stride, "pipewire");
        }

        return null;
    }
}
