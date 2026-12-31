using FlyScreen.Services.Network;
using FlyScreen.Services.Network.Relay;
using Xunit;

namespace FlyScreen.Core.Tests;

/// <summary>
/// 信令注册 / 代注册上报的设备地址，必须是这次请求实际走的那块网卡。
/// </summary>
public sealed class RelayRegisterPathIpTests
{
    [Fact]
    public void CollectLocalCandidates_puts_path_nic_first()
    {
        var nic = NicService.ListUsableIpv4Nics().FirstOrDefault();
        if (nic is null || string.IsNullOrWhiteSpace(nic.IPv4))
            return;

        var list = RelayClient.CollectLocalCandidates(15155, nic.IPv4);
        Assert.NotEmpty(list);
        Assert.Equal(nic.IPv4 + ":15155", list[0].Address);
        Assert.Equal(-1, list[0].Priority);
    }

    [Fact]
    public void CollectLocalCandidates_skips_unrelated_virtual_addresses()
    {
        var list = RelayClient.CollectLocalCandidates(15155, "10.10.1.15");
        Assert.DoesNotContain(list, c =>
            (c.Address ?? "").StartsWith("199.199.199.", StringComparison.Ordinal));
    }

    [Fact]
    public void ExtractDisplayCandidateAddresses_prefers_proxy_observed()
    {
        var display = RelayClient.ExtractDisplayCandidateAddresses(
        [
            new RelayAddressCandidate { Kind = RelayAddressKinds.Host, Address = "199.199.199.70:15155" },
            new RelayAddressCandidate { Kind = RelayAddressKinds.ProxyObserved, Address = "10.10.1.15" },
            new RelayAddressCandidate { Kind = RelayAddressKinds.Host, Address = "192.168.31.75:15155" }
        ], 15155);

        Assert.Equal("10.10.1.15:15155", display[0]);
        Assert.Contains("192.168.31.75:15155", display);
    }

    [Fact]
    public void Route_probe_returns_local_ipv4_toward_own_nic()
    {
        var nic = NicService.ListUsableIpv4Nics().FirstOrDefault();
        if (nic is null || string.IsNullOrWhiteSpace(nic.IPv4))
            return;

        var local = NicService.TryGetLocalIpv4UsedToReach(nic.IPv4);
        Assert.False(string.IsNullOrWhiteSpace(local));
        Assert.True(NicService.FindByIpv4(local) is not null || NicService.IsPhysicalLocalIpv4(local));
    }
}
