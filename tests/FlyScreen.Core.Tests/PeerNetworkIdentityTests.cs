using FlyScreen.Models;
using FlyScreen.Services.Network;
using Xunit;

namespace FlyScreen.Core.Tests;

public class PeerNetworkIdentityTests : IDisposable
{
    public PeerNetworkIdentityTests()
    {
        LanNeighborScanner.NeighborProbeForTests = _ => false;
    }

    public void Dispose()
    {
        LanNeighborScanner.NeighborProbeForTests = null;
        LanNeighborScanner.NeighborMediumProbeForTests = null;
        LanNeighborScanner.NeighborMediaProbeForTests = null;
        SignalingServerIdentity.ResetForTests();
    }

    [Fact]
    public void Signaling_candidates_with_same_private_subnet_are_not_physical_lan()
    {
        // 两家都是 192.168.1.x：仅信令候选不能当同局域网
        var peer = new DiscoveredPeer
        {
            MachineName = "OtherHome",
            Ip = "192.168.1.20",
            ObservedIp = "",
            Origin = DiscoveryOrigin.Service,
            LanEpochIds = []
        };

        Assert.False(PeerNetworkPaths.HasPhysicalLanEvidence(peer, new HashSet<string>()));
        Assert.Equal(PeerPathKind.Signaling,
            PeerPathContext.Empty.Resolve("OtherHome", peer, appearsInServiceDeviceList: true));
    }

    private static string? LocalPhysicalIp()
        => NicService.PickAnnounceNic()?.IPv4
           ?? NicService.ListUsableIpv4Nics().FirstOrDefault()?.IPv4;

    [Fact]
    public void Cross_subnet_lan_origin_is_not_physical_lan()
    {
        var offLink = OffLinkPrivateIp();
        var peer = new DiscoveredPeer
        {
            MachineName = "Mi 10",
            Ip = offLink,
            ObservedIp = offLink,
            Origin = DiscoveryOrigin.Lan
        };

        Assert.False(PeerNetworkPaths.HasPhysicalLanEvidence(peer, null));
        Assert.NotEqual(PeerPathKind.PhysicalLan,
            PeerPathContext.Empty.Resolve("Mi 10", peer, appearsInServiceDeviceList: true));
        Assert.Equal(PeerPathKind.Signaling,
            PeerPathContext.Empty.Resolve("Mi 10", peer, appearsInServiceDeviceList: true));
    }

    private static string OffLinkPrivateIp()
    {
        foreach (var candidate in new[] { "192.168.1.10", "10.255.254.1", "172.31.254.1", "198.51.100.10" })
        {
            if (!NicService.IsOnLocalPhysicalSubnet(candidate))
                return candidate;
        }

        return "198.51.100.10";
    }

    [Fact]
    public void Udp_lan_origin_is_physical_lan()
    {
        var local = LocalPhysicalIp();
        if (string.IsNullOrWhiteSpace(local))
            return;

        LanNeighborScanner.NeighborProbeForTests = ip =>
            string.Equals(ip, local, StringComparison.OrdinalIgnoreCase);

        var peer = new DiscoveredPeer
        {
            MachineName = "LanPeer",
            Ip = local,
            ObservedIp = local,
            Origin = DiscoveryOrigin.Lan,
            WiredLastSeenUtc = DateTime.UtcNow
        };

        Assert.True(PeerNetworkPaths.HasPhysicalLanEvidence(peer, null));
        var ctx = new PeerPathContext
        {
            PhysicalLanPeers = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "LanPeer" },
            VirtualOverlayPeers = new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            LocallyHeardEpochs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        };
        Assert.True(ctx.ShouldOmitFromServiceList("LanPeer", peer));
    }

    [Fact]
    public void Shared_heard_epoch_marks_physical_lan()
    {
        var local = LocalPhysicalIp();
        if (string.IsNullOrWhiteSpace(local))
            return;

        LanNeighborScanner.NeighborProbeForTests = ip =>
            string.Equals(ip, local, StringComparison.OrdinalIgnoreCase);

        var epoch = Guid.NewGuid().ToString("N");
        var peer = new DiscoveredPeer
        {
            MachineName = "ViaEpoch",
            Ip = local,
            ObservedIp = local,
            Origin = DiscoveryOrigin.Service,
            LanEpochIds = [epoch]
        };
        var heard = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { epoch };
        Assert.True(PeerNetworkPaths.HasPhysicalLanEvidence(peer, heard));
    }

    [Fact]
    public void Overlay_or_cross_network_udp_is_not_physical_lan()
    {
        var peer = new DiscoveredPeer
        {
            MachineName = "Mi 10",
            Ip = "192.168.31.41",
            ObservedIp = "192.168.31.41",
            Origin = DiscoveryOrigin.Lan,
            LanEpochIds = [Guid.NewGuid().ToString("N")]
        };

        // 即便 Origin 被标成 Lan、网段数字碰巧与本机 WLAN 重合，没有物理口直达/邻居就不是本地
        Assert.False(PeerNetworkPaths.HasPhysicalLanEvidence(peer, new HashSet<string>(peer.LanEpochIds)));
        Assert.True(PeerNetworkPaths.HasVirtualOverlayEvidence(peer)
                    || PeerNetworkPaths.IsCrossNetworkHost(peer));
    }

    [Fact]
    public void Same_subnet_number_without_neighbor_is_not_local()
    {
        var local = LocalPhysicalIp();
        if (string.IsNullOrWhiteSpace(local))
            return;

        var peer = new DiscoveredPeer
        {
            MachineName = "GhostLan",
            Ip = local,
            ObservedIp = local,
            Origin = DiscoveryOrigin.Lan
        };

        Assert.True(NicService.IsOnLocalPhysicalSubnet(local));
        Assert.False(PeerNetworkPaths.HasPhysicalLanEvidence(peer, null));
    }

    [Fact]
    public void WithoutPhysicalLanPeers_drops_only_physical_names()
    {
        var ctx = new PeerPathContext
        {
            PhysicalLanPeers = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "RelayNode" },
            VirtualOverlayPeers = new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            LocallyHeardEpochs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        };
        var devices = new[]
        {
            new RelayDiscoveredDevice { Name = "RelayNode", Id = "a", Online = true },
            new RelayDiscoveredDevice { Name = "Phone", Id = "b", Online = true }
        };
        var filtered = PeerNetworkPaths.WithoutPhysicalLanPeers(devices, ctx, null);
        Assert.Single(filtered);
        Assert.Equal("Phone", filtered[0].Name);
    }

    [Fact]
    public void Tailscale_cgnat_is_overlay_not_physical()
    {
        var peer = new DiscoveredPeer
        {
            MachineName = "TsPeer",
            Ip = "100.64.1.2",
            ObservedIp = "100.64.1.2",
            Origin = DiscoveryOrigin.Lan
        };
        Assert.False(PeerNetworkPaths.HasPhysicalLanEvidence(peer, null));
        Assert.True(PeerNetworkPaths.HasVirtualOverlayEvidence(peer));
    }

    [Fact]
    public void Overlay_peer_with_stale_lan_ip_is_overlay_only()
    {
        LanNeighborScanner.NeighborProbeForTests = _ => false;
        var peer = new DiscoveredPeer
        {
            MachineName = "Mi 10",
            Ip = "100.64.1.8",
            ObservedIp = "100.64.1.8",
            AlternateIp = "192.168.31.41",
            AlternateObservedIp = "192.168.31.41",
            Origin = DiscoveryOrigin.Virtual,
            WiredLastSeenUtc = DateTime.UtcNow
        };

        Assert.True(PeerNetworkPaths.IsOverlayOnlyPeer(peer));
        Assert.False(PeerNetworkPaths.HasPhysicalLanEvidence(peer, null));
        Assert.Empty(PeerNetworkPaths.CollectLocalChannels(peer));
    }

    [Fact]
    public void Overlay_phone_with_unreachable_lan_neighbor_stays_overlay_only()
    {
        var local = LocalPhysicalIp();
        if (string.IsNullOrWhiteSpace(local))
            return;

        // 邻居表能解析到手机局域网 MAC，但组网才是可达路径
        LanNeighborScanner.NeighborProbeForTests = ip =>
            string.Equals(ip, local, StringComparison.OrdinalIgnoreCase);

        var peer = new DiscoveredPeer
        {
            MachineName = "Mi 10",
            DeviceClass = "Phone",
            Platform = "Android",
            Ip = "100.64.1.8",
            ObservedIp = "100.64.1.8",
            AlternateIp = local,
            AlternateObservedIp = local,
            Origin = DiscoveryOrigin.Virtual,
            AlternateOrigin = DiscoveryOrigin.Lan
        };

        Assert.True(PeerNetworkPaths.MobileOverlayDefersPhysicalLan(peer));
        Assert.True(PeerNetworkPaths.IsOverlayOnlyPeer(peer));
        Assert.False(PeerNetworkPaths.HasPhysicalLanEvidence(peer, null));
        Assert.True(PeerNetworkPaths.HasVirtualOverlayEvidence(peer));
        Assert.False(PeerPathContext.Empty.ShouldOmitFromServiceList("Mi 10", peer));

        peer.DeviceClass = "";
        peer.Platform = "";
        Assert.True(PeerNetworkPaths.IsOverlayOnlyPeer(peer));
        Assert.False(PeerNetworkPaths.HasPhysicalLanEvidence(peer, null));

        peer.WirelessLastSeenUtc = DateTime.UtcNow;
        peer.DeviceClass = "Phone";
        peer.Platform = "Android";
        Assert.False(PeerNetworkPaths.IsOverlayOnlyPeer(peer));
        Assert.True(PeerNetworkPaths.HasPhysicalLanEvidence(peer, null));
        Assert.True(PeerNetworkPaths.HasVirtualOverlayEvidence(peer));
    }

    [Fact]
    public void Signaling_server_observation_is_not_peer_physical_lan()
    {
        var local = LocalPhysicalIp();
        if (string.IsNullOrWhiteSpace(local))
            return;

        SignalingServerIdentity.SyncEndpoints(
        [
            new ConnectionEndpoint
            {
                Kind = ConnectionEndpoint.KindRelay,
                Address = local + ":8443",
                State = ConnectionEndpoint.StateConnected
            }
        ]);
        LanNeighborScanner.NeighborProbeForTests = ip =>
            string.Equals(ip, local, StringComparison.OrdinalIgnoreCase);
        try
        {
            var peer = new DiscoveredPeer
            {
                MachineName = "SCLSHU3714",
                Ip = "199.199.199.70",
                ObservedIp = local,
                Origin = DiscoveryOrigin.Service,
                WiredLastSeenUtc = DateTime.UtcNow
            };

            Assert.True(PeerNetworkPaths.IsDirectPhysicalLanHost(local));
            Assert.False(PeerNetworkPaths.IsPeerDirectPhysicalLanHost(local));
            Assert.False(PeerNetworkPaths.HasRecentPeerLanArrival(peer));
            Assert.False(PeerNetworkPaths.HasPhysicalLanEvidence(peer, null));
            Assert.Equal(PeerPathKind.Signaling,
                new PeerPathContext
                {
                    PhysicalLanPeers = new HashSet<string>(StringComparer.OrdinalIgnoreCase),
                    VirtualOverlayPeers = new HashSet<string>(StringComparer.OrdinalIgnoreCase),
                    LocallyHeardEpochs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                }.Resolve("SCLSHU3714", peer, appearsInServiceDeviceList: true));
        }
        finally
        {
            SignalingServerIdentity.ResetForTests();
        }
    }

    [Fact]
    public void Signaling_forwarded_lan_observation_is_not_local_even_without_endpoint_config()
    {
        var local = LocalPhysicalIp();
        if (string.IsNullOrWhiteSpace(local))
            return;

        SignalingServerIdentity.ResetForTests();
        LanNeighborScanner.NeighborProbeForTests = ip =>
            string.Equals(ip, local, StringComparison.OrdinalIgnoreCase);
        try
        {
            var peer = new DiscoveredPeer
            {
                MachineName = "SCLSHU3714",
                Ip = "198.51.100.20",
                ObservedIp = local,
                Origin = DiscoveryOrigin.Service,
                WiredLastSeenUtc = DateTime.UtcNow
            };

            Assert.True(PeerNetworkPaths.IsForwardedLanObservation(local, "198.51.100.20"));
            Assert.False(PeerNetworkPaths.HasRecentPeerLanArrival(peer));
            Assert.False(PeerNetworkPaths.HasPhysicalLanEvidence(peer, null));
            Assert.Equal(PeerPathKind.Signaling,
                new PeerPathContext
                {
                    PhysicalLanPeers = new HashSet<string>(StringComparer.OrdinalIgnoreCase),
                    VirtualOverlayPeers = new HashSet<string>(StringComparer.OrdinalIgnoreCase),
                    LocallyHeardEpochs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                }.Resolve("SCLSHU3714", peer, appearsInServiceDeviceList: true));

            SignalingServerIdentity.RememberServerHost(local);
            Assert.True(SignalingServerIdentity.IsServerHost(local));
            Assert.False(PeerNetworkPaths.IsPeerPhysicalLanHost(local));
        }
        finally
        {
            SignalingServerIdentity.ResetForTests();
        }
    }
}
