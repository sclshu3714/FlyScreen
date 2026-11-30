using System.Runtime.InteropServices;
using H264Sharp;

namespace FlyScreen.H264;

/// <summary>OpenH264 软编 BGRA/RGBA → Annex-B。</summary>
public sealed class SoftH264Encoder : IDisposable
{
    private H264Encoder? _encoder;
    private int _width;
    private int _height;
    private int _fps;
    private int _bitrate;
    private bool _disposed;
    private readonly object _gate = new();

    public int Width => _width;
    public int Height => _height;
    public bool IsOpen
    {
        get { lock (_gate) return _encoder != null; }
    }

    private static readonly Lazy<bool> Supported = new(() =>
    {
        if (OperatingSystem.IsMacOS()) return false; // H264Sharp 无 osx 原生库
        // Android：同 Decoder，OpenH264 软编探测会崩；Host 用 MediaCodec。
        if (OperatingSystem.IsAndroid()) return false;
        try
        {
            using var enc = new H264Encoder();
            var rc = enc.Initialize(64, 64, 200_000, 15, ConfigType.CameraCaptureAdvanced);
            return rc == 0;
        }
        catch
        {
            return false;
        }
    });

    public static bool IsSupported => Supported.Value;

    public static int SuggestBitrate(int width, int height, int fps, int jpegQualityTier)
    {
        width = Math.Max(16, width);
        height = Math.Max(16, height);
        fps = Math.Clamp(fps, 1, 120);
        var bpp = jpegQualityTier switch
        {
            100 => 0.15,
            95 => 0.12,
            0 => 0.12,
            70 => 0.08,
            _ => 0.05
        };
        var br = (int)(width * (double)height * fps * bpp);
        return Math.Clamp(br, 400_000, 12_000_000);
    }

    public bool TryOpen(int width, int height, int fps, int bitrate)
    {
        lock (_gate)
        {
            CloseNoLock();
            width &= ~1;
            height &= ~1;
            if (width < 16 || height < 16 || fps <= 0 || bitrate <= 0)
                return false;
            try
            {
                var enc = new H264Encoder();
                var rc = enc.Initialize(width, height, bitrate, fps, ConfigType.CameraCaptureAdvanced);
                if (rc != 0)
                {
                    enc.Dispose();
                    return false;
                }

                _encoder = enc;
                _width = width;
                _height = height;
                _fps = fps;
                _bitrate = bitrate;
                return true;
            }
            catch
            {
                _encoder = null;
                return false;
            }
        }
    }

    public void TryRetargetBitrate(int bitrate)
    {
        lock (_gate)
        {
            if (_encoder == null) return;
            try
            {
                _encoder.SetMaxBitrate(Math.Max(200_000, bitrate));
                _bitrate = bitrate;
            }
            catch { /* ignore */ }
        }
    }

    public void ForceKeyFrame()
    {
        lock (_gate)
        {
            try { _encoder?.ForceIntraFrame(); } catch { /* ignore */ }
        }
    }

    /// <param name="bgraOrRgba">每像素 4 字节；<paramref name="isRgba"/> 为 true 时按 RGBA 解释。</param>
    public byte[]? EncodeBgra(ReadOnlySpan<byte> bgraOrRgba, int width, int height, int stride, bool isRgba = false)
    {
        lock (_gate)
        {
            if (_encoder == null || width != _width || height != _height)
                return null;
            try
            {
                byte[] owned;
                if (!isRgba && stride == width * 4 && bgraOrRgba.Length >= stride * height)
                {
                    owned = bgraOrRgba[..(stride * height)].ToArray();
                }
                else
                {
                    owned = new byte[width * height * 4];
                    for (var y = 0; y < height; y++)
                    {
                        var src = y * stride;
                        var dst = y * width * 4;
                        for (var x = 0; x < width; x++)
                        {
                            var si = src + x * 4;
                            var di = dst + x * 4;
                            if (isRgba)
                            {
                                owned[di] = bgraOrRgba[si + 2];
                                owned[di + 1] = bgraOrRgba[si + 1];
                                owned[di + 2] = bgraOrRgba[si];
                                owned[di + 3] = bgraOrRgba[si + 3];
                            }
                            else
                            {
                                owned[di] = bgraOrRgba[si];
                                owned[di + 1] = bgraOrRgba[si + 1];
                                owned[di + 2] = bgraOrRgba[si + 2];
                                owned[di + 3] = bgraOrRgba[si + 3];
                            }
                        }
                    }
                }

                // H264Sharp ImageFormat.Bgra = B,G,R,A
                var handle = GCHandle.Alloc(owned, GCHandleType.Pinned);
                try
                {
                    var img = new RgbImage(ImageFormat.Bgra, width, height, handle.AddrOfPinnedObject());
                    if (!_encoder.Encode(img, out EncodedData[] frames) || frames == null || frames.Length == 0)
                        return null;
                    return frames.GetAllBytes();
                }
                finally
                {
                    handle.Free();
                }
            }
            catch
            {
                return null;
            }
        }
    }

    private void CloseNoLock()
    {
        try { _encoder?.Dispose(); } catch { /* ignore */ }
        _encoder = null;
        _width = _height = _fps = _bitrate = 0;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        lock (_gate) CloseNoLock();
    }
}
