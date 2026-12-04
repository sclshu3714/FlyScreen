namespace FlyScreen.H264;

/// <summary>跨端解码门面：Mac 用 VideoToolbox，其余优先 OpenH264。</summary>
public sealed class PlatformH264Decoder : IDisposable
{
    public readonly record struct Frame(int Width, int Height, byte[] Bgra, int Stride);

    private SoftH264Decoder? _soft;
    private VtH264Decoder? _vt;
    private bool _disposed;

    public static bool IsSupported => H264Availability.CanDecode;

    public Frame? Decode(ReadOnlySpan<byte> annexB)
    {
        if (_disposed || annexB.Length == 0) return null;

        if (H264Availability.PreferVideoToolboxDecode)
        {
            _vt ??= new VtH264Decoder();
            var f = _vt.Decode(annexB);
            return f == null ? null : new Frame(f.Value.Width, f.Value.Height, f.Value.Bgra, f.Value.Stride);
        }

        _soft ??= new SoftH264Decoder();
        var soft = _soft.Decode(annexB);
        return soft == null ? null : new Frame(soft.Value.Width, soft.Value.Height, soft.Value.Bgra, soft.Value.Stride);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _soft?.Dispose();
        _vt?.Dispose();
        _soft = null;
        _vt = null;
    }
}
