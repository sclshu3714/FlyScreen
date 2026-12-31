using System.Buffers.Binary;

namespace FlyScreen.Services.ScreenExtend;

/// <summary>浏览器观看通道的二进制帧。文本帧仍用 JSON。</summary>
public static class BrowserProjectionWire
{
    public const byte KindJpeg = 1;
    public const byte KindH264 = 2;
    public const byte KindAudio = 3;
    public const int HeaderSize = 24;

    public static byte[] Pack(byte kind, bool keyframe, int width, int height,
        int sampleRate, int channels, long timestampMs, ReadOnlySpan<byte> payload)
    {
        var buf = new byte[HeaderSize + payload.Length];
        buf[0] = (byte)'F';
        buf[1] = (byte)'S';
        buf[2] = (byte)'V';
        buf[3] = (byte)'1';
        buf[4] = kind;
        buf[5] = keyframe ? (byte)1 : (byte)0;
        BinaryPrimitives.WriteUInt16LittleEndian(buf.AsSpan(6), (ushort)Math.Clamp(width, 0, ushort.MaxValue));
        BinaryPrimitives.WriteUInt16LittleEndian(buf.AsSpan(8), (ushort)Math.Clamp(height, 0, ushort.MaxValue));
        BinaryPrimitives.WriteInt32LittleEndian(buf.AsSpan(10), sampleRate);
        buf[14] = (byte)Math.Clamp(channels, 0, 255);
        buf[15] = 0;
        BinaryPrimitives.WriteInt64LittleEndian(buf.AsSpan(16), timestampMs);
        payload.CopyTo(buf.AsSpan(HeaderSize));
        return buf;
    }

    public static bool TryUnpack(ReadOnlySpan<byte> buf, out byte kind, out bool keyframe,
        out int width, out int height, out int sampleRate, out int channels,
        out long timestampMs, out ReadOnlySpan<byte> payload)
    {
        kind = 0;
        keyframe = false;
        width = height = sampleRate = channels = 0;
        timestampMs = 0;
        payload = default;
        if (buf.Length < HeaderSize) return false;
        if (buf[0] != 'F' || buf[1] != 'S' || buf[2] != 'V' || buf[3] != '1') return false;
        kind = buf[4];
        keyframe = (buf[5] & 1) != 0;
        width = BinaryPrimitives.ReadUInt16LittleEndian(buf.Slice(6));
        height = BinaryPrimitives.ReadUInt16LittleEndian(buf.Slice(8));
        sampleRate = BinaryPrimitives.ReadInt32LittleEndian(buf.Slice(10));
        channels = buf[14];
        timestampMs = BinaryPrimitives.ReadInt64LittleEndian(buf.Slice(16));
        payload = buf.Slice(HeaderSize);
        return true;
    }
}
