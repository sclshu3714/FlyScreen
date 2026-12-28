using FlyScreen.Services.Network;
using Xunit;

namespace FlyScreen.Core.Tests;

public sealed class DiscoveryPeerMergeTests
{
    [Fact]
    public void Handshake_without_device_id_joins_existing_phone_instead_of_second_peer()
    {
        var discovery = new DiscoveryService();
        discovery.RememberPeer(
            "Mi 10", "192.168.31.80", 15155, "192.168.31.80",
            origin: DiscoveryOrigin.Lan, deviceId: "cbabfbf11a2541e8a98cbfa58aef5eea");
        discovery.NotePeerDeviceClass("Mi 10", "Phone", "Android");

        // 切换信令后握手只带来另一块网卡地址，且暂时没有设备 Id
        discovery.RememberPeer(
            "Mi 10", "172.16.3.58", 15155, "172.16.3.58",
            origin: DiscoveryOrigin.Service);

        var peer = Assert.Single(discovery.GetPeers(), p => p.MachineName == "Mi 10");
        Assert.Equal("cbabfbf11a2541e8a98cbfa58aef5eea", peer.DeviceId);
        Assert.True(peer.IsMobileDevice);
    }
}
