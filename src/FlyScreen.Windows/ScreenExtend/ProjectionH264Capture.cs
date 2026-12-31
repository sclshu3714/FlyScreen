using FlyScreen.LockInput;
using FlyScreen.Services.Network;
using FlyScreen.Services.ScreenExtend;

namespace FlyScreen.ScreenExtend;

/// <summary>
/// Windows 主机：DXGI 采集 + MF H.264 低延迟编码。
/// 安全桌面 / DXGI 失败时回落 GDI SoftJPEG。
/// </summary>
public sealed class ProjectionH264Capture : IDisposable
{
    public readonly record struct EncodedFrame(
        byte[] Payload, int Width, int Height, ScreenExtendVideoCodec Codec, long CapturedUnixMs);

    private readonly object _gate = new();
    private readonly DxgiDesktopDuplicator _dxgi = new();
    private readonly MfH264Encoder _encoder = new();
    private MonitorRect _lastMonitor;
    private int _targetBitrate;
    private int _fps = 30;
    private double _sizeEma;
    private int _adaptTicks;
    private bool _usingHelper;
    private long _nextHelperCaptureMs;
    private bool _disposed;

    // 静止画面保活：DXGI 只在屏幕更新时给帧，静止时会连续返回 null，
    // 接收端就会出现「0 KB/s、0 fps、延迟不再更新」的假断流。缓存上一编码帧按 10fps 重发。
    private const int KeepAliveIntervalMs = 100;
    private byte[]? _lastH264;
    private int _lastW;
    private int _lastH;
    private long _nextKeepAliveMs;
    private byte[]? _lastJpeg;
    private int _lastJpegW;
    private int _lastJpegH;

    public static bool IsSupported => OperatingSystem.IsWindowsVersionAtLeast(6, 2);

    public static int SuggestBitrate(int width, int height, int fps, int jpegQualityTier)
    {
        width = Math.Max(16, width);
        height = Math.Max(16, height);
        fps = Math.Clamp(fps, 1, 120);
        // 约 0.04~0.15 bpp，对应流畅~高画质
        var bpp = jpegQualityTier switch
        {
            100 => 0.15,
            95 => 0.12,
            0 => 0.12, // 原画档：H.264 用偏高码率
            70 => 0.08,
            _ => 0.05
        };
        var br = (int)(width * (double)height * fps * bpp);
        return Math.Clamp(br, 800_000, 20_000_000);
    }

    public EncodedFrame? Capture(MonitorRect monitor, int fps, int jpegQualityTier, int maxEdge)
    {
        lock (_gate)
        {
            if (_disposed) return null;
            FlyScreen.Helpers.ConsoleDisplayPower.EnsureOnForCapture();
            return CaptureCore(monitor, fps, jpegQualityTier, maxEdge);
        }
    }

    private EncodedFrame? CaptureCore(MonitorRect monitor, int fps, int jpegQualityTier, int maxEdge)
    {
        // 仅登录页 / UAC 走安全桌面 JPEG。息屏、屏保、锁屏欢迎页继续普通 DXGI 录屏。
        var useHelper = SecureDesktopState.ShouldCaptureSecureDesktop;
        if (useHelper != _usingHelper)
        {
            _usingHelper = useHelper;
            // 进出安全桌面后旧 DXGI duplication / H.264 会话均失效，必须重建，否则会卡在 UAC 前最后一帧
            _dxgi.Close();
            _encoder.Close();
            _lastH264 = null;
            _lastJpeg = null;
            SecureDesktopState.Invalidate();
        }

        if (useHelper)
        {
            // 安全桌面 JPEG 路径很重；限 10fps + 降质，把助手 CPU/管道留给键鼠
            var now = Environment.TickCount64;
            if (now < _nextHelperCaptureMs)
            {
                if (_lastJpeg is { Length: > 0 })
                {
                    return new EncodedFrame(_lastJpeg, _lastJpegW, _lastJpegH, ScreenExtendVideoCodec.Jpeg,
                        DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
                }

                return null;
            }

            _nextHelperCaptureMs = now + 100;
            var helperTier = jpegQualityTier >= 95 ? 70 : Math.Min(jpegQualityTier, 70);
            var helperEdge = maxEdge <= 0 ? 1280 : Math.Min(maxEdge, 1280);
            var helperFrame = CaptureJpegFallback(monitor, helperTier, helperEdge);
            if (helperFrame != null)
            {
                _lastJpeg = helperFrame.Value.Payload;
                _lastJpegW = helperFrame.Value.Width;
                _lastJpegH = helperFrame.Value.Height;
                return helperFrame;
            }

            // 安全桌面这一帧没抓到时，重发上一张安全桌面 JPEG，避免播放器停在等待画面。
            if (_lastJpeg is { Length: > 0 })
            {
                return new EncodedFrame(_lastJpeg, _lastJpegW, _lastJpegH, ScreenExtendVideoCodec.Jpeg,
                    DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            }

            // UAC / 已确认的登录页不能回落普通录屏。欢迎页重新探测后若已不是登录，改走 DXGI。
            if (LockScreenSession.IsConsentUiRunning())
                return null;

            SecureDesktopState.Invalidate();
            if (SecureDesktopState.ShouldCaptureSecureDesktop)
                return null;

            _usingHelper = false;
            _dxgi.Close();
            _encoder.Close();
        }

        fps = Math.Clamp(fps, 1, 120);
        var outW = monitor.Width;
        var outH = monitor.Height;
        if (maxEdge > 0)
        {
            var longEdge = Math.Max(outW, outH);
            if (longEdge > maxEdge)
            {
                var scale = maxEdge / (double)longEdge;
                outW = Math.Max(2, ((int)(outW * scale)) & ~1);
                outH = Math.Max(2, ((int)(outH * scale)) & ~1);
            }
        }

        outW &= ~1;
        outH &= ~1;
        var bitrate = SuggestBitrate(outW, outH, fps, jpegQualityTier);

        if (!_dxgi.IsOpen || !SameMonitor(_lastMonitor, monitor))
        {
            if (!_dxgi.TryOpen(monitor))
                return CaptureJpegFallback(monitor, jpegQualityTier, maxEdge);
            _lastMonitor = monitor;
        }

        if (!_encoder.IsOpen || _encoder.Width != outW || _encoder.Height != outH || _fps != fps)
        {
            if (!_encoder.TryOpen(outW, outH, fps, bitrate))
                return CaptureJpegFallback(monitor, jpegQualityTier, maxEdge);
            _targetBitrate = bitrate;
            _fps = fps;
            _sizeEma = 0;
        }
        else if (Math.Abs(bitrate - _targetBitrate) > _targetBitrate / 4)
        {
            if (_encoder.TryRetargetBitrate(bitrate))
                _targetBitrate = bitrate;
        }

        // 首帧多等一会儿：重启后桌面静止时，DXGI 在 12ms 内经常给不出第一帧，播放器就会一直等待。
        // 已有画面后只等一小段，静止画面靠上一帧保活。
        var waitMs = _lastH264 == null ? 80 : Math.Clamp(1000 / fps, 1, 12);
        var frame = _dxgi.TryCapture(waitMs);
        if (frame == null && _lastH264 == null)
        {
            for (var i = 0; i < 4 && frame == null; i++)
                frame = _dxgi.TryCapture(50);
        }

        if (frame == null)
        {
            // 屏幕静止（或本帧超时）：用上一编码帧按 ≤10fps 保活重发，时间戳取当前，
            // 这样接收端帧率/速率不归零、端到端延迟持续有采样，画面也不会被判成断流。
            var nowTick = Environment.TickCount64;
            if (_dxgi.IsOpen && _encoder.IsOpen
                && _lastH264 is { Length: > 0 } && nowTick >= _nextKeepAliveMs)
            {
                _nextKeepAliveMs = nowTick + KeepAliveIntervalMs;
                return new EncodedFrame(_lastH264, _lastW, _lastH, ScreenExtendVideoCodec.H264,
                    DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            }

            // 刚打开 duplication 时经常还没有第一帧。没有可重发的旧帧就改走 JPEG，避免播放器一直等待。
            if (_lastH264 == null)
                return CaptureJpegFallback(monitor, jpegQualityTier, maxEdge);

            return null;
        }

        var capturedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        byte[] bgra;
        int stride;
        int w = frame.Value.Width;
        int h = frame.Value.Height;
        if (w != outW || h != outH)
        {
            // 简单最近点采样缩放到编码器尺寸
            bgra = ScaleBgra(frame.Value.Bgra, w, h, frame.Value.Stride, outW, outH);
            stride = outW * 4;
            w = outW;
            h = outH;
        }
        else
        {
            bgra = frame.Value.Bgra;
            stride = frame.Value.Stride;
        }

        var nv12 = BgraNv12.Convert(bgra, w, h, stride);
        var annexB = _encoder.Encode(nv12);
        if (annexB is not { Length: > 0 })
        {
            // 编码器首帧常要再喂几帧才出码。没有旧帧时改送 JPEG，避免主机一直不推流。
            if (_lastH264 == null)
                return CaptureJpegFallback(monitor, jpegQualityTier, maxEdge);
            return new EncodedFrame(_lastH264, _lastW, _lastH, ScreenExtendVideoCodec.H264,
                DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        }

        AdaptBitrate(annexB.Length, fps);
        _lastH264 = annexB;
        _lastW = w;
        _lastH = h;
        _nextKeepAliveMs = Environment.TickCount64 + KeepAliveIntervalMs;
        return new EncodedFrame(annexB, w, h, ScreenExtendVideoCodec.H264, capturedAt);
    }

    private void AdaptBitrate(int payloadBytes, int fps)
    {
        _sizeEma = _sizeEma <= 0 ? payloadBytes : _sizeEma * 0.85 + payloadBytes * 0.15;
        if (++_adaptTicks < Math.Max(15, fps)) return;
        _adaptTicks = 0;

        var bitsPerSec = _sizeEma * 8 * fps;
        // 实际码率显著偏离目标时微调（避免频繁重开）
        if (bitsPerSec > _targetBitrate * 1.6)
        {
            var next = Math.Max(600_000, (int)(_targetBitrate * 0.75));
            if (_encoder.TryRetargetBitrate(next))
                _targetBitrate = next;
        }
        else if (bitsPerSec < _targetBitrate * 0.45 && _targetBitrate < 16_000_000)
        {
            var next = Math.Min(16_000_000, (int)(_targetBitrate * 1.25));
            if (_encoder.TryRetargetBitrate(next))
                _targetBitrate = next;
        }
    }

    private static EncodedFrame? CaptureJpegFallback(MonitorRect monitor, int jpegQualityTier, int maxEdge)
    {
        var picture = ProjectionDisplayPresets.DescribeQuality(jpegQualityTier);
        var edge = picture.Passthrough ? 0 : Math.Max(maxEdge, 0);
        if (!picture.Passthrough && picture.ExtraLongEdgeCap > 0)
            edge = edge <= 0 ? picture.ExtraLongEdgeCap : Math.Min(edge, picture.ExtraLongEdgeCap);
        var capturedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var frame = ScreenCaptureJpeg.Capture(monitor, picture.EncodeQuality, edge);
        if (frame is not { Jpeg.Length: > 0 }) return null;
        return new EncodedFrame(frame.Value.Jpeg, frame.Value.Width, frame.Value.Height,
            ScreenExtendVideoCodec.Jpeg, capturedAt);
    }

    private static bool SameMonitor(MonitorRect a, MonitorRect b)
        => a.Left == b.Left && a.Top == b.Top && a.Width == b.Width && a.Height == b.Height;

    private static byte[] ScaleBgra(byte[] src, int sw, int sh, int sStride, int dw, int dh)
    {
        var dst = new byte[dw * dh * 4];
        for (var y = 0; y < dh; y++)
        {
            var sy = Math.Min(sh - 1, y * sh / dh);
            for (var x = 0; x < dw; x++)
            {
                var sx = Math.Min(sw - 1, x * sw / dw);
                var si = sy * sStride + sx * 4;
                var di = (y * dw + x) * 4;
                dst[di] = src[si];
                dst[di + 1] = src[si + 1];
                dst[di + 2] = src[si + 2];
                dst[di + 3] = src[si + 3];
            }
        }

        return dst;
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _encoder.Dispose();
            _dxgi.Dispose();
        }
    }
}
