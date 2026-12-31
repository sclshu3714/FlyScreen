using System.Net.NetworkInformation;
using System.Net.Sockets;
using FlyScreen.Models;
using FlyScreen.Services.Network;
using Xunit;

namespace FlyScreen.Core.Tests;

/// <summary>
/// 「Virtual Network Adapter」是以太网类型虚拟口，描述不含连续的 “Virtual Adapter”。
/// 漏判后本机会把 199.x 当成有线本地，同网 10.10.x 对端被标成远程 / 来自远程。
/// </summary>
public sealed class NicServiceVirtualNicTests
{
    [Fact]
    public void Virtual_network_adapter_is_not_physical()
    {
        var nic = new NicInfo
        {
            Name = "本地连接 2",
            Description = "Virtual Network Adapter",
            IPv4 = "199.199.199.7",
            SubnetMask = "255.255.255.0",
            IsUp = true
        };

        Assert.True(NicService.LooksLikeVirtualAdapter(nic.Name, nic.Description));
        Assert.True(NicService.IsVirtualNicInfo(nic));
        Assert.False(NicService.IsLanIdentityNic(nic));
        Assert.Equal(NicService.LocalMedium.None, NicService.MediumOfNic(nic));
    }

    [Fact]
    public void Hyperv_vethernet_name_is_bridged_lan_candidate()
    {
        Assert.True(NicService.LooksLikeVirtualAdapter(
            "vEthernet (External)",
            "Hyper-V Virtual Ethernet Adapter"));
        Assert.True(NicService.IsBridgedLanVirtualAdapter(
            "vEthernet (External)",
            "Hyper-V Virtual Ethernet Adapter"));
        Assert.False(NicService.IsBridgedLanVirtualAdapter(
            "本地连接 2",
            "Virtual Network Adapter"));
    }

    [Fact]
    public void Real_ethernet_stays_wired()
    {
        var nic = new NicInfo
        {
            Name = "以太网",
            Description = "Realtek USB GbE Family Controller",
            IPv4 = "10.10.1.16",
            SubnetMask = "255.255.254.0",
            IsUp = true
        };

        Assert.False(NicService.LooksLikeVirtualAdapter(nic.Name, nic.Description));
        Assert.False(NicService.IsVirtualNicInfo(nic));
        Assert.Equal(NicService.LocalMedium.Wired, NicService.MediumOfNic(nic));
    }

    [Fact]
    public void Chinese_virtual_adapter_name_is_virtual()
    {
        Assert.True(NicService.LooksLikeVirtualAdapter("本地连接 2", "虚拟网络适配器"));
    }

    [Fact]
    public void Realtek_description_is_not_treated_as_tun()
    {
        Assert.False(NicService.LooksLikeVirtualAdapter("以太网", "Realtek USB GbE Family Controller"));
        Assert.True(NicService.LooksLikeVirtualAdapter("本地连接", "TAP-Windows Adapter V9"));
    }

    [Fact]
    public void Current_ethernet_ipv4_is_lan_path()
    {
        var wired = NicService.ListPathIpv4Nics()
            .FirstOrDefault(n => !NicService.IsVirtualNicInfo(n)
                                 && NicService.MediumOfLocalIp(n.IPv4) == NicService.LocalMedium.Wired);
        if (wired is null || string.IsNullOrWhiteSpace(wired.IPv4))
            return;

        Assert.True(NicService.IsPhysicalLocalIpv4(wired.IPv4));
        Assert.True(NicService.IsLanPathLocalIpv4(wired.IPv4));
        Assert.Equal(wired.IPv4, NicService.LocalMediumIpv4s().Wired);
    }

    [Fact]
    public void Arrival_unicast_dest_maps_to_that_local_ip()
    {
        var nic = NicService.ListUsableIpv4Nics().FirstOrDefault();
        if (nic is null) return;

        Assert.True(NicService.TryResolveArrivalLocalIpv4(0, nic.IPv4, out var local, out var arrival));
        Assert.Equal(nic.IPv4, local);
        Assert.True(NicService.IsLocalArrival(arrival));
    }

    [Fact]
    public void Arrival_broadcast_dest_uses_nic_unicast_not_broadcast()
    {
        Assert.False(NicService.TryResolveArrivalLocalIpv4(0, "255.255.255.255", out _, out _));

        foreach (var raw in NetworkInterface.GetAllNetworkInterfaces())
        {
            int index;
            try
            {
                index = raw.GetIPProperties().GetIPv4Properties()?.Index ?? 0;
            }
            catch
            {
                continue;
            }

            if (index <= 0) continue;
            if (!NicService.TryResolveArrivalLocalIpv4(index, "255.255.255.255", out var local, out var arrival))
                continue;

            Assert.DoesNotContain("255.255.255.255", local);
            Assert.False(local.EndsWith(".255", StringComparison.Ordinal));
            if (NicService.IsLocalArrival(arrival))
                Assert.True(NicService.IsPhysicalLocalIpv4(local));
            return;
        }
    }
}
