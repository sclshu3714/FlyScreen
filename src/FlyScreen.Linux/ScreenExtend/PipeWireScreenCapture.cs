using System.Diagnostics;
using FlyScreen.Linux.Environment;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace FlyScreen.Linux.ScreenExtend;

/// <summary>
/// Wayland 抓屏后端：优先 <c>grim</c>（wlr-screencopy / 部分门户封装），
/// 再试 <c>ffmpeg -f pipewire</c>。完整 libpipewire 拉流留作后续。
/// </summary>
internal static class PipeWireScreenCapture
{
    public readonly record struct Frame(byte[] Jpeg, int Width, int Height);
    public readonly record struct RawFrame(byte[] Bgra, int Width, int Height, int Stride);

    private static string? _tool; // grim | ffmpeg | none
    private static bool _probed;

    public static bool IsAvailable
    {
        get
        {
            if (!LinuxRuntimeEnvironment.IsLinux) return false;
            if (string.IsNullOrWhiteSpace(LinuxRuntimeEnvironment.WaylandDisplay)
                && !string.Equals(LinuxRuntimeEnvironment.XdgSessionType, "wayland",
                    StringComparison.OrdinalIgnoreCase))
                return false;
            EnsureTool();
            return _tool is "grim" or "ffmpeg";
        }
    }

    public static Frame? Capture(LinuxDisplayRect? region, int jpegQuality, int maxEdge, bool drawCursor)
    {
        _ = drawCursor; // grim/ffmpeg 自带指针策略；无法逐帧叠系统光标时仍推帧
        if (!IsAvailable) return null;
        EnsureTool();

        try
        {
            return _tool switch
            {
                "grim" => CaptureGrim(region, jpegQuality, maxEdge),
                "ffmpeg" => CaptureFfmpegPipewire(region, jpegQuality, maxEdge),
                _ => null
            };
        }
        catch
        {
            return null;
        }
    }

    private static void EnsureTool()
    {
        if (_probed) return;
        _probed = true;
        if (HasCommand("grim")) { _tool = "grim"; return; }
        if (HasCommand("ffmpeg")) { _tool = "ffmpeg"; return; }
        _tool = "none";
    }

    private static bool HasCommand(string name)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo
            {
                FileName = "which",
                Arguments = name,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            });
            if (p == null) return false;
            var output = p.StandardOutput.ReadToEnd();
            p.WaitForExit(2000);
            return p.ExitCode == 0 && !string.IsNullOrWhiteSpace(output);
        }
        catch
        {
            return false;
        }
    }

    private static Frame? CaptureGrim(LinuxDisplayRect? region, int jpegQuality, int maxEdge)
    {
        var q = Math.Clamp(jpegQuality, 1, 100);
        var args = $"-t jpeg -q {q} -";
        if (region is { Width: > 0, Height: > 0 } r)
            args = $"-g \"{r.X},{r.Y} {r.Width}x{r.Height}\" " + args;

        var jpeg = RunCapture("grim", args, 4000);
        return jpeg == null ? null : DecodeSize(jpeg, maxEdge);
    }

    private static Frame? CaptureFfmpegPipewire(LinuxDisplayRect? region, int jpegQuality, int maxEdge)
    {
        // 默认桌面节点；需用户曾授权屏幕共享。失败时上层回落 X11（若有）。
        _ = region;
        var q = Math.Clamp(jpegQuality, 2, 31); // ffmpeg mjpeg qscale 逆序：2 最好
        var qscale = Math.Clamp(31 - (jpegQuality * 29 / 100), 2, 31);
        var args =
            $"-hide_banner -loglevel error -f pipewire -i 0 -frames:v 1 -q:v {qscale} -f image2pipe -vcodec mjpeg -";
        var jpeg = RunCapture("ffmpeg", args, 5000);
        return jpeg == null ? null : DecodeSize(jpeg, maxEdge);
    }

    private static byte[]? RunCapture(string fileName, string arguments, int timeoutMs)
    {
        using var p = new Process();
        p.StartInfo = new ProcessStartInfo
        {
            FileName = fileName,
            Arguments = arguments,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        p.Start();
        using var ms = new MemoryStream();
        p.StandardOutput.BaseStream.CopyTo(ms);
        if (!p.WaitForExit(timeoutMs))
        {
            try { p.Kill(entireProcessTree: true); } catch { /* ignore */ }
            return null;
        }

        if (p.ExitCode != 0 || ms.Length < 32) return null;
        return ms.ToArray();
    }

    private static Frame? DecodeSize(byte[] jpeg, int maxEdge)
    {
        try
        {
            using var image = Image.Load(jpeg);
            var w = image.Width;
            var h = image.Height;
            if (w <= 0 || h <= 0) return null;
            if (maxEdge > 0 && Math.Max(w, h) > maxEdge)
            {
                var (ow, oh) = LinuxJpeg.Fit(w, h, maxEdge);
                image.Mutate(c => c.Resize(ow, oh));
                using var ms = new MemoryStream();
                image.Save(ms, new JpegEncoder { Quality = 85 });
                return new Frame(ms.ToArray(), ow, oh);
            }

            return new Frame(jpeg, w, h);
        }
        catch
        {
            return null;
        }
    }

    public static RawFrame? CaptureBgra(LinuxDisplayRect? region, int maxEdge, bool drawCursor)
    {
        _ = drawCursor;
        if (!IsAvailable) return null;
        EnsureTool();
        try
        {
            // grim PNG → BGRA，避免 JPEG 再解一趟损失
            byte[]? pngOrJpeg = null;
            if (_tool == "grim")
            {
                var args = "-t png -";
                if (region is { Width: > 0, Height: > 0 } r)
                    args = $"-g \"{r.X},{r.Y} {r.Width}x{r.Height}\" " + args;
                pngOrJpeg = RunCapture("grim", args, 4000);
            }
            else if (_tool == "ffmpeg")
            {
                pngOrJpeg = RunCapture("ffmpeg",
                    "-hide_banner -loglevel error -f pipewire -i 0 -frames:v 1 -f image2pipe -vcodec png -",
                    5000);
            }

            if (pngOrJpeg == null || pngOrJpeg.Length < 32) return null;
            using var image = Image.Load<Bgra32>(pngOrJpeg);
            var (ow, oh) = LinuxJpeg.Fit(image.Width, image.Height, maxEdge);
            ow &= ~1;
            oh &= ~1;
            if (ow < 2 || oh < 2) return null;
            if (ow != image.Width || oh != image.Height)
                image.Mutate(c => c.Resize(ow, oh));
            var dst = new byte[ow * oh * 4];
            image.CopyPixelDataTo(dst);
            return new RawFrame(dst, ow, oh, ow * 4);
        }
        catch
        {
            return null;
        }
    }
}
