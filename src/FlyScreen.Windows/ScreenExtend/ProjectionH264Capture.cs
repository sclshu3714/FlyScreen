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
            return CaptureCore(monitor, fps, jpegQualityTier, maxEdge);
        }
    }

    private EncodedFrame? CaptureCore(MonitorRect monitor, int fps, int jpegQualityTier, int maxEdge)
    {
        // 锁屏/UAC 安全桌面：DXGI/用户态抓不到，回落 JPEG 助手
        var useHelper = SecureDesktopState.ShouldUseHelper;
        if (useHelper != _usingHelper)
        {
            _usingHelper = useHelper;
            // 进出安全桌面后旧 DXGI duplication / H.264 会话均失效，必须重建，否则会卡在 UAC 前最后一帧
            _dxgi.Close();
            _encoder.Close();
            SecureDesktopState.Invalidate();
        }

        if (useHelper)
        {
            // 安全桌面 JPEG 路径很重；限 10fps + 降质，把助手 CPU/管道留给键鼠
            var now = Environment.TickCount64;
            if (now < _nextHelperCaptureMs)
                return null;
            _nextHelperCaptureMs = now + 100;
            var helperTier = jpegQualityTier >= 95 ? 70 : Math.Min(jpegQualityTier, 70);
            var helperEdge = maxEdge <= 0 ? 1280 : Math.Min(maxEdge, 1280);
            return CaptureJpegFallback(monitor, helperTier, helperEdge);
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

        var frame = _dxgi.TryCapture(Math.Clamp(1000 / fps, 1, 32));
        if (frame == null)
            return null;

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
            return null;

        AdaptBitrate(annexB.Length, fps);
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
