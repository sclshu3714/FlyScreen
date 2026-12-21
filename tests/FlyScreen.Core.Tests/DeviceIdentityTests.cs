using FlyScreen.Models;
using FlyScreen.Services.Network;
using Xunit;

namespace FlyScreen.Core.Tests;

/// <summary>
/// 设备身份与地址来源：
/// 机器名和 IP 都会重复（同名同 IP 的两台电脑、两个局域网各有一台同名机），
/// 设备管理必须靠 DeviceId 区分，并按来源标注地址可信度。
/// </summary>
public sealed class DeviceIdentityTests : IDisposable
{
    private readonly string _ledgerPath = Path.Combine(
        Path.GetTempPath(), "flyscreen-identity-test-" + Guid.NewGuid().ToString("N") + ".json");

    public void Dispose()
    {
        try { if (File.Exists(_ledgerPath)) File.Delete(_ledgerPath); }
        catch { /* ignore */ }
    }

    private static PeerPathContext Ctx(
        IReadOnlyDictionary<string, string>? livePeers = null,
        string liveLocal = "",
        IReadOnlyDictionary<string, string>? liveDeviceIds = null,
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
            LivePeerDeviceIds = liveDeviceIds ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
            LiveLocalAddress = liveLocal
        };
    }

    private static List<DeviceInventoryItem> Build(
        IEnumerable<DiscoveredPeer> peers,
        PeerPathContext ctx,
        IReadOnlyList<ConnectionEndpoint>? endpoints = null)
        => DeviceInventoryBuilder.Build(
            peers,
            slots: [],
            endpoints: endpoints ?? [],
            bindings: [],
            localMachineName: "THIS-PC",
            projectingPeerNames: null,
            localDisplayIp: "10.10.1.15",
            pathContext: ctx);

    private static ConnectionEndpoint ServiceWith(params RelayDiscoveredDevice[] devices)
        => new()
        {
            Id = "ep-service",
            Kind = ConnectionEndpoint.KindRelay,
            State = ConnectionEndpoint.StateConnected,
            DiscoveredDevices = [.. devices]
        };

    [Fact]
    public void Same_machine_name_and_ip_from_two_devices_yields_two_rows()
    {
        // 两个局域网各有一台 WUXUEZHI，连同一个信令服务（内网 IP 恰好相同）：
        // 只能靠 DeviceId 区分，否则后台把它们当成一台，前台的另一台永远看不到。
        var rows = Build(
            [],
            Ctx(),
            [ServiceWith(
                new RelayDiscoveredDevice
                {
                    Id = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",
                    Name = "WUXUEZHI",
                    Online = true,
                    CandidateAddresses = ["192.168.31.114:15155"]
                },
                new RelayDiscoveredDevice
                {
                    Id = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb",
                    Name = "WUXUEZHI",
                    Online = true,
                    CandidateAddresses = ["192.168.31.114:15155"]
                })]);

        var wuxuezhi = rows.Where(r => r.Name == "WUXUEZHI").ToList();
        Assert.Equal(2, wuxuezhi.Count);
        Assert.Equal(2, wuxuezhi.Select(r => r.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Equal(2, wuxuezhi.Select(r => r.DeviceId).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.All(wuxuezhi, r => Assert.Equal("192.168.31.114:15155", r.Address));
    }

    [Fact]
    public void Same_device_from_lan_and_service_is_one_row_with_device_id()
    {
        // 同一台机器：局域网握手（实测 10.10.1.16）与服务发现并存 → 只留一行
        const string id = "cccccccccccccccccccccccccccccccc";
        var ctx = Ctx(
            livePeers: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["WUXUEZHI"] = "10.10.1.16"
            },
            liveDeviceIds: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["WUXUEZHI"] = id
            },
            liveLocal: "10.10.1.15",
            physical: "WUXUEZHI");

        var rows = Build(
            [new DiscoveredPeer
            {
                MachineName = "WUXUEZHI",
                Ip = "192.168.31.114",
                ObservedIp = "192.168.31.114",
                TcpPort = 15155,
                Origin = DiscoveryOrigin.Lan
            }],
            ctx,
            [ServiceWith(new RelayDiscoveredDevice
            {
                Id = id,
                Name = "WUXUEZHI",
                Online = true,
                CandidateAddresses = ["192.168.31.114:15155"]
            })]);

        var row = Assert.Single(rows, r => r.Name == "WUXUEZHI");
        Assert.Equal("dev:" + id, row.Id);
        Assert.Equal(id, row.DeviceId);
        // 地址取实测，不用自报的虚拟网卡地址
        Assert.Equal("10.10.1.16:15155", row.Address);
        Assert.Equal(DeviceAddressSource.Link, row.AddressSource);
        Assert.False(row.AddressUnverified);
    }

    [Fact]
    public void Address_source_labels_mark_unverified_values()
    {
        var self = new DeviceInventoryItem { AddressSource = DeviceAddressSource.SelfReported };
        Assert.Equal("设备自报", self.AddressSourceLabel);
        Assert.True(self.AddressUnverified);

        var fromServer = new DeviceInventoryItem { AddressSource = DeviceAddressSource.ServerExit };
        Assert.Equal("服务端观测", fromServer.AddressSourceLabel);
        Assert.True(fromServer.AddressUnverified);

        var fromProxy = new DeviceInventoryItem { AddressSource = DeviceAddressSource.ProxyObserved };
        Assert.Equal("节点实测", fromProxy.AddressSourceLabel);
        Assert.False(fromProxy.AddressUnverified);

        var link = new DeviceInventoryItem { AddressSource = DeviceAddressSource.Link };
        Assert.Equal("实测地址", link.AddressSourceLabel);
        Assert.False(link.AddressUnverified);
    }

    [Fact]
    public void Service_row_without_measured_link_is_marked_self_reported()
    {
        var rows = Build(
            [],
            Ctx(),
            [ServiceWith(new RelayDiscoveredDevice
            {
                Id = "dddddddddddddddddddddddddddddddd",
                Name = "OFFICE-PC",
                Online = true,
                CandidateAddresses = ["192.168.31.200:15155"]
            })]);

        var row = Assert.Single(rows, r => r.Name == "OFFICE-PC");
        Assert.Equal("192.168.31.200:15155", row.Address);
        Assert.Equal(DeviceAddressSource.SelfReported, row.AddressSource);
        Assert.True(row.AddressUnverified);
    }

    [Fact]
    public void Ledger_keeps_two_machines_with_same_name_apart_by_device_id()
    {
        var ledger = new DeviceLedger(_ledgerPath);
        var merged = ledger.MergeInto(
        [
            new DeviceInventoryItem
            {
                Id = "dev:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",
                DeviceId = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",
                Name = "WUXUEZHI",
                Kind = DeviceInventoryItem.KindService,
                Address = "192.168.31.114:15155",
                AddressSource = DeviceAddressSource.SelfReported,
                StatusText = "在线",
                IsOnline = true
            },
            new DeviceInventoryItem
            {
                Id = "dev:bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb",
                DeviceId = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb",
                Name = "WUXUEZHI",
                Kind = DeviceInventoryItem.KindService,
                Address = "192.168.31.114:15155",
                AddressSource = DeviceAddressSource.SelfReported,
                StatusText = "在线",
                IsOnline = true
            }
        ]);

        Assert.Equal(2, merged.Count(r => !r.IsHistorical));
        Assert.Equal(2, ledger.Count);

        // 两台都离线：两条历史行都要保留（同名不合并）
        var offline = ledger.MergeInto([]);
        Assert.Equal(2, offline.Count(r => r.IsHistorical));
        Assert.All(offline, r => Assert.Equal("WUXUEZHI", r.Name));
    }

    [Fact]
    public void Ledger_upgrades_legacy_named_entry_when_device_id_appears()
    {
        // 旧版本按路径留下 local:WUXUEZHI；设备升级后带上 DeviceId，应原地升级而不是新增一行
        var ledger = new DeviceLedger(_ledgerPath);
        ledger.MergeInto(
        [
            new DeviceInventoryItem
            {
                Id = "local:WUXUEZHI",
                Name = "WUXUEZHI",
                Kind = DeviceInventoryItem.KindLocal,
                Address = "192.168.31.114:15155",
                AddressSource = DeviceAddressSource.SelfReported,
                StatusText = "在线",
                IsOnline = true
            }
        ]);

        var merged = ledger.MergeInto(
        [
            new DeviceInventoryItem
            {
                Id = "dev:eeeeeeeeeeeeeeeeeeeeeeeeeeeeeeee",
                DeviceId = "eeeeeeeeeeeeeeeeeeeeeeeeeeeeeeee",
                Name = "WUXUEZHI",
                Kind = DeviceInventoryItem.KindService,
                Address = "192.168.31.114:15155",
                AddressSource = DeviceAddressSource.Link,
                StatusText = "在线",
                IsOnline = true
            }
        ]);

        Assert.Single(merged);
        Assert.Equal("dev:eeeeeeeeeeeeeeeeeeeeeeeeeeeeeeee", merged[0].Id);
        Assert.Equal(1, ledger.Count);
        Assert.Equal("eeeeeeeeeeeeeeeeeeeeeeeeeeeeeeee", ledger.Entries[0].DeviceId);
    }

    [Fact]
    public void Ledger_does_not_merge_legacy_entry_into_ambiguous_same_name_pair()
    {
        // 同名两台已有各自 DeviceId 时，一条无 Id 的旧条目不能随便并入其中一台
        var ledger = new DeviceLedger(_ledgerPath);
        ledger.MergeInto(
        [
            new DeviceInventoryItem
            {
                Id = "dev:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",
                DeviceId = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",
                Name = "WUXUEZHI",
                Kind = DeviceInventoryItem.KindService,
                Address = "192.168.31.114:15155",
                StatusText = "在线",
                IsOnline = true
            },
            new DeviceInventoryItem
            {
                Id = "dev:bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb",
                DeviceId = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb",
                Name = "WUXUEZHI",
                Kind = DeviceInventoryItem.KindService,
                Address = "10.10.1.16:15155",
                StatusText = "在线",
                IsOnline = true
            }
        ]);

        Assert.Equal(2, ledger.Count);
        var byId = ledger.Entries.ToDictionary(e => e.DeviceId, StringComparer.OrdinalIgnoreCase);
        Assert.Equal("192.168.31.114:15155", byId["aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"].Address);
        Assert.Equal("10.10.1.16:15155", byId["bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb"].Address);
    }
}
