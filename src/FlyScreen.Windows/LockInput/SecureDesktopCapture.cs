using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using FlyScreen.Helpers;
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
    private static string? _dxgiDesktop;

    /// <summary>抓取当前输入桌面的指定矩形；宽高无效时抓主屏全屏。</summary>
    public static Frame? CaptureJpeg(
        int left, int top, int width, int height,
        long jpegQuality = 85L, int maxEdge = 0, bool drawCursor = true)
    {
        // 息屏时先亮屏再抓。不发键鼠，锁屏欢迎页 / 屏保不会被点进登录框。
        ConsoleDisplayPower.EnsureOnForCapture();
        var raw = CaptureDesktopRaw(left, top, width, height, drawCursor);
        if (raw == null || LooksBlank(raw.Value))
        {
            ConsoleDisplayPower.ForceWakeForCapture();
            SecureDesktopState.Invalidate();
            var again = CaptureDesktopRaw(left, top, width, height, drawCursor);
            if (again != null)
                raw = again;
        }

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

    private static RawFrame? CaptureDesktopRaw(int left, int top, int width, int height, bool drawCursor)
        => SecureDesktopInjector.RunOnInputDesktop(() =>
        {
            // 登录页 / UAC / 屏保时必须站在当前安全桌面上抓，否则只能看到 Default 桌面。
            if (LockScreenSession.IsSecurePromptRunning()
                || SecureDesktopInjector.IsScreenSaverRunning()
                || SecureDesktopInjector.IsSecureDesktopName(SecureDesktopInjector.QueryCurrentDesktopName()))
                SecureDesktopInjector.EnsureSecureDesktopAttached();
            return CaptureBgra(left, top, width, height, drawCursor);
        });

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

        // 安全桌面上 DXGI 经常只拿到壁纸，UAC 同意框和登录框不在 duplication 里。
        // 先 GDI 抓当前桌面，再把 LogonUI / consent 窗口叠上去。PrintWindow 工作线程必须先切到同一张安全桌面。
        var desktop = SecureDesktopInjector.QueryCurrentDesktopName();
        var secure = SecureDesktopInjector.IsSecureDesktopName(desktop)
                     || LockScreenSession.IsSecurePromptRunning()
                     || SecureDesktopInjector.IsScreenSaverRunning();
        RawFrame? raw;
        if (secure)
            raw = CaptureBgraGdi(left, top, width, height, drawCursor)
                  ?? TryCaptureDxgi(left, top, width, height, drawCursor, desktop);
        else
            raw = TryCaptureDxgi(left, top, width, height, drawCursor, desktop)
                  ?? CaptureBgraGdi(left, top, width, height, drawCursor);
        if (raw == null)
            return null;

        if (secure)
        {
            var composed = OverlaySecureWindowsCore(raw.Value, left, top, width, height);
            if (composed != null)
                return composed;
        }

        return raw;
    }

    /// <summary>把登录页 / UAC 窗口叠到底图上。登录页是 LogonUI，UAC 是 consent.exe。</summary>
    private static RawFrame? OverlaySecureWindowsCore(RawFrame basis, int left, int top, int width, int height)
    {
        var screenDc = NativeMethods.GetDC(IntPtr.Zero);
        if (screenDc == IntPtr.Zero) return null;
        var memDc = NativeMethods.CreateCompatibleDC(screenDc);
        var bmp = NativeMethods.CreateCompatibleBitmap(screenDc, width, height);
        var old = NativeMethods.SelectObject(memDc, bmp);
        try
        {
            using (var srcBmp = new Bitmap(width, height, PixelFormat.Format32bppArgb))
            {
                var data = srcBmp.LockBits(
                    new Rectangle(0, 0, width, height),
                    ImageLockMode.WriteOnly,
                    PixelFormat.Format32bppArgb);
                try
                {
                    if (basis.Stride == data.Stride)
                        Marshal.Copy(basis.Bgra, 0, data.Scan0, basis.Stride * height);
                    else
                    {
                        for (var y = 0; y < height; y++)
                            Marshal.Copy(basis.Bgra, y * basis.Stride, data.Scan0 + y * data.Stride, Math.Min(basis.Stride, data.Stride));
                    }
                }
                finally
                {
                    srcBmp.UnlockBits(data);
                }

                using var g = Graphics.FromHdc(memDc);
                g.DrawImage(srcBmp, 0, 0, width, height);
            }

            var windows = new List<IntPtr>();
            EnumWindowsProc callback = (hwnd, _) =>
            {
                windows.Add(hwnd);
                return true;
            };
            EnumWindows(callback, IntPtr.Zero);
            GC.KeepAlive(callback);

            var securePids = CollectSecureUiPids();
            var painted = false;
            var deadline = Environment.TickCount64 + 700;
            // EnumWindows 自上而下，倒序绘制才是从底到顶。只画 LogonUI / consent，避免普通窗口拖死抓屏。
            for (var i = windows.Count - 1; i >= 0; i--)
            {
                if (Environment.TickCount64 >= deadline)
                    break;
                if (TryPaintSecureWindow(memDc, windows[i], securePids, left, top, width, height))
                    painted = true;
            }

            if (!painted)
                return null;

            using var full = Image.FromHbitmap(bmp);
            using var bgraBmp = new Bitmap(full);
            var outData = bgraBmp.LockBits(
                new Rectangle(0, 0, width, height),
                ImageLockMode.ReadOnly,
                PixelFormat.Format32bppArgb);
            try
            {
                var stride = Math.Abs(outData.Stride);
                var bytes = new byte[stride * height];
                Marshal.Copy(outData.Scan0, bytes, 0, bytes.Length);
                return new RawFrame(bytes, width, height, stride);
            }
            finally
            {
                bgraBmp.UnlockBits(outData);
            }
        }
        catch
        {
            return null;
        }
        finally
        {
            NativeMethods.SelectObject(memDc, old);
            NativeMethods.DeleteObject(bmp);
            NativeMethods.DeleteDC(memDc);
            NativeMethods.ReleaseDC(IntPtr.Zero, screenDc);
        }
    }

    private static HashSet<int> CollectSecureUiPids()
    {
        var pids = new HashSet<int>();
        foreach (var name in new[] { "LogonUI", "consent", "CredentialUIBroker" })
        {
            try
            {
                foreach (var p in System.Diagnostics.Process.GetProcessesByName(name))
                {
                    try { pids.Add(p.Id); }
                    finally { p.Dispose(); }
                }
            }
            catch
            {
                // 单个进程名枚举失败不影响其余窗口
            }
        }

        return pids;
    }

    private static bool TryPaintSecureWindow(
        IntPtr destDc, IntPtr hwnd, HashSet<int> securePids, int left, int top, int width, int height)
    {
        try
        {
            var secureWindow = false;
            if (securePids.Count > 0)
            {
                GetWindowThreadProcessId(hwnd, out var pid);
                if (!securePids.Contains(unchecked((int)pid)))
                    return false;
                secureWindow = true;
            }

            if (!IsWindowVisible(hwnd) || IsIconic(hwnd)) return false;
            // UAC / 登录窗口在安全桌面上也可能被标成 cloaked，跳过就会把同意框漏掉。
            if (!secureWindow
                && DwmGetWindowAttribute(hwnd, DwmwaCloaked, out var cloaked, sizeof(int)) == 0
                && cloaked != 0)
                return false;
            if (!GetWindowRect(hwnd, out var rc)) return false;
            var w = rc.Right - rc.Left;
            var h = rc.Bottom - rc.Top;
            if (w <= 1 || h <= 1) return false;
            if (rc.Right <= left || rc.Bottom <= top || rc.Left >= left + width || rc.Top >= top + height)
                return false;

            var screenDc = NativeMethods.GetDC(IntPtr.Zero);
            if (screenDc == IntPtr.Zero) return false;
            var winDc = NativeMethods.CreateCompatibleDC(screenDc);
            var winBmp = NativeMethods.CreateCompatibleBitmap(screenDc, w, h);
            var old = NativeMethods.SelectObject(winDc, winBmp);
            var painted = false;
            try
            {
                // PrintWindow 在锁屏欢迎页上可能卡住。限时失败就退回底图，避免整段抓屏超时、播放器一直等待。
                if (!TryPrintWindowTimed(hwnd, w, h, winDc))
                    return false;

                painted = NativeMethods.BitBlt(
                    destDc, rc.Left - left, rc.Top - top, w, h,
                    winDc, 0, 0, NativeMethods.SRCCOPY);
                return painted;
            }
            finally
            {
                NativeMethods.SelectObject(winDc, old);
                NativeMethods.DeleteObject(winBmp);
                NativeMethods.DeleteDC(winDc);
                NativeMethods.ReleaseDC(IntPtr.Zero, screenDc);
            }
        }
        catch
        {
            return false;
        }
    }

    private const uint PwRenderFullContent = 2;
    private const int DwmwaCloaked = 14;

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out Rect rc);

    [DllImport("user32.dll")]
    private static extern bool PrintWindow(IntPtr hWnd, IntPtr hdcBlt, uint nFlags);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute, out int pvAttribute, int cbAttribute);

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    private static RawFrame? TryCaptureDxgi(
        int left, int top, int width, int height, bool drawCursor, string? desktop)
    {
        lock (DxgiGate)
        {
            try
            {
                var mon = ResolveMonitor(left, top, width, height);
                if (_dxgi == null)
                    _dxgi = new DxgiDesktopDuplicator();
                var desktopChanged = !string.Equals(_dxgiDesktop, desktop, StringComparison.OrdinalIgnoreCase);
                if (!_dxgi.IsOpen
                    || desktopChanged
                    || _dxgiMonitor.Left != mon.Left
                    || _dxgiMonitor.Top != mon.Top
                    || _dxgiMonitor.Width != mon.Width
                    || _dxgiMonitor.Height != mon.Height)
                {
                    if (!_dxgi.TryOpen(mon))
                        return null;
                    _dxgiMonitor = mon;
                    _dxgiDesktop = desktop;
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
            var rop = NativeMethods.SRCCOPY | NativeMethods.CaptureBlt;
            if (!NativeMethods.BitBlt(memDc, 0, 0, width, height, screenDc, left, top, rop)
                && !NativeMethods.BitBlt(memDc, 0, 0, width, height, screenDc, left, top, NativeMethods.SRCCOPY))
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

    private static int _stuckPrints;

    /// <summary>
    /// PrintWindow 必须在安全桌面线程执行，但又不能堵死抓屏线程。
    /// 工作线程自己切桌面、自己建 DC；超时则放弃这一扇窗，底图仍可发出去。
    /// </summary>
    private static bool TryPrintWindowTimed(IntPtr hwnd, int width, int height, IntPtr destDc)
    {
        if (Volatile.Read(ref _stuckPrints) >= 2)
            return false;

        var desktop = SecureDesktopInjector.QueryCurrentDesktopName();
        var done = new ManualResetEventSlim(false);
        var painted = false;
        byte[]? pixels = null;
        var stride = 0;
        var thread = new Thread(() =>
        {
            try
            {
                SecureDesktopInjector.TryAttachCurrentThreadToDesktop(desktop);
                var screenDc = NativeMethods.GetDC(IntPtr.Zero);
                if (screenDc == IntPtr.Zero) return;
                var memDc = NativeMethods.CreateCompatibleDC(screenDc);
                var bmp = NativeMethods.CreateCompatibleBitmap(screenDc, width, height);
                var old = NativeMethods.SelectObject(memDc, bmp);
                try
                {
                    if (!PrintWindow(hwnd, memDc, PwRenderFullContent) && !PrintWindow(hwnd, memDc, 0))
                        return;

                    using var image = Image.FromHbitmap(bmp);
                    using var copy = new Bitmap(image);
                    var data = copy.LockBits(
                        new Rectangle(0, 0, width, height),
                        ImageLockMode.ReadOnly,
                        PixelFormat.Format32bppArgb);
                    try
                    {
                        stride = Math.Abs(data.Stride);
                        pixels = new byte[stride * height];
                        Marshal.Copy(data.Scan0, pixels, 0, pixels.Length);
                        painted = true;
                    }
                    finally
                    {
                        copy.UnlockBits(data);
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
            catch
            {
                painted = false;
            }
            finally
            {
                done.Set();
            }
        })
        {
            IsBackground = true,
            Name = "FlyScreen.PrintWindow"
        };
        thread.Start();
        if (!done.Wait(400))
        {
            Interlocked.Increment(ref _stuckPrints);
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try { done.Wait(); } catch { /* ignore */ }
                Interlocked.Decrement(ref _stuckPrints);
                try { done.Dispose(); } catch { /* ignore */ }
            });
            return false;
        }

        try
        {
            if (!painted || pixels == null || stride <= 0)
                return false;

            using var bmp = new Bitmap(width, height, PixelFormat.Format32bppArgb);
            var data = bmp.LockBits(
                new Rectangle(0, 0, width, height),
                ImageLockMode.WriteOnly,
                PixelFormat.Format32bppArgb);
            try
            {
                if (stride == data.Stride)
                    Marshal.Copy(pixels, 0, data.Scan0, stride * height);
                else
                {
                    for (var y = 0; y < height; y++)
                        Marshal.Copy(pixels, y * stride, data.Scan0 + y * data.Stride, Math.Min(stride, data.Stride));
                }
            }
            finally
            {
                bmp.UnlockBits(data);
            }

            using var g = Graphics.FromHdc(destDc);
            g.DrawImage(bmp, 0, 0, width, height);
            return true;
        }
        catch
        {
            return false;
        }
        finally
        {
            done.Dispose();
        }
    }

    private static bool LooksBlank(RawFrame frame)
    {
        if (frame.Bgra.Length < 16 || frame.Width <= 0 || frame.Height <= 0)
            return true;

        var dark = 0;
        var samples = 0;
        var stepX = Math.Max(1, frame.Width / 32);
        var stepY = Math.Max(1, frame.Height / 18);
        for (var y = 0; y < frame.Height; y += stepY)
        {
            var row = y * frame.Stride;
            for (var x = 0; x < frame.Width; x += stepX)
            {
                var i = row + x * 4;
                if (i + 2 >= frame.Bgra.Length) continue;
                samples++;
                if (frame.Bgra[i] < 8 && frame.Bgra[i + 1] < 8 && frame.Bgra[i + 2] < 8)
                    dark++;
            }
        }

        return samples > 0 && dark * 100 >= samples * 98;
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
