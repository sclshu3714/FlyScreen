using System.Runtime.InteropServices;
using H264Sharp;

namespace FlyScreen.H264;

/// <summary>OpenH264 软解 Annex-B → BGRA32（跨 Win/Linux/Android；Mac 需自备原生库或 VideoToolbox）。</summary>
public sealed class SoftH264Decoder : IDisposable
{
    public readonly record struct Frame(int Width, int Height, byte[] Bgra, int Stride);

    private H264Decoder? _decoder;
    private bool _disposed;
    private readonly object _gate = new();

    private static readonly Lazy<bool> Supported = new(() =>
    {
        if (OperatingSystem.IsMacOS()) return false;
        // Android：H264Sharp/OpenH264 探测与释放会打到已销毁 mutex（SIGABRT），改走平台 MediaCodec。
        if (OperatingSystem.IsAndroid()) return false;
        try
        {
            using var dec = new H264Decoder();
            return dec.Initialize() == 0;
        }
        catch
        {
            return false;
        }
    });

    public static bool IsSupported => Supported.Value;

    public bool Ensure()
    {
        lock (_gate) return EnsureNoLock();
    }

    private bool EnsureNoLock()
    {
        if (_decoder != null) return true;
        try
        {
            var dec = new H264Decoder();
            if (dec.Initialize() != 0)
            {
                dec.Dispose();
                return false;
            }

            _decoder = dec;
            return true;
        }
        catch
        {
            _decoder = null;
            return false;
        }
    }

    public Frame? Decode(ReadOnlySpan<byte> annexB)
    {
        if (annexB.Length == 0) return null;
        lock (_gate)
        {
            if (!EnsureNoLock() || _decoder == null) return null;
            try
            {
                var buf = annexB.ToArray();
                if (!_decoder.Decode(buf, 0, buf.Length, noDelay: true,
                        out var state, out YUVImagePointer yuv))
                    return null;

                if (state is not DecodingState.dsErrorFree and not DecodingState.dsFramePending)
                    return null;
                if (yuv.Width <= 0 || yuv.Height <= 0) return null;
                return Yuv420ToBgra(yuv);
            }
            catch
            {
                try { _decoder?.Dispose(); } catch { /* ignore */ }
                _decoder = null;
                return null;
            }
        }
    }

    private static Frame? Yuv420ToBgra(YUVImagePointer yuv)
    {
        var width = yuv.Width;
        var height = yuv.Height;
        if (yuv.Y == IntPtr.Zero || yuv.U == IntPtr.Zero || yuv.V == IntPtr.Zero)
            return null;

        var strideY = Math.Max(width, yuv.StrideY);
        var strideUv = Math.Max((width + 1) / 2, yuv.StrideUV);
        var stride = width * 4;
        var bgra = new byte[stride * height];

        for (var y = 0; y < height; y++)
        {
            var yRow = yuv.Y + y * strideY;
            var uRow = yuv.U + (y / 2) * strideUv;
            var vRow = yuv.V + (y / 2) * strideUv;
            var dst = y * stride;
            for (var x = 0; x < width; x++)
            {
                var Y = Marshal.ReadByte(yRow, x) - 16;
                var U = Marshal.ReadByte(uRow, x / 2) - 128;
                var V = Marshal.ReadByte(vRow, x / 2) - 128;
                var r = (298 * Y + 409 * V + 128) >> 8;
                var g = (298 * Y - 100 * U - 208 * V + 128) >> 8;
                var b = (298 * Y + 516 * U + 128) >> 8;
                var i = dst + x * 4;
                bgra[i] = (byte)Math.Clamp(b, 0, 255);
                bgra[i + 1] = (byte)Math.Clamp(g, 0, 255);
                bgra[i + 2] = (byte)Math.Clamp(r, 0, 255);
                bgra[i + 3] = 255;
            }
        }

        return new Frame(width, height, bgra, stride);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        lock (_gate)
        {
            try { _decoder?.Dispose(); } catch { /* ignore */ }
            _decoder = null;
        }
    }
}
