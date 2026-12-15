using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using FlyScreen.Native;
using FlyScreen.ScreenExtend;

namespace FlyScreen.LockInput;

/// <summary>
/// 在交互会话抓屏（锁屏/UAC 时含 Winlogon 画面）。
/// 优先 DXGI Desktop Duplication，失败再回落 GDI BitBlt。
/// 用户态与助手侧（Winlogon 桌面）隐私遮罩均设 WDA_EXCLUDEFROMCAPTURE：
/// 物理屏由隐私屏遮盖，抓帧为下层真实画面（系统屏保 / 登录界面 / 登录后桌面）。
/// 须由 SYSTEM 会话助手调用。
/// </summary>
public static class SecureDesktopCapture
{
    public readonly record struct Frame(byte[] Jpeg, int Width, int Height);

    private readonly record struct RawFrame(byte[] Bgra, int Width, int Height, int Stride);

    private static readonly object DxgiGate = new();
    private static DxgiDesktopDuplicator? _dxgi;
    private static MonitorRect _dxgiMonitor;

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

        // DXGI：隐私遮罩进帧，接收端与物理屏一致看到屏保（不再露系统锁屏）
        var dxgi = TryCaptureDxgi(left, top, width, height, drawCursor);
        if (dxgi != null)
            return dxgi;

        return CaptureBgraGdi(left, top, width, height, drawCursor);
    }

    private static RawFrame? TryCaptureDxgi(int left, int top, int width, int height, bool drawCursor)
    {
        lock (DxgiGate)
        {
            try
            {
                var mon = ResolveMonitor(left, top, width, height);
                if (_dxgi == null)
                    _dxgi = new DxgiDesktopDuplicator();
                if (!_dxgi.IsOpen
                    || _dxgiMonitor.Left != mon.Left
                    || _dxgiMonitor.Top != mon.Top
                    || _dxgiMonitor.Width != mon.Width
                    || _dxgiMonitor.Height != mon.Height)
                {
                    if (!_dxgi.TryOpen(mon))
                        return null;
                    _dxgiMonitor = mon;
                }

                // 锁屏切桌面后偶发无新帧：多试两次
                DxgiDesktopDuplicator.Frame? frame = null;
                for (var i = 0; i < 3 && frame == null; i++)
                    frame = _dxgi.TryCapture(40, blendCursor: drawCursor);
                if (frame == null)
                    return null;

                var f = frame.Value;
                if (left == mon.Left && top == mon.Top && width == mon.Width && height == mon.Height
                    && f.Width == width && f.Height == height)
                    return new RawFrame(f.Bgra, f.Width, f.Height, f.Stride);

                return CropBgra(f.Bgra, f.Width, f.Height, f.Stride,
                    left - mon.Left, top - mon.Top, width, height);
            }
            catch
            {
                try { _dxgi?.Close(); } catch { /* ignore */ }
                return null;
            }
        }
    }

    private static MonitorRect ResolveMonitor(int left, int top, int width, int height)
    {
        try
        {
            foreach (var m in DisplayMonitorEnum.GetAll())
            {
                if (m.Left == left && m.Top == top && m.Width == width && m.Height == height)
                    return m;
            }

            foreach (var m in DisplayMonitorEnum.GetAll())
            {
                if (left >= m.Left && top >= m.Top
                    && left + width <= m.Right && top + height <= m.Bottom)
                    return m;
            }

            var primary = DisplayMonitorEnum.GetAll().FirstOrDefault(m => m.IsPrimary);
            if (primary.Width > 0)
                return primary;
        }
        catch { /* ignore */ }

        return new MonitorRect(left, top, width, height, IsPrimary: true);
    }

    private static RawFrame? CropBgra(
        byte[] src, int srcW, int srcH, int srcStride,
        int x, int y, int w, int h)
    {
        if (x < 0 || y < 0 || w <= 0 || h <= 0 || x + w > srcW || y + h > srcH)
            return new RawFrame(src, srcW, srcH, srcStride);

        var stride = w * 4;
        var dst = new byte[stride * h];
        for (var row = 0; row < h; row++)
        {
            Buffer.BlockCopy(
                src, (y + row) * srcStride + x * 4,
                dst, row * stride,
                stride);
        }

        return new RawFrame(dst, w, h, stride);
    }

    private static RawFrame? CaptureBgraGdi(int left, int top, int width, int height, bool drawCursor)
    {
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
