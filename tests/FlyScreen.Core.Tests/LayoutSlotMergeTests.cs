using FlyScreen.Services.Network;
using Xunit;

namespace FlyScreen.Core.Tests;

public class LayoutSlotMergeTests
{
    [Fact]
    public void FilterForPeer_keeps_only_local_and_peer_order()
    {
        // 星型：1-2-3，向 1 同步时不应带上 3
        var slots = new[] { "DESKTOP-1", "HUB", "Mi10", "" };
        var filtered = LayoutSlotMerge.FilterForPeer(slots, "HUB", "DESKTOP-1");
        Assert.Equal(["DESKTOP-1", "HUB", "", ""], filtered);
    }

    [Fact]
    public void FilterForPeer_keeps_absolute_index_of_kept_names()
    {
        // 被裁掉的名字留空位：对端按同一格位落座，位置不会整体前移
        var slots = new[] { "", "A", "", "B" };
        var filtered = LayoutSlotMerge.FilterForPeer(slots, "A", "B");
        Assert.Equal(["", "A", "", "B"], filtered);
    }

    [Fact]
    public void FilterForPeer_includes_mutually_reachable_third_party()
    {
        var slots = new[] { "A", "B", "C", "" };
        var filtered = LayoutSlotMerge.FilterForPeer(
            slots, "B", "A", includeThirdParty: n => n == "C");
        Assert.Equal(["A", "B", "C", ""], filtered);
    }

    [Fact]
    public void PadTo4_preserves_holes_and_drops_duplicates()
    {
        Assert.Equal(["", "A", "", "B"], LayoutSlotMerge.PadTo4(["", "A", "", "B"]));
        Assert.Equal(["A", "", "B", ""], LayoutSlotMerge.PadTo4(["A", "A", "B"]));
        Assert.Equal(["A", "", "", ""], LayoutSlotMerge.PadTo4(["A"]));
    }

    [Fact]
    public void ApplyAbsoluteOrder_follows_remote_slot_positions()
    {
        // 2x2 实测复现：本机 [SCLSHU, Mi10, DESKTOP, ""]，对端权威 [SCLSHU, "", DESKTOP, ""]
        // DESKTOP 必须留在索引 2（左下），Mi 10 填空位而不是把 DESKTOP 顶到右上方
        var local = new[] { "SCLSHU", "Mi10", "DESKTOP", "" };
        var remote = new[] { "SCLSHU", "", "DESKTOP", "" };
        var result = LayoutSlotMerge.ApplyAbsoluteOrder(local, remote, keepIfNotInRemote: _ => true);
        Assert.Equal(["SCLSHU", "Mi10", "DESKTOP", ""], result);
        Assert.Equal("DESKTOP", result[2]);
    }

    [Fact]
    public void ApplyAbsoluteOrder_drops_unreachable_stale_peers()
    {
        // 1 上误存了不通的 3；收到 [1,2] 后应清掉 3
        var local = new[] { "1", "2", "3", "" };
        var remote = new[] { "1", "2", "", "" };
        var result = LayoutSlotMerge.ApplyAbsoluteOrder(
            local, remote, keepIfNotInRemote: n => n is "1" or "2");
        Assert.Equal(["1", "2", "", ""], result);
    }

    [Fact]
    public void ApplyAbsoluteOrder_appends_new_accepted_peer()
    {
        var local = new[] { "1", "", "", "" };
        var remote = new[] { "1", "2", "", "" };
        var result = LayoutSlotMerge.ApplyAbsoluteOrder(local, remote, keepIfNotInRemote: _ => true);
        Assert.Equal(["1", "2", "", ""], result);
    }

    [Fact]
    public void SameSequence_detects_order_only_change()
    {
        Assert.True(LayoutSlotMerge.SameSet(["A", "B", "", ""], ["B", "A", "", ""]));
        Assert.False(LayoutSlotMerge.SameSequence(["A", "B", "", ""], ["B", "A", "", ""]));
        Assert.True(LayoutSlotMerge.SameSequence(["A", "B", "", ""], ["A", "B", "", ""]));
    }

    [Fact]
    public void SameSlots_treats_hole_shift_as_change()
    {
        Assert.True(LayoutSlotMerge.SameSlots(["A", "", "B", ""], ["A", "", "B", ""]));
        Assert.False(LayoutSlotMerge.SameSlots(["A", "B", "", ""], ["A", "", "B", ""]));
    }
}
