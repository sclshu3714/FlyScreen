using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using FlyScreen.Native;

namespace FlyScreen.ScreenExtend;

/// <summary>
/// 投影抓屏软件光标：GDI 路径用 DrawIconEx；DXGI BGRA 路径先贴底再 DrawIconEx，兼容彩色/掩码光标。
/// </summary>
internal static class ProjectionCursorOverlay
{
    public static void TryDrawOntoHdc(IntPtr hdc, MonitorRect monitor)
    {
        if (!TryGetCursorDraw(monitor, out var hCursor, out var destX, out var destY, out var draw))
            return;

        try
        {
            NativeMethods.DrawIconEx(
                hdc,
                destX,
                destY,
                hCursor,
                draw,
                draw,
                0,
                IntPtr.Zero,
                NativeMethods.DI_NORMAL);
        }
        catch
        {
            // ignore cursor overlay failures
        }
    }

    /// <summary>把系统光标叠到 BGRA 帧（DXGI Desktop Duplication 不含硬件光标）。</summary>
    public static void TryBlendOntoBgra(byte[] bgra, int width, int height, int stride, MonitorRect monitor)
    {
        if (bgra == null || width <= 0 || height <= 0 || stride < width * 4)
            return;
        if (!TryGetCursorDraw(monitor, out var hCursor, out var destX, out var destY, out var draw))
            return;

        Bitmap? bmp = null;
        try
        {
            bmp = new Bitmap(draw, draw, PixelFormat.Format32bppArgb);
            var rect = new Rectangle(0, 0, draw, draw);
            var data = bmp.LockBits(rect, ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            try
            {
                var rowBytes = draw * 4;
                var tmp = new byte[rowBytes];
                for (var row = 0; row < draw; row++)
                {
                    var py = destY + row;
                    for (var col = 0; col < draw; col++)
                    {
                        var px = destX + col;
                        var di = col * 4;
                        if ((uint)px < (uint)width && (uint)py < (uint)height)
                        {
                            var si = py * stride + px * 4;
                            tmp[di] = bgra[si];
                            tmp[di + 1] = bgra[si + 1];
                            tmp[di + 2] = bgra[si + 2];
                            tmp[di + 3] = bgra[si + 3];
                        }
                        else
                        {
                            tmp[di] = 0;
                            tmp[di + 1] = 0;
                            tmp[di + 2] = 0;
                            tmp[di + 3] = 0;
                        }
                    }

                    Marshal.Copy(tmp, 0, data.Scan0 + row * data.Stride, rowBytes);
                }
            }
            finally
            {
                bmp.UnlockBits(data);
            }

            using (var g = Graphics.FromImage(bmp))
            {
                var hdc = g.GetHdc();
                try
                {
                    NativeMethods.DrawIconEx(
                        hdc, 0, 0, hCursor, draw, draw, 0, IntPtr.Zero, NativeMethods.DI_NORMAL);
                }
                finally
                {
                    g.ReleaseHdc(hdc);
                }
            }

            data = bmp.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                var rowBytes = draw * 4;
                var tmp = new byte[rowBytes];
                for (var row = 0; row < draw; row++)
                {
                    var py = destY + row;
                    if ((uint)py >= (uint)height) continue;
                    Marshal.Copy(data.Scan0 + row * data.Stride, tmp, 0, rowBytes);
                    for (var col = 0; col < draw; col++)
                    {
                        var px = destX + col;
                        if ((uint)px >= (uint)width) continue;
                        var si = col * 4;
                        var di = py * stride + px * 4;
                        bgra[di] = tmp[si];
                        bgra[di + 1] = tmp[si + 1];
                        bgra[di + 2] = tmp[si + 2];
                        bgra[di + 3] = tmp[si + 3];
                    }
                }
            }
            finally
            {
                bmp.UnlockBits(data);
            }
        }
        catch
        {
            // ignore cursor overlay failures
        }
        finally
        {
            bmp?.Dispose();
        }
    }

    private static bool TryGetCursorDraw(
        MonitorRect monitor, out IntPtr hCursor, out int destX, out int destY, out int draw)
    {
        hCursor = IntPtr.Zero;
        destX = destY = draw = 0;
        try
        {
            var ci = new NativeMethods.CURSORINFO { cbSize = Marshal.SizeOf<NativeMethods.CURSORINFO>() };
            if (!NativeMethods.GetCursorInfo(ref ci)) return false;
            if ((ci.flags & NativeMethods.CURSOR_SHOWING) == 0 || ci.hCursor == IntPtr.Zero) return false;

            var x = ci.ptScreenPos.X;
            var y = ci.ptScreenPos.Y;
            if (x < monitor.Left || y < monitor.Top || x >= monitor.Right || y >= monitor.Bottom)
                return false;

            var hx = 0;
            var hy = 0;
            var iconW = 0;
            var iconH = 0;
            if (NativeMethods.GetIconInfo(ci.hCursor, out var ii))
            {
                hx = ii.xHotspot;
                hy = ii.yHotspot;
                TryGetBitmapSize(ii.hbmColor != IntPtr.Zero ? ii.hbmColor : ii.hbmMask, out iconW, out iconH);
                if (ii.hbmColor == IntPtr.Zero && iconH > 0)
                    iconH /= 2;
                if (ii.hbmMask != IntPtr.Zero) NativeMethods.DeleteObject(ii.hbmMask);
                if (ii.hbmColor != IntPtr.Zero) NativeMethods.DeleteObject(ii.hbmColor);
            }

            draw = ResolveCursorDrawSize(monitor, iconW);
            var hxDraw = iconW > 0 ? (int)Math.Round(hx * (draw / (double)iconW)) : hx;
            var hyDraw = iconH > 0 ? (int)Math.Round(hy * (draw / (double)Math.Max(1, iconH))) : hy;

            hCursor = ci.hCursor;
            destX = x - monitor.Left - hxDraw;
            destY = y - monitor.Top - hyDraw;
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static int ResolveCursorDrawSize(MonitorRect monitor, int iconW)
    {
        var slider = 0;
        try
        {
            if (NativeMethods.SystemParametersInfo(NativeMethods.SPI_GETCURSORSIZE, 0, ref slider, 0)
                && slider >= 32)
                return Math.Clamp(slider, 32, 256);
        }
        catch { /* ignore */ }

        var sm = NativeMethods.GetSystemMetrics(NativeMethods.SM_CXCURSOR);
        if (sm < 16) sm = 32;

        var dpi = TryGetMonitorDpi(monitor) ?? 96u;
        var dpiScaled = (int)Math.Round(sm * (dpi / 96.0));
        var preferred = Math.Max(sm, dpiScaled);
        if (iconW > preferred)
            preferred = iconW;

        return Math.Clamp(preferred, 32, 256);
    }

    private static uint? TryGetMonitorDpi(MonitorRect monitor)
    {
        try
        {
            var pt = new NativeMethods.POINT
            {
                X = monitor.Left + monitor.Width / 2,
                Y = monitor.Top + monitor.Height / 2
            };
            var hmon = MonitorFromPoint(pt, 2);
            if (hmon == IntPtr.Zero) return null;
            if (GetDpiForMonitor(hmon, 0, out var dx, out _) == 0 && dx > 0)
                return dx;
        }
        catch { /* ignore */ }

        return null;
    }

    private static void TryGetBitmapSize(IntPtr hbm, out int w, out int h)
    {
        w = 0;
        h = 0;
        if (hbm == IntPtr.Zero) return;
        try
        {
            var bm = new NativeMethods.BITMAP();
            if (NativeMethods.GetObject(hbm, Marshal.SizeOf<NativeMethods.BITMAP>(), ref bm) != 0)
            {
                w = bm.bmWidth;
                h = bm.bmHeight;
            }
        }
        catch { /* ignore */ }
    }

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromPoint(NativeMethods.POINT pt, uint dwFlags);

    [DllImport("Shcore.dll")]
    private static extern int GetDpiForMonitor(IntPtr hmonitor, int dpiType, out uint dpiX, out uint dpiY);
}
