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
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var n in physical) set.Add(n);
        return new PeerPathContext
        {
            PhysicalLanPeers = set,
            VirtualOverlayPeers = new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            LocallyHeardEpochs = new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            LivePeerAddresses = livePeers ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
            LiveLocalAddress = liveLocal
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
        // 没有链路（未握手）时不能瞎改：仍按自报/宣告值显示
        var ctx = Ctx(physical: "PC-A");
        var rows = Build([Peer("PC-A", "192.168.31.114")], ctx, "199.199.199.101");

        Assert.Equal("199.199.199.101:15155", rows.Single(r => r.IsLocalMachine).Address);
        Assert.Equal("192.168.31.114:15155", rows.Single(r => r.Name == "PC-A").Address);
    }
}
