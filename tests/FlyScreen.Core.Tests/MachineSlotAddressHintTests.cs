using System.Collections.Generic;
using FlyScreen.Models;
using Xunit;

namespace FlyScreen.Core.Tests;

/// <summary>
/// 布局卡片「同名机器小字 IP」：只有同名多台时才显示，取各自的实测地址，用于区分是哪一台。
/// </summary>
public sealed class MachineSlotAddressHintTests
{
    private static MachineSlot Slot(int index, string name, string ip, bool isLocal = false)
        => new() { Index = index, Name = name, DeviceId = name.Length == 0 ? "" : $"dev:{index:x}", ResolvedIp = ip, IsLocal = isLocal };

    [Fact]
    public void SyncAddressHints_ShowsHostOnlyForSameNameGroup()
    {
        var slots = new List<MachineSlot>
        {
            Slot(0, "PC-A", "192.168.31.10:15155"),
            Slot(1, "PC-A", "192.168.31.20:15155"),
            Slot(2, "PC-B", "192.168.31.30:15155")
        };

        MachineSlot.SyncAddressHints(slots);

        Assert.Equal("192.168.31.10", slots[0].AddressHint);
        Assert.Equal("192.168.31.20", slots[1].AddressHint);
        Assert.Equal("", slots[2].AddressHint);
        Assert.True(slots[0].HasAddressHint);
        Assert.False(slots[2].HasAddressHint);
    }

    [Fact]
    public void SyncAddressHints_ClearsLocalAndEmptySlots()
    {
        var slots = new List<MachineSlot>
        {
            Slot(0, "PC-A", "192.168.31.10", isLocal: true),
            Slot(1, "PC-A", "192.168.31.20"),
            Slot(2, "PC-A", "192.168.31.30"),
            Slot(3, "", "")
        };

        MachineSlot.SyncAddressHints(slots);

        Assert.Equal("", slots[0].AddressHint);
        Assert.Equal("192.168.31.20", slots[1].AddressHint);
        Assert.Equal("192.168.31.30", slots[2].AddressHint);
        Assert.Equal("", slots[3].AddressHint);
    }

    [Theory]
    [InlineData("192.168.31.10:15155", "192.168.31.10")]
    [InlineData("[fe80::1]:15155", "fe80::1")]
    [InlineData("fe80::1", "fe80::1")]
    [InlineData("—", "")]
    [InlineData("", "")]
    public void HostOf_StripsBracketsAndPort(string input, string expected)
        => Assert.Equal(expected, MachineSlot.HostOf(input));
}
