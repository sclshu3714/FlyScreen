namespace FlyScreen.H264;

/// <summary>跨端编码门面：Mac 用 VideoToolbox，其余优先 OpenH264。</summary>
public sealed class PlatformH264Encoder : IDisposable
{
    private SoftH264Encoder? _soft;
    private VtH264Encoder? _vt;
    private bool _useVt;
    private bool _disposed;

    public static bool IsSupported => H264Availability.CanEncode;

    public int Width => _useVt ? (_vt?.Width ?? 0) : (_soft?.Width ?? 0);
    public int Height => _useVt ? (_vt?.Height ?? 0) : (_soft?.Height ?? 0);
    public bool IsOpen => _useVt ? (_vt?.IsOpen ?? false) : (_soft?.IsOpen ?? false);

    public static int SuggestBitrate(int width, int height, int fps, int jpegQualityTier)
        => SoftH264Encoder.SuggestBitrate(width, height, fps, jpegQualityTier);

    public bool TryOpen(int width, int height, int fps, int bitrate)
    {
        Close();
        if (H264Availability.PreferVideoToolboxEncode)
        {
            _vt = new VtH264Encoder();
            if (_vt.TryOpen(width, height, fps, bitrate))
            {
                _useVt = true;
                return true;
            }

            _vt.Dispose();
            _vt = null;
        }

        if (!SoftH264Encoder.IsSupported) return false;
        _soft = new SoftH264Encoder();
        if (!_soft.TryOpen(width, height, fps, bitrate))
        {
            _soft.Dispose();
            _soft = null;
            return false;
        }

        _useVt = false;
        return true;
    }

    public void TryRetargetBitrate(int bitrate)
    {
        if (_useVt) _vt?.TryRetargetBitrate(bitrate);
        else _soft?.TryRetargetBitrate(bitrate);
    }

    public void ForceKeyFrame()
    {
        if (_useVt) _vt?.ForceKeyFrame();
        else _soft?.ForceKeyFrame();
    }

    public byte[]? EncodeBgra(ReadOnlySpan<byte> bgra, int width, int height, int stride, bool isRgba = false)
    {
        if (_useVt)
            return _vt?.EncodeBgra(bgra, width, height, stride);
        return _soft?.EncodeBgra(bgra, width, height, stride, isRgba);
    }

    private void Close()
    {
        _soft?.Dispose();
        _vt?.Dispose();
        _soft = null;
        _vt = null;
        _useVt = false;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Close();
    }
}
