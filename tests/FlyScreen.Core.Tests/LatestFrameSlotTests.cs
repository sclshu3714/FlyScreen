using FlyScreen.Services.Network;
using FlyScreen.Services.ScreenExtend;
using Xunit;

namespace FlyScreen.Core.Tests;

public class LatestFrameSlotTests
{
    [Fact]
    public void Second_offer_before_take_does_not_schedule_again()
    {
        var slot = new LatestFrameSlot();
        var first = new byte[] { 1 };
        var second = new byte[] { 2 };

        Assert.True(slot.Offer(first, 2, 2));
        Assert.False(slot.Offer(second, 3, 3));

        Assert.True(slot.TryTake(out var jpeg, out var w, out var h, out var gen));
        Assert.Equal(second, jpeg);
        Assert.Equal(3, w);
        Assert.Equal(3, h);
        Assert.True(slot.IsCurrent(gen));
    }

    [Fact]
    public void Newer_offer_invalidates_the_frame_being_decoded()
    {
        var slot = new LatestFrameSlot();
        Assert.True(slot.Offer(new byte[] { 1 }, 8, 8));
        Assert.True(slot.TryTake(out _, out _, out _, out var gen));

        Assert.True(slot.Offer(new byte[] { 2 }, 8, 8));
        Assert.False(slot.IsCurrent(gen));
    }

    [Fact]
    public void HasPending_tracks_the_slot()
    {
        var slot = new LatestFrameSlot();
        Assert.False(slot.HasPending);
        Assert.True(slot.Offer(new byte[] { 1 }, 4, 4));
        Assert.True(slot.HasPending);
        Assert.True(slot.TryTake(out _, out _, out _, out _));
        Assert.False(slot.HasPending);
    }

    [Fact]
    public void Clear_drops_pending_and_invalidates_inflight()
    {
        var slot = new LatestFrameSlot();
        Assert.True(slot.Offer(new byte[] { 1 }, 8, 8));
        Assert.True(slot.TryTake(out _, out _, out _, out var gen));
        Assert.True(slot.Offer(new byte[] { 2 }, 8, 8));

        slot.Clear();

        Assert.False(slot.TryTake(out _, out _, out _, out _));
        Assert.False(slot.IsCurrent(gen));
    }

    [Fact]
    public void Pending_h264_keyframe_is_not_replaced_by_later_p_frame()
    {
        var slot = new LatestFrameSlot();
        var idr = new byte[] { 0, 0, 0, 1, 0x67, 0x42, 0, 0, 0, 1, 0x65, 0x88 };
        var p = new byte[] { 0, 0, 0, 1, 0x41, 0x9A, 0x00 };

        Assert.True(slot.Offer(idr, 1920, 1200, codec: ScreenExtendVideoCodec.H264));
        Assert.False(slot.Offer(p, 1920, 1200, codec: ScreenExtendVideoCodec.H264));

        Assert.True(slot.TryTake(out var body, out var w, out var h, out _, out _, out _, out var codec));
        Assert.Equal(idr, body);
        Assert.Equal(1920, w);
        Assert.Equal(1200, h);
        Assert.Equal(ScreenExtendVideoCodec.H264, codec);
    }

    [Fact]
    public void Newer_h264_keyframe_replaces_pending_p_frame()
    {
        var slot = new LatestFrameSlot();
        var p = new byte[] { 0, 0, 0, 1, 0x41, 0x9A, 0x00 };
        var idr = new byte[] { 0, 0, 0, 1, 0x65, 0x88 };

        Assert.True(slot.Offer(p, 1280, 720, codec: ScreenExtendVideoCodec.H264));
        Assert.False(slot.Offer(idr, 1280, 720, codec: ScreenExtendVideoCodec.H264));

        Assert.True(slot.TryTake(out var body, out _, out _, out _));
        Assert.Equal(idr, body);
    }

    [Fact]
    public void H264_key_access_unit_detects_sps_and_idr()
    {
        Assert.True(ScreenExtendFrameCodec.IsH264KeyAccessUnit(new byte[] { 0, 0, 0, 1, 0x67, 0x42 }));
        Assert.True(ScreenExtendFrameCodec.IsH264KeyAccessUnit(new byte[] { 0, 0, 1, 0x65, 0x88 }));
        Assert.False(ScreenExtendFrameCodec.IsH264KeyAccessUnit(new byte[] { 0, 0, 0, 1, 0x41, 0x9A }));
        Assert.False(ScreenExtendFrameCodec.IsH264KeyAccessUnit(new byte[] { 0, 0, 0, 1, 0x09, 0x30 }));
    }

    [Fact]
    public void Unsent_h264_keyframe_is_kept_when_p_frame_arrives()
    {
        var sid = Guid.NewGuid();
        var idr = ScreenExtendFrameCodec.Encode(sid, 1920, 1200, 1,
            new byte[] { 0, 0, 0, 1, 0x67, 0x42, 0, 0, 0, 1, 0x65, 0x88 },
            1, ScreenExtendVideoCodec.H264);
        var p = ScreenExtendFrameCodec.Encode(sid, 1920, 1200, 2,
            new byte[] { 0, 0, 0, 1, 0x41, 0x9A, 0x00 },
            2, ScreenExtendVideoCodec.H264);
        var nextKey = ScreenExtendFrameCodec.Encode(sid, 1920, 1200, 3,
            new byte[] { 0, 0, 0, 1, 0x65, 0x99 },
            3, ScreenExtendVideoCodec.H264);

        Assert.True(ScreenExtendFrameCodec.ShouldKeepUnsentH264KeyFrame(idr, p));
        Assert.False(ScreenExtendFrameCodec.ShouldKeepUnsentH264KeyFrame(p, idr));
        Assert.False(ScreenExtendFrameCodec.ShouldKeepUnsentH264KeyFrame(idr, nextKey));
    }
}
