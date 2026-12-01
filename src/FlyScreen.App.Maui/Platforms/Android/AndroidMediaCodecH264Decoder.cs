#if ANDROID
using Android.Media;
using Java.Nio;

namespace FlyScreen.AppMaui.Platforms.Android;

/// <summary>Android MediaCodec 软/硬解 Annex-B H.264 → BGRA32（替代崩溃的 OpenH264）。</summary>
public sealed class AndroidMediaCodecH264Decoder : IDisposable
{
    public readonly record struct Frame(int Width, int Height, byte[] Bgra, int Stride);

    private MediaCodec? _codec;
    private byte[]? _sps;
    private byte[]? _pps;
    private int _width;
    private int _height;
    private bool _disposed;
    private readonly object _gate = new();

    public static bool IsSupported
    {
        get
        {
            try
            {
                using var c = MediaCodec.CreateDecoderByType(MediaFormat.MimetypeVideoAvc!);
                return c != null;
            }
            catch
            {
                return false;
            }
        }
    }

    public Frame? Decode(ReadOnlySpan<byte> annexB)
    {
        if (_disposed || annexB.Length == 0) return null;
        lock (_gate)
        {
            try
            {
                if (!ParseAnnexB(annexB, out var sps, out var pps, out var accessUnit))
                    return null;

                if (sps is { Length: > 0 }) _sps = sps;
                if (pps is { Length: > 0 }) _pps = pps;
                if (_sps == null || _pps == null || accessUnit.Length == 0)
                    return null;

                if (_codec == null && !TryConfigure())
                    return null;

                return FeedAndDrain(accessUnit);
            }
            catch
            {
                Reset();
                return null;
            }
        }
    }

    private bool TryConfigure()
    {
        Reset();
        if (_sps == null || _pps == null) return false;
        try
        {
            var codec = MediaCodec.CreateDecoderByType(MediaFormat.MimetypeVideoAvc!);
            if (codec == null) return false;

            // 宽高在首帧输出前可先用占位；csd 决定码流参数
            var format = MediaFormat.CreateVideoFormat(MediaFormat.MimetypeVideoAvc!, 1280, 720);
            format.SetByteBuffer("csd-0", ByteBuffer.Wrap(PrependStartCode(_sps)));
            format.SetByteBuffer("csd-1", ByteBuffer.Wrap(PrependStartCode(_pps)));
            codec.Configure(format, null, null, MediaCodecConfigFlags.None);
            codec.Start();
            _codec = codec;
            return true;
        }
        catch
        {
            Reset();
            return false;
        }
    }

    private Frame? FeedAndDrain(byte[] accessUnit)
    {
        var codec = _codec;
        if (codec == null) return null;

        var inIndex = codec.DequeueInputBuffer(5_000);
        if (inIndex < 0) return null;
        var inBuf = codec.GetInputBuffer(inIndex);
        if (inBuf == null) return null;
        inBuf.Clear();
        inBuf.Put(accessUnit);
        codec.QueueInputBuffer(inIndex, 0, accessUnit.Length, 0, MediaCodecBufferFlags.None);

        var info = new MediaCodec.BufferInfo();
        for (var i = 0; i < 8; i++)
        {
            var outIndex = codec.DequeueOutputBuffer(info, 5_000);
            if (outIndex == (int)MediaCodecInfoState.TryAgainLater)
                return null;
            if (outIndex == (int)MediaCodecInfoState.OutputFormatChanged)
            {
                var fmt = codec.OutputFormat;
                if (fmt != null)
                {
                    _width = fmt.GetInteger(MediaFormat.KeyWidth);
                    _height = fmt.GetInteger(MediaFormat.KeyHeight);
                }

                continue;
            }

            if (outIndex < 0) continue;
            try
            {
                if (info.Size <= 0)
                    return null;
                if (_width <= 0 || _height <= 0)
                {
                    var fmt = codec.OutputFormat;
                    if (fmt != null)
                    {
                        _width = fmt.GetInteger(MediaFormat.KeyWidth);
                        _height = fmt.GetInteger(MediaFormat.KeyHeight);
                    }
                }

                if (_width <= 0 || _height <= 0) return null;
                var outBuf = codec.GetOutputBuffer(outIndex);
                if (outBuf == null) return null;
                var yuv = new byte[info.Size];
                outBuf.Position(info.Offset);
                outBuf.Limit(info.Offset + info.Size);
                outBuf.Get(yuv);
                return Yuv420ToBgra(yuv, _width, _height);
            }
            finally
            {
                codec.ReleaseOutputBuffer(outIndex, render: false);
            }
        }

        return null;
    }

    private static byte[] PrependStartCode(byte[] nal)
    {
        var buf = new byte[nal.Length + 4];
        buf[0] = 0;
        buf[1] = 0;
        buf[2] = 0;
        buf[3] = 1;
        System.Buffer.BlockCopy(nal, 0, buf, 4, nal.Length);
        return buf;
    }

    private static bool ParseAnnexB(
        ReadOnlySpan<byte> data,
        out byte[]? sps,
        out byte[]? pps,
        out byte[] accessUnit)
    {
        sps = null;
        pps = null;
        using var ms = new MemoryStream();
        var i = 0;
        while (i + 3 < data.Length)
        {
            int start;
            if (data[i] == 0 && data[i + 1] == 0 && data[i + 2] == 1)
                start = i + 3;
            else if (i + 4 < data.Length && data[i] == 0 && data[i + 1] == 0
                     && data[i + 2] == 0 && data[i + 3] == 1)
                start = i + 4;
            else
            {
                i++;
                continue;
            }

            var next = start;
            while (next + 3 < data.Length)
            {
                if (data[next] == 0 && data[next + 1] == 0
                    && (data[next + 2] == 1
                        || (next + 4 <= data.Length && data[next + 2] == 0 && data[next + 3] == 1)))
                    break;
                next++;
            }

            if (start < next)
            {
                var nal = data[start..next];
                if (nal.Length > 0)
                {
                    var nalType = nal[0] & 0x1F;
                    if (nalType == 7) sps = nal.ToArray();
                    else if (nalType == 8) pps = nal.ToArray();
                    else
                    {
                        // 解码器输入保持 Annex-B
                        ms.WriteByte(0);
                        ms.WriteByte(0);
                        ms.WriteByte(0);
                        ms.WriteByte(1);
                        ms.Write(nal);
                    }
                }
            }

            i = next;
        }

        accessUnit = ms.ToArray();
        return accessUnit.Length > 0 || sps != null || pps != null;
    }

    /// <summary>常见 NV12 / I420 输出粗转 BGRA；失败则返回 null。</summary>
    private static Frame? Yuv420ToBgra(byte[] yuv, int width, int height)
    {
        if (width <= 0 || height <= 0) return null;
        var frameSize = width * height;
        // NV12: Y + interleaved UV
        if (yuv.Length >= frameSize + frameSize / 2)
        {
            var stride = width * 4;
            var bgra = new byte[stride * height];
            var uvBase = frameSize;
            for (var y = 0; y < height; y++)
            {
                for (var x = 0; x < width; x++)
                {
                    var Y = yuv[y * width + x] - 16;
                    var uvIndex = uvBase + (y / 2) * width + (x & ~1);
                    if (uvIndex + 1 >= yuv.Length) return null;
                    var U = yuv[uvIndex] - 128;
                    var V = yuv[uvIndex + 1] - 128;
                    var r = (298 * Y + 409 * V + 128) >> 8;
                    var g = (298 * Y - 100 * U - 208 * V + 128) >> 8;
                    var b = (298 * Y + 516 * U + 128) >> 8;
                    var di = y * stride + x * 4;
                    bgra[di] = (byte)Math.Clamp(b, 0, 255);
                    bgra[di + 1] = (byte)Math.Clamp(g, 0, 255);
                    bgra[di + 2] = (byte)Math.Clamp(r, 0, 255);
                    bgra[di + 3] = 255;
                }
            }

            return new Frame(width, height, bgra, stride);
        }

        return null;
    }

    private void Reset()
    {
        try { _codec?.Stop(); } catch { /* ignore */ }
        try { _codec?.Release(); } catch { /* ignore */ }
        _codec = null;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        lock (_gate) Reset();
    }
}
#endif
