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
    public void FilterForPeer_preserves_relative_order_not_absolute_index()
    {
        var slots = new[] { "", "A", "", "B" };
        var filtered = LayoutSlotMerge.FilterForPeer(slots, "A", "B");
        Assert.Equal(["A", "B", "", ""], filtered);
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
    public void ApplyRelativeOrder_reorders_shared_subset_keeps_extras()
    {
        // 本机已有 X；对端要求 2 在 1 前 → X 保留，1/2 相对顺序更新
        var local = new[] { "X", "1", "2", "" };
        var remote = new[] { "2", "1", "", "" };
        var result = LayoutSlotMerge.ApplyRelativeOrder(local, remote, keepIfNotInRemote: _ => true);
        Assert.Equal(["X", "2", "1", ""], result);
    }

    [Fact]
    public void ApplyRelativeOrder_drops_unreachable_stale_peers()
    {
        // 1 上误存了不通的 3；收到 [1,2] 后应清掉 3
        var local = new[] { "1", "2", "3", "" };
        var remote = new[] { "1", "2", "", "" };
        var result = LayoutSlotMerge.ApplyRelativeOrder(
            local, remote, keepIfNotInRemote: n => n is "1" or "2");
        Assert.Equal(["1", "2", "", ""], result);
    }

    [Fact]
    public void ApplyRelativeOrder_appends_new_accepted_peer()
    {
        var local = new[] { "1", "", "", "" };
        var remote = new[] { "1", "2", "", "" };
        var result = LayoutSlotMerge.ApplyRelativeOrder(local, remote, keepIfNotInRemote: _ => true);
        Assert.Equal(["1", "2", "", ""], result);
    }

    [Fact]
    public void SameSequence_detects_order_only_change()
    {
        Assert.True(LayoutSlotMerge.SameSet(["A", "B", "", ""], ["B", "A", "", ""]));
        Assert.False(LayoutSlotMerge.SameSequence(["A", "B", "", ""], ["B", "A", "", ""]));
        Assert.True(LayoutSlotMerge.SameSequence(["A", "B", "", ""], ["A", "B", "", ""]));
    }
}
