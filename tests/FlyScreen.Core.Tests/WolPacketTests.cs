using System.Net;
using FlyScreen.Models;
using FlyScreen.Services.Network.Wol;
using Xunit;

namespace FlyScreen.Core.Tests;

/// <summary>
/// WOL 基础能力：魔术包字节布局、MAC 解析容错、投递目标折算、历史设备缓存与唤醒目标解析。
/// 全部为纯函数/纯模型，不触碰真实网络。
/// </summary>
public class WolPacketTests
{
    [Fact]
    public void Packet_Is_102_Bytes_With_FF_Header_And_16_Repeats()
    {
        var packet = MagicPacket.Build(Convert.FromHexString("AABBCCDDEEFF"));

        Assert.Equal(102, packet.Length);
        Assert.Equal(MagicPacket.Length, packet.Length);
        Assert.Equal(new byte[] { 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF }, packet[..6]);
        for (var i = 0; i < MagicPacket.MacRepeatCount; i++)
            Assert.Equal(Convert.FromHexString("AABBCCDDEEFF"), packet.AsSpan(6 + i * 6, 6).ToArray());
        Assert.True(MagicPacket.IsValid(packet));
        Assert.Equal("AA-BB-CC-DD-EE-FF", MagicPacket.ExtractMac(packet));
    }

    [Theory]
    [InlineData("AA-BB-CC-DD-EE-FF")]
    [InlineData("aa:bb:cc:dd:ee:ff")]
    [InlineData("aabb.ccdd.eeff")]
    [InlineData("AABBCCDDEEFF")]
    [InlineData("  aa-bb-cc-dd-ee-ff  ")]
    public void Mac_Formats_Are_Accepted_And_Normalized(string text)
        => Assert.Equal("AA-BB-CC-DD-EE-FF", MagicPacket.Normalize(text));

    [Theory]
    [InlineData("")]
    [InlineData("AA-BB-CC-DD-EE")]
    [InlineData("AA-BB-CC-DD-EE-FF-00")]
    [InlineData("GG-BB-CC-DD-EE-FF")]
    [InlineData("00-00-00-00-00-00")]
    [InlineData("01-00-5E-00-00-01")] // 组播位
    public void Invalid_Mac_Is_Rejected(string text)
    {
        Assert.Null(MagicPacket.Normalize(text));
        Assert.False(MagicPacket.TryBuild(text, out _));
    }

    [Fact]
    public void IsValid_Rejects_Wrong_Length_And_Inconsistent_Repeats()
    {
        Assert.False(MagicPacket.IsValid(new byte[101]));

        var packet = MagicPacket.Build(Convert.FromHexString("AABBCCDDEEFF"));
        packet[^1] ^= 0xFF;
        Assert.False(MagicPacket.IsValid(packet));
    }

    [Fact]
    public void NormalizeMacs_Deduplicates_And_Drops_Invalid()
    {
        var macs = WolSender.NormalizeMacs(
            ["aa-bb-cc-dd-ee-ff", "AA:BB:CC:DD:EE:FF", "bad", "12-22-33-44-55-66"]);

        Assert.Equal(new[] { "AA-BB-CC-DD-EE-FF", "12-22-33-44-55-66" }, macs);
    }
}

public class WolTargetTests
{
    [Theory]
    [InlineData("192.168.31.20", 24, "192.168.31.255")]
    [InlineData("192.168.31.20", null, "192.168.31.255")]
    [InlineData("10.1.2.3", 16, "10.1.255.255")]
    [InlineData("172.16.5.9", 12, "172.31.255.255")]
    [InlineData("192.168.1.130", 25, "192.168.1.255")]
    public void SubnetBroadcast_Follows_Prefix(string ipv4, int? prefix, string expected)
        => Assert.Equal(IPAddress.Parse(expected), WolSender.SubnetBroadcast(ipv4, prefix));

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("::1")]
    public void SubnetBroadcast_Returns_Null_On_Unusable_Input(string ipv4)
        => Assert.Null(WolSender.SubnetBroadcast(ipv4, 24));

    [Theory]
    [InlineData("192.168.31.100", "192.168.31.100")]
    [InlineData("192.168.31.100:8443", "192.168.31.100")]
    [InlineData("ws://192.168.31.100:8443", "192.168.31.100")]
    [InlineData("wss://10.0.0.8/ws", "10.0.0.8")]
    public void ResolveUnicast_Extracts_Host(string address, string expected)
        => Assert.Equal(IPAddress.Parse(expected), WolSender.ResolveUnicast(address));

    [Theory]
    [InlineData("")]
    [InlineData("myhost:8443")]
    [InlineData("ws://myhost:8443")]
    [InlineData("[::1]:15155")]
    public void ResolveUnicast_Ignores_NonIpv4(string address)
        => Assert.Null(WolSender.ResolveUnicast(address));

    [Fact]
    public void BuildTargets_Adds_Broadcast_Subnet_And_Unicast_For_Each_Port()
    {
        var targets = WolSender.BuildTargets(
            [new FlyScreen.Services.Network.Relay.RelayNicDescriptor { Ipv4 = "192.168.31.20", Prefix = 24 }],
            "192.168.31.100",
            [9, 7]);

        var addresses = targets.Select(t => t.Address.ToString()).Distinct().ToList();
        Assert.Contains("255.255.255.255", addresses);
        Assert.Contains("192.168.31.255", addresses);
        Assert.Contains("192.168.31.100", addresses);
        Assert.Equal(3 * 2, targets.Count);
    }

    [Fact]
    public void BuildTargets_Skips_Overlay_Nic_Broadcast()
    {
        var targets = WolSender.BuildTargets(
            [
                new FlyScreen.Services.Network.Relay.RelayNicDescriptor
                {
                    Kind = "physical", Ipv4 = "192.168.31.20", Prefix = 24
                },
                new FlyScreen.Services.Network.Relay.RelayNicDescriptor
                {
                    Kind = "overlay", Overlay = true, Provider = "oray",
                    Ipv4 = "172.16.8.20", Prefix = 24
                }
            ],
            unicastHost: null,
            [9]);

        var addresses = targets.Select(t => t.Address.ToString()).Distinct().ToList();
        Assert.Contains("192.168.31.255", addresses);
        Assert.DoesNotContain("172.16.8.255", addresses);
    }

    [Fact]
    public void SelectLanNics_Drops_Overlay_And_Vpn()
    {
        var lan = WolSender.SelectLanNics(
        [
            new FlyScreen.Services.Network.Relay.RelayNicDescriptor
            {
                Kind = "wifi", Ipv4 = "192.168.31.30", Prefix = 24
            },
            new FlyScreen.Services.Network.Relay.RelayNicDescriptor
            {
                Kind = "overlay", Overlay = true, Ipv4 = "172.16.8.30", Prefix = 24
            },
            new FlyScreen.Services.Network.Relay.RelayNicDescriptor
            {
                Kind = "vpn", Ipv4 = "10.8.0.2", Prefix = 24
            }
        ]);

        Assert.Single(lan);
        Assert.Equal("192.168.31.30", lan[0].Ipv4);
    }
}

public class WolEndpointCacheTests
{
    [Fact]
    public void Remote_CanWake_Requires_Mac()
    {
        var ep = new ConnectionEndpoint { Kind = ConnectionEndpoint.KindRemote, Address = "192.168.31.40" };
        Assert.False(ep.CanWake);

        ep.Mac = "aa-bb-cc-dd-ee-ff";
        Assert.True(ep.CanWake);
        Assert.Equal("AA-BB-CC-DD-EE-FF", ep.Mac);
        Assert.True(ep.ShowWakeAction);

        ep.Mac = "not-a-mac";
        Assert.False(ep.CanWake);
        Assert.Equal("", ep.Mac);
    }

    [Fact]
    public void RememberDevices_Keeps_Offline_History_And_Merges_By_Name()
    {
        var ep = new ConnectionEndpoint { Kind = ConnectionEndpoint.KindRelay, Address = "192.168.31.100:8443" };
        ep.DiscoveredDevices =
        [
            new RelayDiscoveredDevice { Id = "d1", Name = "WUXUEZHI", Online = true, Macs = ["AA-BB-CC-DD-EE-FF"] }
        ];

        ep.DiscoveredDevices = [];
        ep.ApplyRoomSnapshot([]);
        var known = Assert.Single(ep.KnownDevices);
        Assert.Equal("WUXUEZHI", known.Name);
        Assert.False(known.Online);
        Assert.True(ep.CanWake);

        ep.DiscoveredDevices =
        [
            new RelayDiscoveredDevice
            {
                Id = "d1", Name = "WUXUEZHI", Online = true, Macs = ["aa:bb:cc:dd:ee:ff", "11-22-33-44-55-66"]
            }
        ];

        known = Assert.Single(ep.KnownDevices);
        Assert.True(known.Online);
        Assert.Equal(2, known.Macs.Count);
    }

    [Fact]
    public void ApplyRoomSnapshot_Marks_Absent_Devices_Offline_But_Keeps_History()
    {
        var ep = new ConnectionEndpoint { Kind = ConnectionEndpoint.KindRelay, Address = "192.168.31.100:8443" };
        ep.ApplyRoomSnapshot(
        [
            new RelayDiscoveredDevice
            {
                Id = "cbabfbf11a2541e8a98cbfa58aef5eea",
                Name = "Mi 10",
                Online = true,
                Macs = ["AA-BB-CC-DD-EE-FF"],
                CandidateAddresses = ["192.168.31.80:15155"]
            },
            new RelayDiscoveredDevice { Id = "d-pc", Name = "SCLSHU3714", Online = true }
        ]);

        ep.DiscoveredDevices = [];
        ep.ApplyRoomSnapshot(
        [
            new RelayDiscoveredDevice { Id = "d-pc", Name = "SCLSHU3714", Online = true }
        ]);

        var phone = Assert.Single(ep.KnownDevices, d => d.Name == "Mi 10");
        Assert.False(phone.Online);
        Assert.Equal(["AA-BB-CC-DD-EE-FF"], phone.Macs);
        Assert.Equal(["192.168.31.80:15155"], phone.CandidateAddresses);
        Assert.True(ep.CanWake);
        Assert.True(Assert.Single(ep.KnownDevices, d => d.Name == "SCLSHU3714").Online);
    }

    [Fact]
    public void RememberDevices_Filtered_Lan_List_Does_Not_Offline_Missing_Phones()
    {
        var ep = new ConnectionEndpoint { Kind = ConnectionEndpoint.KindRelay, Address = "192.168.31.100:8443" };
        ep.ApplyRoomSnapshot(
        [
            new RelayDiscoveredDevice { Id = "phone", Name = "Mi 10", Online = true, Macs = ["AA-BB-CC-DD-EE-FF"] },
            new RelayDiscoveredDevice { Id = "pc", Name = "SCLSHU3714", Online = true }
        ]);

        // DiscoveredDevices 会丢掉局域网手机；这不是完整房间快照。
        ep.DiscoveredDevices =
        [
            new RelayDiscoveredDevice { Id = "pc", Name = "SCLSHU3714", Online = true }
        ];

        Assert.True(Assert.Single(ep.KnownDevices, d => d.Name == "Mi 10").Online);
    }

    [Fact]
    public void ResolveWakeTarget_Prefers_Name_Then_Id_Then_Last_Online()
    {
        var ep = new ConnectionEndpoint { Kind = ConnectionEndpoint.KindRelay, Address = "192.168.31.100:8443" };
        ep.DiscoveredDevices =
        [
            new RelayDiscoveredDevice { Id = "d1", Name = "A", Online = false },
            new RelayDiscoveredDevice { Id = "d2", Name = "B", Online = true }
        ];

        Assert.Equal("d2", ep.ResolveWakeTarget("B")!.Id);
        Assert.Equal("d1", ep.ResolveWakeTarget("d1")!.Id);
        Assert.Equal("d2", ep.ResolveWakeTarget(null)!.Id);
        Assert.Null(ep.ResolveWakeTarget("nope"));
    }

    [Fact]
    public void Disabled_Row_Hides_WakeAction()
    {
        var ep = new ConnectionEndpoint { Kind = ConnectionEndpoint.KindDisabled, Address = "192.168.31.40" };
        Assert.False(ep.ShowWakeAction);
        Assert.False(ep.CanWake);
    }
}
