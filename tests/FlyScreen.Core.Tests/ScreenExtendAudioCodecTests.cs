using System.Buffers.Binary;
using FlyScreen.Services.Network;
using Xunit;

namespace FlyScreen.Core.Tests;

public class ScreenExtendAudioCodecTests
{
    [Fact]
    public void Roundtrip_keeps_pcm()
    {
        var sid = Guid.NewGuid();
        var pcm = new byte[] { 1, 2, 3, 4, 5, 6 };
        var buf = ScreenExtendAudioCodec.Encode(sid, 48000, 2, 7, pcm);
        Assert.True(ScreenExtendAudioCodec.TryDecode(buf, out var id, out var rate, out var ch, out var seq, out var body));
        Assert.Equal(sid, id);
        Assert.Equal(48000, rate);
        Assert.Equal(2, ch);
        Assert.Equal(7, seq);
        Assert.Equal(pcm, body.ToArray());
        Assert.Equal(0, BinaryPrimitives.ReadInt16LittleEndian(buf.AsSpan(22, 2)));
        Assert.Equal(ScreenExtendAudioCodec.HeaderSize + pcm.Length, buf.Length);
    }

    [Fact]
    public void Timed_header_roundtrips_capture_time()
    {
        var sid = Guid.NewGuid();
        var pcm = new byte[] { 9, 8, 7, 6 };
        const long captured = 1_704_067_200_000;
        var buf = ScreenExtendAudioCodec.Encode(sid, 48000, 2, 3, pcm, captured);
        Assert.Equal(ScreenExtendAudioCodec.TimedHeaderSize + pcm.Length, buf.Length);
        Assert.Equal(ScreenExtendAudioCodec.TimedFlag, BinaryPrimitives.ReadInt16LittleEndian(buf.AsSpan(22, 2)));
        Assert.True(ScreenExtendAudioCodec.TryDecode(buf, out var id, out var rate, out var ch, out var seq,
            out var body, out var time));
        Assert.Equal(sid, id);
        Assert.Equal(48000, rate);
        Assert.Equal(2, ch);
        Assert.Equal(3, seq);
        Assert.Equal(captured, time);
        Assert.Equal(pcm, body.ToArray());
    }

    [Fact]
    public void Duplicate_or_small_rewind_is_stale()
    {
        Assert.False(ScreenExtendAudioCodec.IsStaleOrDuplicate(0, 1));
        Assert.False(ScreenExtendAudioCodec.IsStaleOrDuplicate(7, 8));
        Assert.True(ScreenExtendAudioCodec.IsStaleOrDuplicate(7, 7));
        Assert.True(ScreenExtendAudioCodec.IsStaleOrDuplicate(7, 6));
        Assert.False(ScreenExtendAudioCodec.IsStaleOrDuplicate(50_000, 1));
    }
}
