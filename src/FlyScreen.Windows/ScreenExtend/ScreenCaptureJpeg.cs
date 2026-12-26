using System.Drawing;
using System.Drawing.Imaging;
using FlyScreen.Helpers;
using FlyScreen.LockInput;
using FlyScreen.Native;

namespace FlyScreen.ScreenExtend;

/// <summary>GDI 抓取指定监视器区域（含软件绘制光标）并编码为 JPEG。</summary>
public static class ScreenCaptureJpeg
{
    public readonly record struct Frame(byte[] Jpeg, int Width, int Height);

    /// <param name="maxEdge">输出长边上限；≤0 表示不缩小（按监视器原始分辨率）。</param>
    /// <param name="cropper">可选去黑边；与 <paramref name="cropBlackBars"/> 同时生效。</param>
    public static Frame? Capture(
        MonitorRect monitor,
        long jpegQuality = 90L,
        int maxEdge = 0,
        ProjectionBlackBorderCrop? cropper = null,
        bool cropBlackBars = false)
    {
        var w = monitor.Width;
        var h = monitor.Height;
        if (w <= 0 || h <= 0) return null;

        // 息屏后普通抓屏也会空帧。亮屏不发键鼠，避免把锁屏欢迎页点进登录框。
        ConsoleDisplayPower.EnsureOnForCapture();

        // 登录页 / UAC：普通采集看不到密码框和同意框，改走安全桌面 JPEG。
        // 息屏、屏保、锁屏欢迎页走下面的普通录屏。
        var drawCursor = !ProjectionHostCursor.SuppressCapturedCursor;
        if (SecureDesktopState.ShouldCaptureSecureDesktop)
        {
            var q = Math.Min(jpegQuality, 70L);
            var edge = maxEdge <= 0 ? 1280 : Math.Min(maxEdge, 1280);
            if (LockScreenInputBridge.HelperPipeReady
                && LockScreenInputClient.TryCaptureJpeg(
                    monitor.Left, monitor.Top, w, h, q, edge, drawCursor, out var helperFrame))
                return helperFrame;

            // 登录前主程序本身是 SYSTEM，助手不可用时自己跟到输入桌面抓，不能回落 Default 壁纸。
            if (IsLocalSystem())
            {
                var self = FlyScreen.LockInput.SecureDesktopCapture.CaptureJpeg(
                    monitor.Left, monitor.Top, w, h, q, edge, drawCursor);
                if (self is { Jpeg.Length: > 0 })
                    return new Frame(self.Value.Jpeg, self.Value.Width, self.Value.Height);
            }

            // 登录页 / UAC 再抓一次。欢迎页若被误判进这条路径，助手失败后改回普通录屏，避免播放器一直等待。
            ConsoleDisplayPower.ForceWakeForCapture();
            if (LockScreenInputBridge.HelperPipeReady
                && LockScreenInputClient.TryCaptureJpeg(
                    monitor.Left, monitor.Top, w, h, q, edge, drawCursor, out var retryFrame))
                return retryFrame;
            if (IsLocalSystem())
            {
                var self = FlyScreen.LockInput.SecureDesktopCapture.CaptureJpeg(
                    monitor.Left, monitor.Top, w, h, q, edge, drawCursor);
                if (self is { Jpeg.Length: > 0 })
                    return new Frame(self.Value.Jpeg, self.Value.Width, self.Value.Height);
            }

            if (LockScreenSession.IsConsentUiRunning()
                || SecureDesktopState.ShouldCaptureSecureDesktop)
                return null;
        }

        var scale = 1.0;
        if (maxEdge > 0)
        {
            var longEdge = Math.Max(w, h);
            if (longEdge > maxEdge)
                scale = maxEdge / (double)longEdge;
        }

        var outW = Math.Max(1, (int)(w * scale));
        var outH = Math.Max(1, (int)(h * scale));

        var screenDc = NativeMethods.GetDC(IntPtr.Zero);
        if (screenDc == IntPtr.Zero)
        {
            ConsoleDisplayPower.ForceWakeForCapture();
            screenDc = NativeMethods.GetDC(IntPtr.Zero);
        }

        if (screenDc == IntPtr.Zero) return null;
        var memDc = NativeMethods.CreateCompatibleDC(screenDc);
        var bmp = NativeMethods.CreateCompatibleBitmap(screenDc, w, h);
        var old = NativeMethods.SelectObject(memDc, bmp);
        try
        {
            var rop = NativeMethods.SRCCOPY | NativeMethods.CaptureBlt;
            if (!NativeMethods.BitBlt(memDc, 0, 0, w, h, screenDc, monitor.Left, monitor.Top, rop)
                && !NativeMethods.BitBlt(memDc, 0, 0, w, h, screenDc, monitor.Left, monitor.Top, NativeMethods.SRCCOPY))
            {
                ConsoleDisplayPower.ForceWakeForCapture();
                NativeMethods.ReleaseDC(IntPtr.Zero, screenDc);
                screenDc = NativeMethods.GetDC(IntPtr.Zero);
                if (screenDc == IntPtr.Zero
                    || (!NativeMethods.BitBlt(memDc, 0, 0, w, h, screenDc, monitor.Left, monitor.Top, rop)
                        && !NativeMethods.BitBlt(memDc, 0, 0, w, h, screenDc, monitor.Left, monitor.Top, NativeMethods.SRCCOPY)))
                    return null;
            }

            // BitBlt 不含光标。远程回控时不叠加，避免与观看端指针叠成两个。
            if (drawCursor)
                ProjectionCursorOverlay.TryDrawOntoHdc(memDc, monitor);

            using var full = Image.FromHbitmap(bmp);
            using var ms = new MemoryStream();
            if (outW == w && outH == h)
            {
                EncodeMaybeCropped(full, ms, jpegQuality, cropper, cropBlackBars, out outW, out outH);
            }
            else
            {
                using var scaled = new Bitmap(outW, outH);
                using (var g = Graphics.FromImage(scaled))
                {
                    g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                    g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.HighQuality;
                    g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
                    g.DrawImage(full, 0, 0, outW, outH);
                }

                EncodeMaybeCropped(scaled, ms, jpegQuality, cropper, cropBlackBars, out outW, out outH);
            }

            return new Frame(ms.ToArray(), outW, outH);
        }
        finally
        {
            NativeMethods.SelectObject(memDc, old);
            NativeMethods.DeleteObject(bmp);
            NativeMethods.DeleteDC(memDc);
            NativeMethods.ReleaseDC(IntPtr.Zero, screenDc);
        }
    }

    private static void EncodeMaybeCropped(
        Image image,
        Stream stream,
        long jpegQuality,
        ProjectionBlackBorderCrop? cropper,
        bool cropBlackBars,
        out int outW,
        out int outH)
    {
        outW = image.Width;
        outH = image.Height;
        if (cropper == null || !cropBlackBars || image is not Bitmap bmp)
        {
            SaveJpeg(image, stream, jpegQuality);
            return;
        }

        var cropped = cropper.Apply(bmp, enabled: true);
        try
        {
            outW = cropped.Width;
            outH = cropped.Height;
            SaveJpeg(cropped, stream, jpegQuality);
        }
        finally
        {
            if (!ReferenceEquals(cropped, bmp))
                cropped.Dispose();
        }
    }

    private static bool IsLocalSystem()
    {
        try
        {
            using var id = System.Security.Principal.WindowsIdentity.GetCurrent();
            return id.IsSystem;
        }
        catch
        {
            return false;
        }
    }

    private static void SaveJpeg(Image image, Stream stream, long quality)
    {
        var enc = ImageCodecInfo.GetImageEncoders().FirstOrDefault(e => e.FormatID == ImageFormat.Jpeg.Guid)
                  ?? throw new InvalidOperationException("JPEG encoder missing");
        using var ep = new EncoderParameters(1);
        ep.Param[0] = new EncoderParameter(Encoder.Quality, Math.Clamp(quality, 50L, 100L));
        image.Save(stream, enc, ep);
    }
}
