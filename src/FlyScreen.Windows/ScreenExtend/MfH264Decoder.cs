using System.Runtime.InteropServices;
using H264Sharp;

namespace FlyScreen.ScreenExtend;

/// <summary>OpenH264（H264Sharp）解码 Annex-B → BGRA32。MF 硬解在本机 D3D-aware 路径不可靠，改软解保底。</summary>
public sealed class MfH264Decoder : IDisposable
{
    public readonly record struct Frame(int Width, int Height, byte[] Bgra, int Stride);

    private H264Decoder? _decoder;
    private bool _disposed;
    private readonly object _gate = new();

    public bool IsOpen
    {
        get
        {
            lock (_gate) return _decoder != null;
        }
    }

    public bool Ensure(int width, int height)
    {
        lock (_gate)
            return Ensure_NoLock();
    }

    private bool Ensure_NoLock()
    {
        if (_decoder != null) return true;
        try
        {
            var dec = new H264Decoder();
            var rc = dec.Initialize();
            if (rc != 0)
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

    public Frame? Decode(ReadOnlySpan<byte> annexB, int width, int height)
    {
        if (annexB.Length == 0) return null;
        lock (_gate)
        {
            if (!Ensure_NoLock() || _decoder == null)
                return null;

            try
            {
                var buf = annexB.ToArray();
                if (!_decoder.Decode(buf, 0, buf.Length, noDelay: true,
                        out var state, out YUVImagePointer yuv))
                    return null;

                if (state is not DecodingState.dsErrorFree and not DecodingState.dsFramePending)
                    return null;

                if (yuv.Width <= 0 || yuv.Height <= 0)
                    return null;

                return Yuv420ToBgra(yuv);
            }
            catch
            {
                // 解码器状态坏了则重建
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
