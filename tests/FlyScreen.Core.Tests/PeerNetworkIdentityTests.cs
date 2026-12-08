using FlyScreen.Models;
using FlyScreen.Services.Network;
using Xunit;

namespace FlyScreen.Core.Tests;

public class PeerNetworkIdentityTests
{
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

    [Fact]
    public void Udp_lan_origin_is_physical_lan()
    {
        var peer = new DiscoveredPeer
        {
            MachineName = "LanPeer",
            Ip = "10.10.1.15",
            ObservedIp = "10.10.1.15",
            Origin = DiscoveryOrigin.Lan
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
        var epoch = Guid.NewGuid().ToString("N");
        var peer = new DiscoveredPeer
        {
            MachineName = "ViaEpoch",
            Ip = "192.168.1.8",
            Origin = DiscoveryOrigin.Service,
            LanEpochIds = [epoch]
        };
        var heard = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { epoch };
        Assert.True(PeerNetworkPaths.HasPhysicalLanEvidence(peer, heard));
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
}
