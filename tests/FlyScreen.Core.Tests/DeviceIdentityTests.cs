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
        NicService.LocalMediaNeedSplitLabelsForTests = null;
        NicService.LocalMediumAddressesForTests = null;
        LanNeighborScanner.NeighborProbeForTests = null;
        LanNeighborScanner.NeighborMediumProbeForTests = null;
        LanNeighborScanner.NeighborMediaProbeForTests = null;
        SignalingServerIdentity.ResetForTests();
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
        var locals = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (!string.IsNullOrWhiteSpace(liveLocal))
        {
            foreach (var name in set)
                locals[name] = liveLocal;
            if (livePeers != null)
            {
                foreach (var name in livePeers.Keys)
                    locals[name] = liveLocal;
            }
        }

        return new PeerPathContext
        {
            PhysicalLanPeers = set,
            VirtualOverlayPeers = new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            LocallyHeardEpochs = new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            LivePeerAddresses = livePeers ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
            LiveLocalAddresses = locals,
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
        // 候选地址是对端自报的网卡，不是与本机连通的地址：没有链路实测就显示「—」，
        // 两个站点都用 192.168.31.0/24 时更不能把这个「同网段」候选当成可达 IP。
        Assert.All(wuxuezhi, r => Assert.Equal("—", r.Address));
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
        Assert.Contains(DeviceChannelKind.WiredLocal, row.Kinds);
        Assert.DoesNotContain(DeviceChannelKind.WirelessLocal, row.Kinds);
        Assert.DoesNotContain(DeviceChannelKind.Signaling, row.Kinds);
        Assert.True(row.HasLocalChannel);
        Assert.DoesNotContain("服务", row.KindLabel);
        Assert.DoesNotContain("信令", row.KindLabel);
    }

    [Fact]
    public void Wired_and_wireless_locals_are_distinct_channels()
    {
        // 有线与无线分属不同局域网时，类型必须分开标
        NicService.LocalMediaNeedSplitLabelsForTests = true;
        LanNeighborScanner.NeighborMediumProbeForTests = ip =>
            ip == "10.10.1.16" ? NicService.LocalMedium.Wired
            : ip == "192.168.31.20" ? NicService.LocalMedium.Wireless
            : NicService.LocalMedium.None;
        try
        {
            var wired = Build(
                [new DiscoveredPeer
                {
                    MachineName = "WIRED-PC",
                    Ip = "10.10.1.16",
                    ObservedIp = "10.10.1.16",
                    TcpPort = 15155,
                    Origin = DiscoveryOrigin.Lan,
                    WiredLastSeenUtc = DateTime.UtcNow,
                    Channels = [DeviceChannelKind.WiredLocal]
                }],
                Ctx(physical: "WIRED-PC"));
            var wiredRow = Assert.Single(wired, r => r.Name == "WIRED-PC");
            Assert.Contains(DeviceChannelKind.WiredLocal, wiredRow.Kinds);
            Assert.DoesNotContain(DeviceChannelKind.WirelessLocal, wiredRow.Kinds);
            Assert.Contains("有线本地", wiredRow.KindLabel);
            Assert.Equal("10.10.1.16:15155", wiredRow.AddressDisplay);
            var wiredChannel = Assert.Single(wiredRow.ChannelRows);
            Assert.Equal("有线本地", wiredChannel.KindLabel);
            Assert.Equal("10.10.1.16:15155", wiredChannel.AddressDisplay);
            Assert.True(wiredChannel.ShowDeviceChrome);

            var wireless = Build(
                [new DiscoveredPeer
                {
                    MachineName = "WIFI-PC",
                    Ip = "192.168.31.20",
                    ObservedIp = "192.168.31.20",
                    TcpPort = 15155,
                    Origin = DiscoveryOrigin.Lan,
                    WirelessLastSeenUtc = DateTime.UtcNow,
                    Channels = [DeviceChannelKind.WirelessLocal]
                }],
                Ctx(physical: "WIFI-PC"));
            var wifiRow = Assert.Single(wireless, r => r.Name == "WIFI-PC");
            Assert.Contains(DeviceChannelKind.WirelessLocal, wifiRow.Kinds);
            Assert.DoesNotContain(DeviceChannelKind.WiredLocal, wifiRow.Kinds);
            Assert.Contains("无线本地", wifiRow.KindLabel);
            Assert.Equal("192.168.31.20:15155", wifiRow.AddressDisplay);
            var wifiChannel = Assert.Single(wifiRow.ChannelRows);
            Assert.Equal("无线本地", wifiChannel.KindLabel);
            Assert.Equal("192.168.31.20:15155", wifiChannel.AddressDisplay);
        }
        finally
        {
            LanNeighborScanner.NeighborMediumProbeForTests = null;
            NicService.LocalMediaNeedSplitLabelsForTests = null;
        }
    }

    [Fact]
    public void Same_lan_wired_and_wireless_show_both_local_channels()
    {
        // 有线与无线同网时仍分行：类型写有线本地 / 无线本地，地址不加介质前缀
        NicService.LocalMediaNeedSplitLabelsForTests = false;
        LanNeighborScanner.NeighborMediaProbeForTests = ip =>
            ip == "192.168.31.20"
                ? [NicService.LocalMedium.Wired, NicService.LocalMedium.Wireless]
                : [];
        try
        {
            var rows = Build(
                [new DiscoveredPeer
                {
                    MachineName = "SAME-LAN-PC",
                    Ip = "192.168.31.20",
                    ObservedIp = "192.168.31.20",
                    TcpPort = 15155,
                    Origin = DiscoveryOrigin.Lan,
                    WiredLastSeenUtc = DateTime.UtcNow,
                    WirelessLastSeenUtc = DateTime.UtcNow,
                    Channels = [DeviceChannelKind.WiredLocal, DeviceChannelKind.WirelessLocal]
                }],
                Ctx(physical: "SAME-LAN-PC"));
            var row = Assert.Single(rows, r => r.Name == "SAME-LAN-PC");
            Assert.Contains(DeviceChannelKind.WiredLocal, row.Kinds);
            Assert.Contains(DeviceChannelKind.WirelessLocal, row.Kinds);
            Assert.Equal("有线本地 · 无线本地", row.KindLabel);
            Assert.Equal("192.168.31.20:15155", row.AddressDisplay);
            Assert.DoesNotContain("有线", row.AddressDisplay);
            Assert.DoesNotContain("无线", row.AddressDisplay);
            Assert.True(row.HasLocalChannel);
            Assert.Equal(2, row.ChannelRows.Count);
            Assert.Equal("有线本地", row.ChannelRows[0].KindLabel);
            Assert.Equal("无线本地", row.ChannelRows[1].KindLabel);
            Assert.True(row.ChannelRows[0].ShowDeviceChrome);
            Assert.False(row.ChannelRows[1].ShowDeviceChrome);
            Assert.All(row.ChannelRows, c => Assert.Equal("192.168.31.20:15155", c.AddressDisplay));
        }
        finally
        {
            LanNeighborScanner.NeighborMediaProbeForTests = null;
            NicService.LocalMediaNeedSplitLabelsForTests = null;
        }
    }

    [Fact]
    public void Local_machine_kind_is_always_local_even_when_media_are_split()
    {
        // 本机设备级类型仍是「本地」；分行后通道类型写有线本地 / 无线本地，地址不再重复介质前缀
        NicService.LocalMediaNeedSplitLabelsForTests = true;
        NicService.LocalMediumAddressesForTests = ("10.10.1.15", "192.168.31.8");
        try
        {
            var rows = Build([], Ctx(liveLocal: "10.10.1.15"));
            var self = Assert.Single(rows, r => r.IsLocalMachine);
            Assert.Equal("本地", self.KindLabel);
            Assert.Equal("10.10.1.15:15155", self.Address);
            Assert.Equal(2, self.ChannelRows.Count);
            Assert.Equal("有线本地", self.ChannelRows[0].KindLabel);
            Assert.Equal("无线本地", self.ChannelRows[1].KindLabel);
            Assert.Equal("10.10.1.15:15155", self.ChannelRows[0].AddressDisplay);
            Assert.Equal("192.168.31.8:15155", self.ChannelRows[1].AddressDisplay);
            Assert.DoesNotContain("有线：", self.ChannelRows[0].AddressDisplay);
            Assert.DoesNotContain("无线：", self.ChannelRows[1].AddressDisplay);
        }
        finally
        {
            NicService.LocalMediaNeedSplitLabelsForTests = null;
            NicService.LocalMediumAddressesForTests = null;
        }
    }

    [Fact]
    public void Local_machine_address_shows_the_only_connected_medium()
    {
        NicService.LocalMediumAddressesForTests = ("10.10.1.15", null);
        try
        {
            var wiredOnly = Build([], Ctx(liveLocal: "10.10.1.15"));
            var wiredSelf = Assert.Single(wiredOnly, r => r.IsLocalMachine);
            Assert.Equal("本地", wiredSelf.KindLabel);
            var wiredRow = Assert.Single(wiredSelf.ChannelRows);
            Assert.Equal("有线本地", wiredRow.KindLabel);
            Assert.Equal("10.10.1.15:15155", wiredRow.AddressDisplay);
        }
        finally
        {
            NicService.LocalMediumAddressesForTests = null;
        }

        NicService.LocalMediumAddressesForTests = (null, "192.168.31.8");
        try
        {
            var wifiOnly = Build([], Ctx(liveLocal: "192.168.31.8"));
            var wifiSelf = Assert.Single(wifiOnly, r => r.IsLocalMachine);
            Assert.Equal("本地", wifiSelf.KindLabel);
            var wifiRow = Assert.Single(wifiSelf.ChannelRows);
            Assert.Equal("无线本地", wifiRow.KindLabel);
            Assert.Equal("192.168.31.8:15155", wifiRow.AddressDisplay);
        }
        finally
        {
            NicService.LocalMediumAddressesForTests = null;
        }
    }

    [Fact]
    public void Single_medium_local_is_labeled_with_medium()
    {
        NicService.LocalMediaNeedSplitLabelsForTests = false;
        try
        {
            Assert.Equal("有线本地", DeviceChannelKind.FormatLabel([DeviceChannelKind.WiredLocal]));
            Assert.Equal("无线本地", DeviceChannelKind.FormatLabel([DeviceChannelKind.WirelessLocal]));
            Assert.Equal("有线本地", DeviceChannelKind.RowLabel(DeviceChannelKind.WiredLocal, false, [DeviceChannelKind.WiredLocal]));
            Assert.Equal("无线本地", DeviceChannelKind.RowLabel(DeviceChannelKind.WirelessLocal, false, [DeviceChannelKind.WirelessLocal]));
            Assert.Equal("服务", DeviceChannelKind.FormatLabel([DeviceChannelKind.Signaling]));
            Assert.Equal("中继 · 服务", DeviceChannelKind.FormatLabel([DeviceChannelKind.RelaySignaling]));
            Assert.Equal("虚拟", DeviceChannelKind.FormatLabel([DeviceChannelKind.Virtual]));
            Assert.Equal("远程", DeviceChannelKind.FormatLabel([DeviceChannelKind.Remote]));
            Assert.True(DeviceChannelKind.MatchesFilter([DeviceChannelKind.Virtual], 2));
        }
        finally
        {
            NicService.LocalMediaNeedSplitLabelsForTests = null;
        }
    }

    [Fact]
    public void Cross_network_pgy_peer_is_virtual_not_local()
    {
        // 本机 WLAN 也可能是 192.168.31.0/24；没有物理邻居时不得把蒲公英对端标成本地
        LanNeighborScanner.NeighborProbeForTests = _ => false;
        try
        {
        var rows = Build(
            [new DiscoveredPeer
            {
                MachineName = "Mi 10",
                DeviceId = "11111111111111111111111111111111",
                Ip = "192.168.31.41",
                ObservedIp = "192.168.31.41",
                TcpPort = 15155,
                Origin = DiscoveryOrigin.Virtual,
                Channels = [DeviceChannelKind.Virtual]
            }],
            Ctx(),
            [ServiceWith(new RelayDiscoveredDevice
            {
                Id = "11111111111111111111111111111111",
                Name = "Mi 10",
                Online = true,
                CandidateAddresses = ["192.168.31.41:15155"]
            })]);

        var row = Assert.Single(rows, r => r.Name == "Mi 10");
        Assert.DoesNotContain(DeviceChannelKind.WiredLocal, row.Kinds);
        Assert.DoesNotContain(DeviceChannelKind.WirelessLocal, row.Kinds);
        Assert.Contains(DeviceChannelKind.Virtual, row.Kinds);
        Assert.DoesNotContain(DeviceChannelKind.Remote, row.Kinds);
        Assert.Contains("虚拟", row.KindLabel);
        Assert.False(row.HasLocalChannel);
        Assert.Equal(DeviceInventoryItem.KindRemote, row.Kind);
        Assert.DoesNotContain("有线", row.AddressDisplay);
        Assert.DoesNotContain("无线", row.AddressDisplay);
        Assert.Contains(row.ChannelRows, c => c.KindLabel == "虚拟");
        }
        finally
        {
            LanNeighborScanner.NeighborProbeForTests = null;
        }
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
    public void Service_row_without_measured_link_shows_no_address()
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
        Assert.Equal("—", row.Address);
        Assert.Equal(DeviceAddressSource.Unknown, row.AddressSource);
        Assert.False(row.AddressUnverified);
    }

    [Fact]
    public void Relay_peer_and_service_snapshot_for_same_device_is_one_row()
    {
        // 经信令中继在线、但本机与它没有直连：peers 快照里一条（当时还没有设备 Id），
        // 中继设备列表里一条（带设备 Id）。必须合成同一行，否则会出现「一条常驻、一条闪现」。
        const string id = "eeeeeeeeeeeeeeeeeeeeeeeeeeeeeeee";
        var rows = Build(
            [new DiscoveredPeer
            {
                MachineName = "WUXUEZHI",
                Ip = "192.168.31.114",
                ObservedIp = "192.168.31.114",
                TcpPort = 15155,
                Origin = DiscoveryOrigin.Service
            }],
            Ctx(),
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
        Assert.Equal("—", row.Address);
        Assert.Equal(DeviceInventoryItem.KindService, row.Kind);
    }

    [Fact]
    public void Service_snapshot_mac_is_merged_onto_discovery_row()
    {
        // 远程侧先从 UDP 发现桥看到设备（发现包不带 MAC），再收到信令设备列表。
        // 两路合成一行时必须带上服务快照 MAC，否则目标睡眠后远程无法唤醒。
        const string id = "ffffffffffffffffffffffffffffffff";
        var rows = Build(
            [new DiscoveredPeer
            {
                MachineName = "SLEEP-PC",
                DeviceId = id,
                Ip = "192.168.31.50",
                ObservedIp = "192.168.31.50",
                TcpPort = 15155,
                Origin = DiscoveryOrigin.Service
            }],
            Ctx(),
            [ServiceWith(new RelayDiscoveredDevice
            {
                Id = id,
                Name = "SLEEP-PC",
                Online = true,
                Macs = ["AA-BB-CC-DD-EE-FF"],
                CandidateAddresses = ["192.168.31.50:15155"]
            })]);

        var row = Assert.Single(rows, r => r.Name == "SLEEP-PC");
        Assert.Contains("AA-BB-CC-DD-EE-FF", row.Macs);
        Assert.Equal("ep-service", row.EndpointId);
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

    [Fact]
    public void Ledger_drops_self_reported_address_once_link_is_gone()
    {
        // 曾经只有对端自报的候选地址（可能是它选错的虚拟网卡/同网段巧合）；
        // 本次确认没有实测链路时必须清掉，否则离线历史行会继续把错 IP 当设备地址。
        var ledger = new DeviceLedger(_ledgerPath);
        ledger.MergeInto(
        [
            new DeviceInventoryItem
            {
                Id = "dev:ffffffffffffffffffffffffffffffff",
                DeviceId = "ffffffffffffffffffffffffffffffff",
                Name = "OFFICE-PC",
                Kind = DeviceInventoryItem.KindService,
                Address = "192.168.31.200:15155",
                AddressSource = DeviceAddressSource.SelfReported,
                StatusText = "在线",
                IsOnline = true
            }
        ]);
        Assert.Equal("192.168.31.200:15155", ledger.Entries[0].Address);

        ledger.MergeInto(
        [
            new DeviceInventoryItem
            {
                Id = "dev:ffffffffffffffffffffffffffffffff",
                DeviceId = "ffffffffffffffffffffffffffffffff",
                Name = "OFFICE-PC",
                Kind = DeviceInventoryItem.KindService,
                Address = "—",
                AddressSource = DeviceAddressSource.Unknown,
                StatusText = "在线",
                IsOnline = true
            }
        ]);

        Assert.Equal("—", ledger.Entries[0].Address);
        Assert.Equal(DeviceAddressSource.Unknown, ledger.Entries[0].AddressSource);
    }

    [Fact]
    public void Ledger_keeps_measured_address_when_link_is_temporarily_lost()
    {
        // 实测过的地址（Link）是真实的，只是暂时没连上：离线历史行仍可参考，不能被清掉
        var ledger = new DeviceLedger(_ledgerPath);
        ledger.MergeInto(
        [
            new DeviceInventoryItem
            {
                Id = "dev:99999999999999999999999999999999",
                DeviceId = "99999999999999999999999999999999",
                Name = "DESKTOP-KQPS38S",
                Kind = DeviceInventoryItem.KindLocal,
                Address = "10.10.1.16:15155",
                AddressSource = DeviceAddressSource.Link,
                StatusText = "在线",
                IsOnline = true
            }
        ]);
        ledger.MergeInto(
        [
            new DeviceInventoryItem
            {
                Id = "dev:99999999999999999999999999999999",
                DeviceId = "99999999999999999999999999999999",
                Name = "DESKTOP-KQPS38S",
                Kind = DeviceInventoryItem.KindLocal,
                Address = "—",
                AddressSource = DeviceAddressSource.Unknown,
                StatusText = "在线",
                IsOnline = true
            }
        ]);

        Assert.Equal("10.10.1.16:15155", ledger.Entries[0].Address);
    }

    [Fact]
    public void Signaling_server_on_virtual_lan_is_omitted_from_inventory_and_history()
    {
        SignalingServerIdentity.ResetForTests();
        var endpoint = new ConnectionEndpoint
        {
            Id = "ep-service",
            Kind = ConnectionEndpoint.KindRelay,
            Address = "172.16.2.84:8443",
            State = ConnectionEndpoint.StateConnected,
            VerifiedPeerName = "flyscreen-relay",
            DiscoveredDevices =
            [
                new RelayDiscoveredDevice
                {
                    Id = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb",
                    Name = "OFFICE-PC",
                    Online = true
                }
            ]
        };

        var ledger = new DeviceLedger(_ledgerPath);
        var rows = DeviceInventoryBuilder.Build(
            [
                new DiscoveredPeer
                {
                    MachineName = "flyscreen-relay",
                    Ip = "172.16.2.84",
                    ObservedIp = "172.16.2.84",
                    TcpPort = 15155,
                    Origin = DiscoveryOrigin.Virtual,
                    Channels = [DeviceChannelKind.Virtual]
                },
                new DiscoveredPeer
                {
                    MachineName = "OFFICE-PC",
                    DeviceId = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb",
                    Ip = "172.16.3.10",
                    ObservedIp = "172.16.3.10",
                    TcpPort = 15155,
                    Origin = DiscoveryOrigin.Virtual,
                    Channels = [DeviceChannelKind.Virtual]
                }
            ],
            slots: [],
            endpoints: [endpoint],
            bindings: [],
            localMachineName: "THIS-PC",
            projectingPeerNames: null,
            localDisplayIp: "10.10.1.15",
            pathContext: Ctx(),
            ledger: ledger);

        Assert.DoesNotContain(rows, r => r.Name == "flyscreen-relay");
        Assert.Contains(rows, r => r.Name == "OFFICE-PC");
        Assert.DoesNotContain(ledger.History(), r => r.Name == "flyscreen-relay");
        Assert.Contains(ledger.History(), r => r.Name == "OFFICE-PC");
    }

    [Fact]
    public void Local_plus_virtual_channels_split_into_rows()
    {
        NicService.LocalMediaNeedSplitLabelsForTests = false;
        LanNeighborScanner.NeighborMediumProbeForTests = ip =>
            ip == "10.10.1.40" ? NicService.LocalMedium.Wired : NicService.LocalMedium.None;
        try
        {
            var rows = Build(
                [new DiscoveredPeer
                {
                    MachineName = "DUAL-PC",
                    DeviceId = "cccccccccccccccccccccccccccccccc",
                    Ip = "10.10.1.40",
                    ObservedIp = "10.10.1.40",
                    TcpPort = 15155,
                    Origin = DiscoveryOrigin.Lan,
                    AlternateIp = "172.16.3.40",
                    AlternateObservedIp = "172.16.3.40",
                    AlternateOrigin = DiscoveryOrigin.Virtual,
                    WiredLastSeenUtc = DateTime.UtcNow,
                    Channels = [DeviceChannelKind.WiredLocal, DeviceChannelKind.Virtual]
                }],
                Ctx(physical: "DUAL-PC"));

            var row = Assert.Single(rows, r => r.Name == "DUAL-PC");
            Assert.Contains(DeviceChannelKind.WiredLocal, row.Kinds);
            Assert.Contains(DeviceChannelKind.Virtual, row.Kinds);
            Assert.True(row.ChannelRows.Count >= 2);
            Assert.Contains(row.ChannelRows, c => c.Channel == DeviceChannelKind.WiredLocal);
            Assert.Contains(row.ChannelRows, c => c.KindLabel == "虚拟");
            Assert.True(row.ChannelRows[0].ShowDeviceChrome);
            Assert.All(row.ChannelRows.Skip(1), c => Assert.False(c.ShowDeviceChrome));
        }
        finally
        {
            LanNeighborScanner.NeighborMediumProbeForTests = null;
            NicService.LocalMediaNeedSplitLabelsForTests = null;
        }
    }

    [Fact]
    public void Overlay_phone_is_virtual_not_wired_local()
    {
        // 蒲公英上的手机即便误标了有线收包，也只能显示虚拟，地址不能落到信令服务
        NicService.LocalMediaNeedSplitLabelsForTests = true;
        LanNeighborScanner.NeighborProbeForTests = _ => false;
        try
        {
            var rows = Build(
                [new DiscoveredPeer
                {
                    MachineName = "Mi 10",
                    DeviceId = "11111111111111111111111111111111",
                    DeviceClass = "Phone",
                    Platform = "Android",
                    Ip = "100.64.1.8",
                    ObservedIp = "100.64.1.8",
                    TcpPort = 15155,
                    Origin = DiscoveryOrigin.Virtual,
                    WiredLastSeenUtc = DateTime.UtcNow,
                    Channels = [DeviceChannelKind.WiredLocal, DeviceChannelKind.Virtual]
                }],
                Ctx());

            var row = Assert.Single(rows, r => r.Name == "Mi 10");
            Assert.DoesNotContain(DeviceChannelKind.WiredLocal, row.Kinds);
            Assert.DoesNotContain(DeviceChannelKind.WirelessLocal, row.Kinds);
            Assert.Contains(DeviceChannelKind.Virtual, row.Kinds);
            Assert.DoesNotContain(row.ChannelRows, c => c.KindLabel == "有线本地");
            Assert.Contains(row.ChannelRows, c => c.KindLabel == "虚拟");
            Assert.All(row.ChannelRows, c => Assert.DoesNotContain("有线", c.KindLabel));
            Assert.Contains("100.64.1.8", row.ChannelRows.First(c => c.Channel == DeviceChannelKind.Virtual).Address);
        }
        finally
        {
            LanNeighborScanner.NeighborProbeForTests = null;
            NicService.LocalMediaNeedSplitLabelsForTests = null;
        }
    }

    [Fact]
    public void Phone_on_lan_is_wireless_local_not_wired()
    {
        NicService.LocalMediaNeedSplitLabelsForTests = true;
        LanNeighborScanner.NeighborMediumProbeForTests = ip =>
            ip == "10.10.1.41" ? NicService.LocalMedium.Wired : NicService.LocalMedium.None;
        try
        {
            var rows = Build(
                [new DiscoveredPeer
                {
                    MachineName = "Mi 10",
                    DeviceId = "11111111111111111111111111111111",
                    DeviceClass = "Phone",
                    Ip = "10.10.1.41",
                    ObservedIp = "10.10.1.41",
                    TcpPort = 15155,
                    Origin = DiscoveryOrigin.Lan,
                    WiredLastSeenUtc = DateTime.UtcNow,
                    Channels = [DeviceChannelKind.WiredLocal]
                }],
                Ctx(physical: "Mi 10"));

            var row = Assert.Single(rows, r => r.Name == "Mi 10");
            Assert.DoesNotContain(DeviceChannelKind.WiredLocal, row.Kinds);
            Assert.Contains(DeviceChannelKind.WirelessLocal, row.Kinds);
            var channel = Assert.Single(row.ChannelRows);
            Assert.Equal("无线本地", channel.KindLabel);
            Assert.DoesNotContain("有线本地", channel.KindLabel);
        }
        finally
        {
            LanNeighborScanner.NeighborMediumProbeForTests = null;
            NicService.LocalMediaNeedSplitLabelsForTests = null;
        }
    }

    [Fact]
    public void Overlay_phone_with_stale_wifi_ip_is_still_virtual_only()
    {
        // 手机切到组网后，表里可能残留旧 Wi-Fi 地址；没有物理口邻居就不能再标本地
        NicService.LocalMediaNeedSplitLabelsForTests = true;
        LanNeighborScanner.NeighborProbeForTests = _ => false;
        try
        {
            var rows = Build(
                [new DiscoveredPeer
                {
                    MachineName = "Mi 10",
                    DeviceId = "11111111111111111111111111111111",
                    Platform = "Android",
                    Ip = "100.64.1.8",
                    ObservedIp = "100.64.1.8",
                    AlternateIp = "192.168.31.41",
                    AlternateObservedIp = "192.168.31.41",
                    TcpPort = 15155,
                    Origin = DiscoveryOrigin.Virtual,
                    AlternateOrigin = DiscoveryOrigin.Lan,
                    WiredLastSeenUtc = DateTime.UtcNow,
                    Channels = [DeviceChannelKind.WiredLocal, DeviceChannelKind.Virtual]
                }],
                Ctx());

            var row = Assert.Single(rows, r => r.Name == "Mi 10");
            Assert.DoesNotContain(DeviceChannelKind.WiredLocal, row.Kinds);
            Assert.DoesNotContain(DeviceChannelKind.WirelessLocal, row.Kinds);
            Assert.Contains(DeviceChannelKind.Virtual, row.Kinds);
            Assert.DoesNotContain(row.ChannelRows, c => c.KindLabel.Contains("本地", StringComparison.Ordinal));
        }
        finally
        {
            LanNeighborScanner.NeighborProbeForTests = null;
            NicService.LocalMediaNeedSplitLabelsForTests = null;
        }
    }

    [Fact]
    public void Overlay_phone_address_is_not_signaling_server()
    {
        NicService.LocalMediaNeedSplitLabelsForTests = true;
        LanNeighborScanner.NeighborProbeForTests = _ => false;
        try
        {
            var endpoint = new ConnectionEndpoint
            {
                Id = "ep-service",
                Kind = ConnectionEndpoint.KindRelay,
                Address = "100.64.1.1:8443",
                State = ConnectionEndpoint.StateConnected
            };
            var rows = Build(
                [new DiscoveredPeer
                {
                    MachineName = "Mi 10",
                    DeviceId = "11111111111111111111111111111111",
                    DeviceClass = "Phone",
                    Platform = "Android",
                    Ip = "100.64.1.8",
                    ObservedIp = "100.64.1.1",
                    TcpPort = 15155,
                    Origin = DiscoveryOrigin.Virtual,
                    Channels = [DeviceChannelKind.Virtual]
                }],
                Ctx(),
                [endpoint]);

            var row = Assert.Single(rows, r => r.Name == "Mi 10");
            var channel = Assert.Single(row.ChannelRows);
            Assert.Equal("虚拟", channel.KindLabel);
            Assert.Contains("100.64.1.8", channel.Address);
            Assert.DoesNotContain("100.64.1.1", channel.Address);
        }
        finally
        {
            LanNeighborScanner.NeighborProbeForTests = null;
            NicService.LocalMediaNeedSplitLabelsForTests = null;
        }
    }

    [Fact]
    public void Overlay_phone_with_lan_neighbor_stays_service_and_virtual()
    {
        // 手机局域网地址仍在邻居表，但近期没有物理口发现：
        // 必须稳定显示服务+虚拟，不能跳成无线本地，也不能从服务列表消失。
        var lan = NicService.PickAnnounceNic()?.IPv4
                  ?? NicService.ListUsableIpv4Nics().FirstOrDefault()?.IPv4;
        if (string.IsNullOrWhiteSpace(lan))
            return;

        NicService.LocalMediaNeedSplitLabelsForTests = true;
        LanNeighborScanner.NeighborProbeForTests = ip =>
            string.Equals(ip, lan, StringComparison.OrdinalIgnoreCase);
        try
        {
            var peer = new DiscoveredPeer
            {
                MachineName = "Mi 10",
                DeviceId = "11111111111111111111111111111111",
                DeviceClass = "Phone",
                Platform = "Android",
                Ip = "100.64.1.8",
                ObservedIp = "100.64.1.8",
                AlternateIp = lan,
                AlternateObservedIp = lan,
                TcpPort = 15155,
                Origin = DiscoveryOrigin.Virtual,
                AlternateOrigin = DiscoveryOrigin.Lan,
                Channels = [DeviceChannelKind.Virtual, DeviceChannelKind.Signaling]
            };
            var rows = Build(
                [peer],
                Ctx(),
                [ServiceWith(new RelayDiscoveredDevice
                {
                    Id = peer.DeviceId,
                    Name = "Mi 10",
                    Online = true,
                    CandidateAddresses = ["100.64.1.8:15155", lan + ":15155"]
                })]);

            var row = Assert.Single(rows, r => r.Name == "Mi 10");
            Assert.DoesNotContain(DeviceChannelKind.WiredLocal, row.Kinds);
            Assert.DoesNotContain(DeviceChannelKind.WirelessLocal, row.Kinds);
            Assert.Contains(DeviceChannelKind.Virtual, row.Kinds);
            Assert.Contains(DeviceChannelKind.Signaling, row.Kinds);
            Assert.Contains(row.ChannelRows, c => c.KindLabel == "虚拟" && c.Address.Contains("100.64.1.8"));
            Assert.Contains(row.ChannelRows, c => c.KindLabel == "服务");
            Assert.DoesNotContain(row.ChannelRows, c => c.KindLabel.Contains("本地", StringComparison.Ordinal));
            Assert.Contains("来自服务", row.StatusText);
            Assert.False(row.HasLocalChannel);

            peer.DeviceClass = "";
            peer.Platform = "";
            rows = Build(
                [peer],
                Ctx(),
                [ServiceWith(new RelayDiscoveredDevice
                {
                    Id = peer.DeviceId,
                    Name = "Mi 10",
                    Online = true,
                    CandidateAddresses = ["100.64.1.8:15155", lan + ":15155"]
                })]);
            row = Assert.Single(rows, r => r.Name == "Mi 10");
            Assert.DoesNotContain(DeviceChannelKind.WirelessLocal, row.Kinds);
            Assert.DoesNotContain(DeviceChannelKind.WiredLocal, row.Kinds);
            Assert.Contains(DeviceChannelKind.Virtual, row.Kinds);
            Assert.Contains(DeviceChannelKind.Signaling, row.Kinds);
        }
        finally
        {
            LanNeighborScanner.NeighborProbeForTests = null;
            NicService.LocalMediaNeedSplitLabelsForTests = null;
        }
    }

    [Fact]
    public void Overlay_phone_on_same_wifi_shows_local_virtual_and_service()
    {
        var lan = NicService.ListUsableIpv4Nics()
                      .FirstOrDefault(n => NicService.MediumOfNic(n) == NicService.LocalMedium.Wireless)
                      ?.IPv4
                  ?? NicService.PickAnnounceNic()?.IPv4
                  ?? NicService.ListUsableIpv4Nics().FirstOrDefault()?.IPv4;
        if (string.IsNullOrWhiteSpace(lan))
            return;

        NicService.LocalMediaNeedSplitLabelsForTests = true;
        LanNeighborScanner.NeighborMediumProbeForTests = ip =>
            string.Equals(ip, lan, StringComparison.OrdinalIgnoreCase)
                ? NicService.LocalMedium.Wireless
                : NicService.LocalMedium.None;
        try
        {
            var peer = new DiscoveredPeer
            {
                MachineName = "Mi 10",
                DeviceId = "11111111111111111111111111111111",
                DeviceClass = "Phone",
                Platform = "Android",
                Ip = lan,
                ObservedIp = lan,
                AlternateIp = "100.64.1.8",
                AlternateObservedIp = "100.64.1.8",
                TcpPort = 15155,
                Origin = DiscoveryOrigin.Lan,
                AlternateOrigin = DiscoveryOrigin.Virtual,
                WirelessLastSeenUtc = DateTime.UtcNow,
                Channels =
                [
                    DeviceChannelKind.WirelessLocal,
                    DeviceChannelKind.Virtual,
                    DeviceChannelKind.Signaling
                ]
            };
            var rows = Build(
                [peer],
                Ctx(physical: "Mi 10"),
                [ServiceWith(new RelayDiscoveredDevice
                {
                    Id = peer.DeviceId,
                    Name = "Mi 10",
                    Online = true,
                    CandidateAddresses = [lan + ":15155", "100.64.1.8:15155"]
                })]);

            var row = Assert.Single(rows, r => r.Name == "Mi 10");
            Assert.Contains(DeviceChannelKind.WirelessLocal, row.Kinds);
            Assert.Contains(DeviceChannelKind.Virtual, row.Kinds);
            Assert.Contains(DeviceChannelKind.Signaling, row.Kinds);
            Assert.DoesNotContain(DeviceChannelKind.WiredLocal, row.Kinds);
            Assert.Equal(3, row.ChannelRows.Count);
            Assert.Contains(row.ChannelRows, c => c.KindLabel == "无线本地" && c.Address.Contains(lan));
            Assert.Contains(row.ChannelRows, c => c.KindLabel == "虚拟" && c.Address.Contains("100.64.1.8"));
            Assert.Contains(row.ChannelRows, c => c.KindLabel == "服务" && c.Address == "—");
            Assert.DoesNotContain(row.ChannelRows, c => c.KindLabel == "服务" && c.Address.Contains(lan));
        }
        finally
        {
            LanNeighborScanner.NeighborMediumProbeForTests = null;
            NicService.LocalMediaNeedSplitLabelsForTests = null;
        }
    }

    [Fact]
    public void Service_peer_seen_via_local_signaling_server_stays_service()
    {
        // 信令服务就在本机局域网。服务设备的观测地址落到服务端时，
        // 不能改判成有线本地，也不能把对端自报的 199.x 候选显示成地址。
        var lan = NicService.PickAnnounceNic()?.IPv4
                  ?? NicService.ListUsableIpv4Nics().FirstOrDefault()?.IPv4;
        if (string.IsNullOrWhiteSpace(lan))
            return;

        const string id = "d4f3da1a1e5a4cc5a5ea4a3e0de0ff9e";
        LanNeighborScanner.NeighborProbeForTests = ip =>
            string.Equals(ip, lan, StringComparison.OrdinalIgnoreCase);
        try
        {
            var endpoint = ServiceWith(new RelayDiscoveredDevice
            {
                Id = id,
                Name = "SCLSHU3714",
                Online = true,
                CandidateAddresses = ["199.199.199.70:15155", "192.168.31.75:15155"]
            });
            endpoint.Address = lan + ":8443";

            var rows = Build(
                [new DiscoveredPeer
                {
                    MachineName = "SCLSHU3714",
                    Ip = "199.199.199.70",
                    ObservedIp = lan,
                    TcpPort = 15155,
                    Origin = DiscoveryOrigin.Service,
                    WiredLastSeenUtc = DateTime.UtcNow,
                    Channels = [DeviceChannelKind.WiredLocal, DeviceChannelKind.Signaling]
                }],
                Ctx(),
                [endpoint]);

            var row = Assert.Single(rows, r => r.Name == "SCLSHU3714" && !r.IsHistorical);
            Assert.Equal("dev:" + id, row.Id);
            Assert.Equal(id, row.DeviceId);
            Assert.Contains(DeviceChannelKind.Signaling, row.Kinds);
            Assert.DoesNotContain(DeviceChannelKind.WiredLocal, row.Kinds);
            Assert.DoesNotContain(DeviceChannelKind.WirelessLocal, row.Kinds);
            var channel = Assert.Single(row.ChannelRows);
            Assert.Equal("服务", channel.KindLabel);
            Assert.Equal("—", channel.AddressDisplay);
            Assert.DoesNotContain("199.199.199.70", channel.AddressDisplay);
            Assert.False(row.HasNameHint);
            Assert.Contains("来自服务", row.StatusText);
        }
        finally
        {
            LanNeighborScanner.NeighborProbeForTests = null;
            SignalingServerIdentity.ResetForTests();
        }
    }

    [Fact]
    public void Historical_same_name_does_not_hint_ip_on_unique_live_row()
    {
        const string id = "d4f3da1a1e5a4cc5a5ea4a3e0de0ff9e";
        var ledger = new DeviceLedger(_ledgerPath);
        ledger.MergeInto(
        [
            new DeviceInventoryItem
            {
                Id = "local:SCLSHU3714",
                Name = "SCLSHU3714",
                Kind = DeviceInventoryItem.KindLocal,
                Address = "199.199.199.70:15155",
                IsOnline = true
            }
        ]);

        var rows = DeviceInventoryBuilder.Build(
            [],
            slots: [],
            endpoints:
            [
                ServiceWith(new RelayDiscoveredDevice
                {
                    Id = id,
                    Name = "SCLSHU3714",
                    Online = true,
                    CandidateAddresses = ["199.199.199.70:15155"]
                })
            ],
            bindings: [],
            localMachineName: "THIS-PC",
            projectingPeerNames: null,
            localDisplayIp: "10.10.1.15",
            pathContext: Ctx(),
            ledger: ledger);

        var live = Assert.Single(rows, r => r.Name == "SCLSHU3714" && !r.IsHistorical);
        Assert.False(live.HasNameHint);
        Assert.Equal("", live.NameHint);
    }

    [Fact]
    public void Phone_after_network_switch_is_service_only()
    {
        // 手机已离开本机局域网和虚拟网，只剩信令在线。
        // 不能因为跨网握手或自报候选再冒出虚拟，状态也不能写成来自远程。
        const string id = "cbabfbf11a2541e8a98cbfa58aef5eea";
        var endpoint = ServiceWith(new RelayDiscoveredDevice
        {
            Id = id,
            Name = "Mi 10",
            Online = true,
            CandidateAddresses = ["172.16.3.58:15155", "192.168.1.10:15155", "10.130.245.207:15155"]
        });
        endpoint.KnownDevices =
        [
            new RelayDiscoveredDevice
            {
                Id = id,
                Name = "Mi 10",
                Online = true,
                CandidateAddresses = ["192.168.1.10:15155"]
            }
        ];

        var rows = Build(
            [new DiscoveredPeer
            {
                MachineName = "Mi 10",
                DeviceId = id,
                DeviceClass = "Phone",
                Platform = "Android",
                Ip = "192.168.1.10",
                ObservedIp = "192.168.1.10",
                TcpPort = 15155,
                Origin = DiscoveryOrigin.Remote,
                Channels = [DeviceChannelKind.Remote, DeviceChannelKind.Virtual, DeviceChannelKind.Signaling]
            }],
            Ctx(),
            [endpoint]);

        var row = Assert.Single(rows, r => r.Name == "Mi 10" && !r.IsHistorical);
        Assert.Equal([DeviceChannelKind.Signaling], row.Kinds);
        var channel = Assert.Single(row.ChannelRows);
        Assert.Equal("服务", channel.KindLabel);
        Assert.Equal("—", channel.AddressDisplay);
        Assert.DoesNotContain("192.168.1.10", channel.AddressDisplay);
        Assert.Contains("来自服务", row.StatusText);
        Assert.DoesNotContain("来自远程", row.StatusText);
        Assert.DoesNotContain(row.ChannelRows, c => c.KindLabel == "虚拟");
    }

    [Fact]
    public void Phone_on_lan_and_service_keeps_wireless_and_service_after_candidate_twin()
    {
        // 手机来回切换信令注册后，服务候选地址会再冒出一条无设备 Id 的同名发现。
        // 设备管理只能留一行，通道必须是无线本地 + 服务，不能拆成有线本地。
        var lan = NicService.PickAnnounceNic()?.IPv4
                  ?? NicService.ListUsableIpv4Nics().FirstOrDefault()?.IPv4;
        if (string.IsNullOrWhiteSpace(lan))
            return;

        const string id = "cbabfbf11a2541e8a98cbfa58aef5eea";
        LanNeighborScanner.NeighborMediumProbeForTests = ip =>
            string.Equals(ip, lan, StringComparison.OrdinalIgnoreCase)
                ? NicService.LocalMedium.Wired
                : NicService.LocalMedium.None;
        try
        {
            var rows = Build(
                [
                    new DiscoveredPeer
                    {
                        MachineName = "Mi 10",
                        DeviceId = id,
                        DeviceClass = "Phone",
                        Platform = "Android",
                        Ip = lan,
                        ObservedIp = lan,
                        TcpPort = 15155,
                        Origin = DiscoveryOrigin.Lan,
                        WiredLastSeenUtc = DateTime.UtcNow,
                        Channels = [DeviceChannelKind.WiredLocal]
                    },
                    new DiscoveredPeer
                    {
                        MachineName = "Mi 10",
                        Ip = "172.16.3.58",
                        ObservedIp = "172.16.3.58",
                        TcpPort = 15155,
                        Origin = DiscoveryOrigin.Service,
                        Channels = [DeviceChannelKind.Signaling]
                    }
                ],
                Ctx(physical: "Mi 10"),
                [ServiceWith(new RelayDiscoveredDevice
                {
                    Id = id,
                    Name = "Mi 10",
                    Online = true,
                    CandidateAddresses = ["172.16.3.58:15155", lan + ":15155"]
                })]);

            var row = Assert.Single(rows, r => r.Name == "Mi 10" && !r.IsHistorical);
            Assert.Equal(id, row.DeviceId);
            Assert.Contains(DeviceChannelKind.WirelessLocal, row.Kinds);
            Assert.Contains(DeviceChannelKind.Signaling, row.Kinds);
            Assert.DoesNotContain(DeviceChannelKind.WiredLocal, row.Kinds);
            Assert.Contains(row.ChannelRows, c => c.KindLabel == "无线本地");
            Assert.Contains(row.ChannelRows, c => c.KindLabel == "服务" && c.AddressDisplay == "—");
            Assert.DoesNotContain(row.ChannelRows, c => c.KindLabel == "有线本地");
            Assert.False(row.HasNameHint);
            Assert.DoesNotContain("有线", row.AddressDisplay);
            Assert.DoesNotContain("无线", row.AddressDisplay);
        }
        finally
        {
            LanNeighborScanner.NeighborMediumProbeForTests = null;
        }
    }

    [Fact]
    public void Stale_known_service_device_does_not_keep_service_channel()
    {
        const string id = "cbabfbf11a2541e8a98cbfa58aef5eea";
        var endpoint = ServiceWith();
        endpoint.DiscoveredDevices = [];
        endpoint.KnownDevices =
        [
            new RelayDiscoveredDevice
            {
                Id = id,
                Name = "Mi 10",
                Online = true,
                CandidateAddresses = ["172.16.3.58:15155"]
            }
        ];

        var rows = Build(
            [new DiscoveredPeer
            {
                MachineName = "Mi 10",
                DeviceId = id,
                DeviceClass = "Phone",
                Platform = "Android",
                Ip = "172.16.3.58",
                ObservedIp = "172.16.3.58",
                TcpPort = 15155,
                Origin = DiscoveryOrigin.Service,
                Channels = [DeviceChannelKind.Signaling]
            }],
            Ctx(),
            [endpoint]);

        Assert.DoesNotContain(rows, r =>
            r.Name == "Mi 10" && !r.IsHistorical
            && r.Kinds.Contains(DeviceChannelKind.Signaling));
    }

    [Fact]
    public void History_absorbs_same_name_shadow_without_device_id()
    {
        const string id = "cbabfbf11a2541e8a98cbfa58aef5eea";
        var ledger = new DeviceLedger(_ledgerPath);
        ledger.MergeInto(
        [
            new DeviceInventoryItem
            {
                Id = "dev:" + id,
                Name = "Mi 10",
                DeviceId = id,
                Kind = DeviceInventoryItem.KindLocal,
                Address = "192.168.31.80:15155",
                IsOnline = true
            },
            new DeviceInventoryItem
            {
                Id = "peer:Mi 10:172.16.3.58",
                Name = "Mi 10",
                Kind = DeviceInventoryItem.KindLocal,
                Address = "172.16.3.58:15155",
                IsOnline = true
            }
        ]);

        var history = ledger.History(
        [
            new DeviceInventoryItem
            {
                Id = "dev:" + id,
                Name = "Mi 10",
                DeviceId = id,
                Kind = DeviceInventoryItem.KindLocal,
                Address = "192.168.31.80:15155",
                Kinds = [DeviceChannelKind.WirelessLocal, DeviceChannelKind.Signaling],
                IsOnline = true
            }
        ]);

        Assert.Single(history, r => r.Name == "Mi 10");
        Assert.DoesNotContain(ledger.Entries, e => e.Id.StartsWith("peer:Mi 10", StringComparison.Ordinal));
    }

    [Fact]
    public void ReplaceIfChanged_keeps_row_order_when_discovery_reshuffles()
    {
        var dest = new System.Collections.ObjectModel.ObservableCollection<DeviceInventoryItem>
        {
            new() { Id = "dev:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", DeviceId = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", Name = "Mi 10", Address = "192.168.31.80:15155" },
            new() { Id = "local:WUXUEZHI", Name = "WUXUEZHI（本机）", Address = "192.168.31.114:15155", IsLocalMachine = true },
            new() { Id = "dev:bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb", DeviceId = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb", Name = "SCLSHU3714", Address = "192.168.31.75:15155" }
        };

        var next = new List<DeviceInventoryItem>
        {
            new() { Id = "local:WUXUEZHI", Name = "WUXUEZHI（本机）", Address = "192.168.31.114:15155", IsLocalMachine = true },
            new() { Id = "dev:bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb", DeviceId = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb", Name = "SCLSHU3714", Address = "192.168.31.75:15155" },
            new() { Id = "dev:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", DeviceId = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", Name = "Mi 10", Address = "192.168.31.80:15155" }
        };

        DeviceInventoryItem.ReplaceIfChanged(dest, next);

        Assert.Equal(["Mi 10", "WUXUEZHI（本机）", "SCLSHU3714"], dest.Select(r => r.Name).ToArray());
    }
}
