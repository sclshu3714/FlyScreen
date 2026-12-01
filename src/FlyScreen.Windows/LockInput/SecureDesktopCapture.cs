using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using FlyScreen.Native;

namespace FlyScreen.LockInput;

/// <summary>
/// 在当前输入桌面（含 Winlogon/UAC）上 GDI 抓屏。
/// 须由 SYSTEM 会话助手线程调用（先 SetThreadDesktop）。
/// BitBlt 在输入桌面锁内完成；JPEG 编码在锁外，避免堵住键鼠注入。
/// </summary>
public static class SecureDesktopCapture
{
    public readonly record struct Frame(byte[] Jpeg, int Width, int Height);

    private readonly record struct RawFrame(byte[] Bgra, int Width, int Height, int Stride);

    /// <summary>抓取当前输入桌面的指定矩形；宽高无效时抓主屏全屏。</summary>
    public static Frame? CaptureJpeg(
        int left, int top, int width, int height,
        long jpegQuality = 85L, int maxEdge = 0, bool drawCursor = true)
    {
        var raw = SecureDesktopInjector.RunOnInputDesktop(() =>
            CaptureBgra(left, top, width, height, drawCursor));
        if (raw == null)
            return null;

        var frame = raw.Value;
        var scale = 1.0;
        if (maxEdge > 0)
        {
            var longEdge = Math.Max(frame.Width, frame.Height);
            if (longEdge > maxEdge)
                scale = maxEdge / (double)longEdge;
        }

        var outW = Math.Max(1, (int)(frame.Width * scale));
        var outH = Math.Max(1, (int)(frame.Height * scale));

        try
        {
            using var full = new Bitmap(frame.Width, frame.Height, PixelFormat.Format32bppArgb);
            var data = full.LockBits(
                new Rectangle(0, 0, frame.Width, frame.Height),
                ImageLockMode.WriteOnly,
                PixelFormat.Format32bppArgb);
            try
            {
                // GDI BitBlt 得到 BGRA；Format32bppArgb 内存布局同为 B,G,R,A
                if (frame.Stride == data.Stride)
                {
                    Marshal.Copy(frame.Bgra, 0, data.Scan0, frame.Stride * frame.Height);
                }
                else
                {
                    for (var y = 0; y < frame.Height; y++)
                    {
                        Marshal.Copy(
                            frame.Bgra,
                            y * frame.Stride,
                            data.Scan0 + y * data.Stride,
                            Math.Min(frame.Stride, data.Stride));
                    }
                }
            }
            finally
            {
                full.UnlockBits(data);
            }

            using var ms = new MemoryStream();
            if (outW == frame.Width && outH == frame.Height)
            {
                SaveJpeg(full, ms, jpegQuality);
            }
            else
            {
                using var scaled = new Bitmap(outW, outH);
                using (var g = Graphics.FromImage(scaled))
                {
                    g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.Bilinear;
                    g.DrawImage(full, 0, 0, outW, outH);
                }

                SaveJpeg(scaled, ms, jpegQuality);
            }

            return new Frame(ms.ToArray(), outW, outH);
        }
        catch
        {
            return null;
        }
    }

    public static string? GetInputDesktopName()
        => SecureDesktopInjector.RunOnInputDesktop(SecureDesktopInjector.QueryCurrentDesktopName);

    private static RawFrame? CaptureBgra(int left, int top, int width, int height, bool drawCursor)
    {
        if (width <= 0 || height <= 0)
        {
            left = 0;
            top = 0;
            width = NativeMethods.GetSystemMetrics(NativeMethods.SM_CXSCREEN);
            height = NativeMethods.GetSystemMetrics(NativeMethods.SM_CYSCREEN);
        }

        if (width <= 0 || height <= 0)
            return null;

        var screenDc = NativeMethods.GetDC(IntPtr.Zero);
        if (screenDc == IntPtr.Zero) return null;
        var memDc = NativeMethods.CreateCompatibleDC(screenDc);
        var bmp = NativeMethods.CreateCompatibleBitmap(screenDc, width, height);
        var old = NativeMethods.SelectObject(memDc, bmp);
        try
        {
            if (!NativeMethods.BitBlt(memDc, 0, 0, width, height, screenDc, left, top, NativeMethods.SRCCOPY))
                return null;

            if (drawCursor)
                TryDrawCursor(memDc, left, top, width, height);

            using var full = Image.FromHbitmap(bmp);
            using var bgraBmp = new Bitmap(full);
            var data = bgraBmp.LockBits(
                new Rectangle(0, 0, width, height),
                ImageLockMode.ReadOnly,
                PixelFormat.Format32bppArgb);
            try
            {
                var stride = Math.Abs(data.Stride);
                var bytes = new byte[stride * height];
                Marshal.Copy(data.Scan0, bytes, 0, bytes.Length);
                return new RawFrame(bytes, width, height, stride);
            }
            finally
            {
                bgraBmp.UnlockBits(data);
            }
        }
        finally
        {
            NativeMethods.SelectObject(memDc, old);
            NativeMethods.DeleteObject(bmp);
            NativeMethods.DeleteDC(memDc);
            NativeMethods.ReleaseDC(IntPtr.Zero, screenDc);
        }
    }

    private static void TryDrawCursor(IntPtr hdc, int left, int top, int width, int height)
    {
        try
        {
            var ci = new NativeMethods.CURSORINFO { cbSize = Marshal.SizeOf<NativeMethods.CURSORINFO>() };
            if (!NativeMethods.GetCursorInfo(ref ci)) return;
            if ((ci.flags & NativeMethods.CURSOR_SHOWING) == 0 || ci.hCursor == IntPtr.Zero) return;

            var x = ci.ptScreenPos.X;
            var y = ci.ptScreenPos.Y;
            if (x < left || y < top || x >= left + width || y >= top + height)
                return;

            NativeMethods.DrawIconEx(
                hdc,
                x - left,
                y - top,
                ci.hCursor,
                0,
                0,
                0,
                IntPtr.Zero,
                NativeMethods.DI_NORMAL);
        }
        catch
        {
            // ignore
        }
    }

    private static void SaveJpeg(Image image, Stream stream, long quality)
    {
        var enc = ImageCodecInfo.GetImageEncoders().FirstOrDefault(e => e.FormatID == ImageFormat.Jpeg.Guid)
                  ?? throw new InvalidOperationException("JPEG encoder missing");
        using var ep = new EncoderParameters(1);
        ep.Param[0] = new EncoderParameter(Encoder.Quality, Math.Clamp(quality, 40L, 100L));
        image.Save(stream, enc, ep);
    }
}
