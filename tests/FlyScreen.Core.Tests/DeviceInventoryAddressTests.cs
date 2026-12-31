using FlyScreen.Models;
using FlyScreen.Services.Network;
using Xunit;

namespace FlyScreen.Core.Tests;

/// <summary>
/// 设备管理地址：握手成功后一律显示 TCP socket 实测地址，
/// 不能沿用「本机宣告网卡猜测值」或「对端自报 / 中继快照」里的 IP。
/// </summary>
public sealed class DeviceInventoryAddressTests
{
    private static PeerPathContext Ctx(
        IReadOnlyDictionary<string, string>? livePeers = null,
        string liveLocal = "",
        params string[] physical)
        => Ctx(livePeers, liveLocal, heardWired: "", heardWireless: "", physical);

    private static PeerPathContext Ctx(
        IReadOnlyDictionary<string, string>? livePeers,
        string liveLocal,
        string heardWired,
        string heardWireless,
        params string[] physical)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var n in physical) set.Add(n);
        return new PeerPathContext
        {
            PhysicalLanPeers = set,
            VirtualOverlayPeers = new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            LocallyHeardEpochs = new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            LivePeerAddresses = livePeers ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
            LiveLocalAddress = liveLocal,
            HeardLocalWired = heardWired,
            HeardLocalWireless = heardWireless
        };
    }

    private static DiscoveredPeer Peer(string name, string ip, int port = 15155, int origin = DiscoveryOrigin.Lan)
        => new()
        {
            MachineName = name,
            Ip = ip,
            ObservedIp = ip,
            TcpPort = port,
            Origin = origin
        };

    private static List<DeviceInventoryItem> Build(
        IEnumerable<DiscoveredPeer> peers,
        PeerPathContext ctx,
        string localDisplayIp)
        => DeviceInventoryBuilder.Build(
            peers,
            slots: [],
            endpoints: [],
            bindings: [],
            localMachineName: "THIS-PC",
            projectingPeerNames: null,
            localDisplayIp: localDisplayIp,
            pathContext: ctx);

    [Fact]
    public void Local_machine_address_uses_socket_local_endpoint()
    {
        // 真实现场：宣告网卡挑到虚拟口 199.199.199.101，实际连接用的是 10.10.1.15
        var ctx = Ctx(liveLocal: "10.10.1.15");
        var rows = Build([Peer("PC-A", "10.10.1.37")], ctx, "199.199.199.101");

        var self = rows.Single(r => r.IsLocalMachine);
        Assert.Equal("10.10.1.15:15155", self.Address);
        Assert.Contains("10.10.1.15:15155", self.AddressDisplay);
        Assert.DoesNotContain("199.199.199.101", self.AddressDisplay);
    }

    [Fact]
    public void Local_machine_row_shows_live_lan_address_not_dash()
    {
        var wired = NicService.LocalMediumIpv4s().Wired;
        if (string.IsNullOrWhiteSpace(wired))
            return;

        var ctx = Ctx(
            livePeers: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["PC-A"] = "10.10.1.15"
            },
            liveLocal: wired,
            physical: "PC-A");
        var rows = Build([Peer("PC-A", "10.10.1.15")], ctx, "199.199.199.7");
        var self = rows.Single(r => r.IsLocalMachine);
        Assert.Contains(wired + ":15155", self.AddressDisplay);
        Assert.DoesNotContain("—", self.ChannelRows.Select(r => r.AddressDisplay));
        var peer = rows.Single(r => r.Name == "PC-A");
        Assert.Equal(DeviceInventoryItem.KindLocal, peer.Kind);
        Assert.DoesNotContain("来自远程", peer.StatusText);
    }

    [Fact]
    public void Local_machine_display_uses_nic_that_received_discovery()
    {
        // 宣告值即便落到虚拟口，本机当前地址仍取发现收包口的单播 IP
        var wired = NicService.ListUsableIpv4Nics()
            .FirstOrDefault(n => NicService.MediumOfNic(n) == NicService.LocalMedium.Wired);
        if (wired is null || string.IsNullOrWhiteSpace(wired.IPv4))
            return;

        var ctx = Ctx(livePeers: null, liveLocal: "", heardWired: wired.IPv4, heardWireless: "");
        var rows = Build([Peer("PC-A", "10.10.1.37")], ctx, "199.199.199.7");
        var self = rows.Single(r => r.IsLocalMachine);
        Assert.Equal(wired.IPv4 + ":15155", self.Address);
        Assert.Contains(wired.IPv4 + ":15155", self.AddressDisplay);
        Assert.DoesNotContain("199.199.199.7", self.AddressDisplay);
        var wiredRow = self.ChannelRows.FirstOrDefault(r =>
            r.AddressDisplay.Contains(wired.IPv4, StringComparison.Ordinal));
        Assert.NotNull(wiredRow);
    }

    [Fact]
    public void Peer_address_uses_socket_remote_endpoint_over_announced_ip()
    {
        // 对端自报 192.168.31.114（它自己的虚拟/旧网卡），socket 实测是 10.10.1.37
        var ctx = Ctx(
            livePeers: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["PC-A"] = "10.10.1.37"
            },
            liveLocal: "10.10.1.15",
            physical: "PC-A");

        var rows = Build([Peer("PC-A", "192.168.31.114")], ctx, "199.199.199.101");

        var peer = rows.Single(r => r.Name == "PC-A");
        Assert.Equal(DeviceInventoryItem.KindLocal, peer.Kind);
        Assert.Equal("10.10.1.37:15155", peer.Address);
    }

    [Fact]
    public void Service_peer_address_uses_socket_remote_endpoint()
    {
        var ctx = Ctx(
            livePeers: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Home-PC"] = "192.168.31.114"
            },
            liveLocal: "192.168.31.75");

        var rows = Build(
            [Peer("Home-PC", "10.8.0.9", origin: DiscoveryOrigin.Remote)],
            ctx,
            "192.168.31.75");

        var peer = rows.Single(r => r.Name == "Home-PC");
        Assert.Equal(DeviceInventoryItem.KindRemote, peer.Kind);
        Assert.Equal("192.168.31.114:15155", peer.Address);
    }

    [Fact]
    public void Without_measured_addresses_display_falls_back_to_announced_values()
    {
        // 没有链路（未握手）时：对端按宣告值显示；本机绝不照抄不是自己网卡的地址
        var ctx = Ctx(physical: "PC-A");
        var rows = Build([Peer("PC-A", "192.168.31.114")], ctx, "199.199.199.101");

        Assert.Equal("192.168.31.114:15155", rows.Single(r => r.Name == "PC-A").Address);
        if (NicService.PickBestUsableNic() is not null)
            Assert.DoesNotContain("199.199.199.101", rows.Single(r => r.IsLocalMachine).Address);
    }

    [Fact]
    public void Slot_identity_keeps_one_row_and_drops_relay_endpoint_address()
    {
        // 真实现场：本机局域网设备被中继节点代注册，服务快照给的地址是信令端点 172.16.2.84，
        // 槽位已按 dev:{id} 绑定，链路实测地址 10.10.1.16 —— 只能出一行，地址必须是实测值。
        const string devId = "dev:138df565e9cf46878090dddfc5b74e79";
        var ctx = new PeerPathContext
        {
            PhysicalLanPeers = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "PC-B" },
            VirtualOverlayPeers = new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            LocallyHeardEpochs = new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            LivePeerAddresses = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                [devId] = "10.10.1.16"
            },
            LiveLocalAddress = "10.10.1.15"
        };
        var slots = new List<MachineSlot>
        {
            new() { Name = "PC-B", DeviceId = devId, Index = 0, Enabled = true },
            new() { Name = "THIS-PC", IsLocal = true, Index = 1, Enabled = true }
        };
        var endpoints = new List<ConnectionEndpoint>
        {
            new()
            {
                Kind = ConnectionEndpoint.KindRelay,
                Address = "172.16.2.84:8443",
                State = ConnectionEndpoint.StateConnected
            }
        };

        var rows = DeviceInventoryBuilder.Build(
            [Peer("PC-B", "172.16.2.84")],
            slots,
            endpoints,
            [],
            localMachineName: "THIS-PC",
            projectingPeerNames: null,
            localDisplayIp: "199.199.199.101",
            pathContext: ctx);

        var row = Assert.Single(rows, r => r.Name == "PC-B");
        Assert.Equal(devId, row.Id);
        Assert.Equal(DeviceInventoryItem.KindLocal, row.Kind);
        Assert.Equal("10.10.1.16:15155", row.Address);
    }

    [Fact]
    public void Same_name_devices_keep_two_rows_and_hint_ip()
    {
        // 同名同 IP 也必须各占一行：靠设备 Id 区分，名称不变，仅在名称下给 IP 小字
        var ctx = Ctx(physical: "PC-A");
        var peers = new[]
        {
            new DiscoveredPeer
            {
                MachineName = "PC-A", DeviceId = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",
                Ip = "10.10.1.21", ObservedIp = "10.10.1.21", TcpPort = 15155, Origin = DiscoveryOrigin.Lan
            },
            new DiscoveredPeer
            {
                MachineName = "PC-A", DeviceId = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb",
                Ip = "10.10.1.22", ObservedIp = "10.10.1.22", TcpPort = 15155, Origin = DiscoveryOrigin.Lan
            }
        };

        var rows = DeviceInventoryBuilder.Build(
            peers, [], [], [],
            localMachineName: "THIS-PC",
            projectingPeerNames: null,
            localDisplayIp: "10.10.1.15",
            pathContext: ctx);

        var same = rows.Where(r => r.Name == "PC-A").ToList();
        Assert.Equal(2, same.Count);
        Assert.All(same, r => Assert.Equal("PC-A", r.Name));
        Assert.Equal(new[] { "10.10.1.21", "10.10.1.22" },
            same.Select(r => r.NameHint).OrderBy(x => x, StringComparer.Ordinal).ToArray());
    }
}
