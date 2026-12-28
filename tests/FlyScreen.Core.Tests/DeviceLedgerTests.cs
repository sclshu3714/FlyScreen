using FlyScreen.Models;
using FlyScreen.Services.Network;
using Xunit;

namespace FlyScreen.Core.Tests;

/// <summary>
/// 设备管理「全历史台账」：发现即入库、离线仍保留、可删除、删除后再发现重新入列。
/// </summary>
public sealed class DeviceLedgerTests : IDisposable
{
    private readonly string _path = Path.Combine(
        Path.GetTempPath(), "flyscreen-ledger-test-" + Guid.NewGuid().ToString("N") + ".json");

    private static DeviceInventoryItem Live(
        string id,
        string name,
        int kind = DeviceInventoryItem.KindService,
        string? mac = null,
        string[]? macs = null,
        bool slotOnly = false)
        => new()
        {
            Id = id,
            Name = name,
            Kind = kind,
            Address = "192.168.31.50:15155",
            StatusText = "在线",
            IsOnline = true,
            IsSlotOnly = slotOnly,
            Macs = macs is { Length: > 0 } ? [.. macs] : mac is null ? [] : [mac]
        };

    [Fact]
    public void Merge_AddsNewDevicesAndKeepsLiveRows()
    {
        var ledger = new DeviceLedger(_path);
        var merged = ledger.MergeInto([Live("svc-dev:ep1:dev1", "PC-A", mac: "AA-BB-CC-DD-EE-FF")]);

        var row = Assert.Single(merged);
        Assert.False(row.IsHistorical);
        Assert.Equal("PC-A", row.Name);
        // 在线设备不需要唤醒：即便有 MAC 也不给可用入口
        Assert.False(row.CanWake);
        Assert.False(row.WakeVisible);
        Assert.Equal(1, ledger.Count);
    }

    [Fact]
    public void Merge_EmitsHistoryRowWhenDeviceDisappears()
    {
        var ledger = new DeviceLedger(_path);
        ledger.MergeInto([Live("svc-dev:ep1:dev1", "PC-A", mac: "AA-BB-CC-DD-EE-FF")]);

        var merged = ledger.MergeInto([]);
        var row = Assert.Single(merged);
        Assert.True(row.IsHistorical);
        Assert.False(row.IsOnline);
        Assert.Equal("PC-A", row.Name);
        Assert.Equal(["AA-BB-CC-DD-EE-FF"], row.Macs);
        Assert.True(row.CanWake);
        Assert.Equal("删除", row.SecondaryActionText);
        Assert.False(row.PrimaryActionVisible);
    }

    [Fact]
    public void Merge_LearnsMacBackOntoLiveRow()
    {
        var ledger = new DeviceLedger(_path);
        ledger.MergeInto([Live("svc-dev:ep1:dev1", "PC-A", mac: "AA-BB-CC-DD-EE-FF")]);

        // 再发现时中继没下发 MAC：台账里的 MAC 要补回实时行，保证唤醒按钮可用
        var merged = ledger.MergeInto([Live("svc-dev:ep1:dev1", "PC-A")]);
        var row = Assert.Single(merged);
        Assert.False(row.IsHistorical);
        Assert.Equal(["AA-BB-CC-DD-EE-FF"], row.Macs);
        // 实时行在线 → 不显示唤醒；MAC 已补回，等它离线就能用
        Assert.False(row.CanWake);
    }

    [Fact]
    public void Forget_RemovesRow_ThenRediscoveryReAddsIt()
    {
        var ledger = new DeviceLedger(_path);
        ledger.MergeInto([Live("svc-dev:ep1:dev1", "PC-A", mac: "AA-BB-CC-DD-EE-FF")]);

        Assert.True(ledger.Forget("svc-dev:ep1:dev1"));
        Assert.Empty(ledger.MergeInto([]));
        Assert.Equal(0, ledger.Count);

        var again = ledger.MergeInto([Live("svc-dev:ep1:dev1", "PC-A")]);
        Assert.Single(again);
        Assert.Equal(1, ledger.Count);
    }

    [Fact]
    public void Merge_SkipsLocalMachineRow()
    {
        var ledger = new DeviceLedger(_path);
        var local = Live("local:THIS-PC", "THIS-PC", DeviceInventoryItem.KindLocal);
        local.IsLocalMachine = true;

        var merged = ledger.MergeInto([local]);
        Assert.Single(merged);
        Assert.Equal(0, ledger.Count);
    }

    [Fact]
    public void Merge_CollapsesSameMachineFromDifferentDiscoveryPathsIntoOneServiceRow()
    {
        // 真机现场：同一台电脑先后被四种发现路径记进台账，Id 各不相同、机器名相同
        var ledger = new DeviceLedger(_path);
        ledger.MergeInto([Live("local:PC-A", "PC-A", DeviceInventoryItem.KindLocal)]);
        ledger.MergeInto([Live("svc-dev:ep1:dev9", "PC-A", mac: "AA-BB-CC-DD-EE-FF")]);
        Assert.Equal(["AA-BB-CC-DD-EE-FF"], Assert.Single(ledger.Entries).Macs);
        // 同一台机器的另一块网卡报上来（与已学到的 MAC 有交集才算同一台，MAC 不相交就是同名另一台）
        ledger.MergeInto([Live("svc-peer:PC-A:192.168.31.50", "PC-A",
            macs: ["AA-BB-CC-DD-EE-FF", "1C-2B-3A-4D-5E-6F"])]);
        Assert.Equal(2, Assert.Single(ledger.Entries).Macs.Count);
        ledger.MergeInto([Live("remote-peer:PC-A:172.16.2.84", "PC-A", DeviceInventoryItem.KindRemote)]);

        // 台账里始终只留一条，设备管理离线后不会出现「服务×2 + 本地 + 远程」四行
        Assert.Equal(1, ledger.Count);

        var row = Assert.Single(ledger.MergeInto([]));
        Assert.True(row.IsHistorical);
        Assert.Equal("PC-A", row.Name);
        Assert.Equal(DeviceInventoryItem.KindService, row.Kind);
        Assert.Equal("服务", row.KindLabel);
        // MAC 取并集，历史离线行照样能唤醒
        Assert.Equal(
            ["1C-2B-3A-4D-5E-6F", "AA-BB-CC-DD-EE-FF"],
            row.Macs.OrderBy(m => m, StringComparer.Ordinal).ToArray());
        Assert.True(row.CanWake);
    }

    [Fact]
    public void Forget_RemovesAllTracesOfSameMachine()
    {
        var ledger = new DeviceLedger(_path);
        ledger.MergeInto([Live("local:PC-A", "PC-A", DeviceInventoryItem.KindLocal)]);
        ledger.MergeInto([Live("svc-dev:ep1:dev9", "PC-A")]);

        var row = Assert.Single(ledger.MergeInto([]));
        Assert.True(ledger.Forget(row.Id));
        Assert.Empty(ledger.MergeInto([]));
        Assert.Equal(0, ledger.Count);
    }

    [Fact]
    public void Ledger_PersistsAcrossInstances()
    {
        new DeviceLedger(_path).MergeInto([Live("svc-dev:ep1:dev1", "PC-A", mac: "AA-BB-CC-DD-EE-FF")]);

        var reopened = new DeviceLedger(_path);
        var merged = reopened.MergeInto([]);
        var row = Assert.Single(merged);
        Assert.True(row.IsHistorical);
        Assert.Equal("PC-A", row.Name);
    }

    [Fact]
    public void CanWake_OnlyForOfflineDevicesWithAnnouncedMac()
    {
        // 在线：不给唤醒入口（不需要）
        var online = new DeviceInventoryItem
        {
            Id = "remote-peer:PC-B:",
            Name = "PC-B",
            Kind = DeviceInventoryItem.KindRemote,
            Address = "192.168.31.60:15155",
            IsOnline = true,
            Macs = ["AA-BB-CC-DD-EE-FF"]
        };
        Assert.False(online.WakeVisible);
        Assert.False(online.CanWake);

        // 离线但没告知 MAC：显示但置灰（不能点）
        var offlineNoMac = new DeviceInventoryItem
        {
            Id = "remote-peer:PC-C:192.168.31.60",
            Name = "PC-C",
            Kind = DeviceInventoryItem.KindRemote,
            Address = "192.168.31.60:15155",
            IsOnline = false
        };
        Assert.True(offlineNoMac.WakeVisible);
        Assert.False(offlineNoMac.CanWake);

        // 离线且已宣告 MAC：可唤醒
        var offlineWithMac = new DeviceInventoryItem
        {
            Id = "remote-peer:PC-D:192.168.31.61",
            Name = "PC-D",
            Kind = DeviceInventoryItem.KindRemote,
            Address = "192.168.31.61:15155",
            IsOnline = false,
            Macs = ["AA-BB-CC-DD-EE-FF"]
        };
        Assert.True(offlineWithMac.WakeVisible);
        Assert.True(offlineWithMac.CanWake);

        // 本机自己永远不给唤醒
        var local = new DeviceInventoryItem
        {
            Id = "local:THIS-PC",
            Name = "THIS-PC",
            Kind = DeviceInventoryItem.KindLocal,
            IsLocalMachine = true,
            IsOnline = false,
            Macs = ["AA-BB-CC-DD-EE-FF"]
        };
        Assert.False(local.WakeVisible);
        Assert.False(local.CanWake);
    }

    [Fact]
    public void ActionPlacement_FillsFullWidthForOneTwoThreeButtons()
    {
        // 只有主操作（本机）：占满 6 列
        var one = new DeviceInventoryItem
        {
            Id = "local:THIS-PC",
            Name = "THIS-PC",
            Kind = DeviceInventoryItem.KindLocal,
            IsLocalMachine = true,
            IsOnline = true
        };
        Assert.Equal(0, one.PrimaryActionColumn);
        Assert.Equal(6, one.PrimaryActionColumnSpan);

        // 在线远程（已绑定未投影）：投影 + 解除 → 各占一半
        var two = new DeviceInventoryItem
        {
            Id = "remote-peer:PC-B:",
            Name = "PC-B",
            Kind = DeviceInventoryItem.KindRemote,
            IsOnline = true,
            IsBound = true,
            IsProjecting = false
        };
        Assert.Equal(0, two.PrimaryActionColumn);
        Assert.Equal(3, two.PrimaryActionColumnSpan);
        Assert.Equal(3, two.SecondaryActionColumn);
        Assert.Equal(3, two.SecondaryActionColumnSpan);

        // 历史（离线）行：唤醒 + 删除 → 各占一半，主操作隐藏
        var history = new DeviceInventoryItem
        {
            Id = "remote-peer:PC-C:",
            Name = "PC-C",
            Kind = DeviceInventoryItem.KindRemote,
            IsHistorical = true,
            Macs = ["AA-BB-CC-DD-EE-FF"]
        };
        Assert.Equal(0, history.WakeActionColumn);
        Assert.Equal(3, history.WakeActionColumnSpan);
        Assert.Equal(3, history.SecondaryActionColumn);
        Assert.Equal(3, history.SecondaryActionColumnSpan);

        // 离线且仍在布局：投影让位给唤醒 → 唤醒 + 移除，仍只占两格（永不出现第三颗按钮）
        var three = new DeviceInventoryItem
        {
            Id = "local:PC-D",
            Name = "PC-D",
            Kind = DeviceInventoryItem.KindLocal,
            LayoutSlotIndex = 1,
            IsOnline = false,
            Macs = ["AA-BB-CC-DD-EE-FF"]
        };
        Assert.False(three.PrimaryActionVisible);
        Assert.True(three.WakeVisible);
        Assert.Equal(0, three.WakeActionColumn);
        Assert.Equal(3, three.WakeActionColumnSpan);
        Assert.Equal(3, three.SecondaryActionColumn);
        Assert.Equal(3, three.SecondaryActionColumnSpan);
    }

    /// <summary>
    /// 历史设备页：发现过的一台一条（跨发现路径已合并），在线与否按本次实时发现判定；
    /// 状态只有在线或离线，操作只有删除与唤醒。
    /// </summary>
    [Fact]
    public void History_ListsEveryDiscoveredDeviceOnce_OnlineMarkedAndNotDeletable()
    {
        var ledger = new DeviceLedger(_path);
        ledger.MergeInto([Live("svc-dev:ep1:dev1", "PC-A", mac: "AA-BB-CC-DD-EE-FF")]);
        ledger.MergeInto([Live("svc-dev:ep2:dev2", "PC-B", mac: "12-34-56-78-90-AB")]);
        Assert.Equal(2, ledger.Count);

        // PC-A 仍在线（同一台机器换了发现路径：设备 Id 相同）
        var live = new List<DeviceInventoryItem> { Live("lan:dev1", "PC-A", mac: "AA-BB-CC-DD-EE-FF") };
        var rows = ledger.History(live);

        Assert.Equal(2, rows.Count);
        var a = Assert.Single(rows, r => r.Name == "PC-A");
        Assert.True(a.IsHistorical);
        Assert.True(a.IsOnline);
        Assert.False(a.WakeVisible);
        Assert.Equal("删除", a.SecondaryActionText);
        Assert.Equal("在线", a.StatusText);

        var b = Assert.Single(rows, r => r.Name == "PC-B");
        Assert.True(b.IsHistorical);
        Assert.False(b.IsOnline);
        Assert.Equal("12-34-56-78-90-AB", string.Join("|", b.Macs));
        Assert.True(b.CanWake);
        Assert.Equal("删除", b.SecondaryActionText);
        Assert.Equal("离线", b.StatusText);
        // 在线的排前面
        Assert.Equal("PC-A", rows[0].Name);
        Assert.NotEmpty(a.ChannelRows);
        Assert.True(a.ChannelRows[0].ShowDeviceChrome);
    }

    [Fact]
    public void History_OnlineRow_KeepsLiveChannelsAsSplitRows()
    {
        var ledger = new DeviceLedger(_path);
        ledger.MergeInto([Live("lan:dev1", "DUAL-PC", kind: DeviceInventoryItem.KindLocal, mac: "AA-BB-CC-DD-EE-FF")]);

        var liveItem = Live("lan:dev1", "DUAL-PC", kind: DeviceInventoryItem.KindLocal, mac: "AA-BB-CC-DD-EE-FF");
        liveItem.Kinds = [DeviceChannelKind.WiredLocal, DeviceChannelKind.Virtual];
        liveItem.Address = "10.10.1.40:15155";

        var rows = ledger.History([liveItem]);
        var row = Assert.Single(rows);
        Assert.True(row.IsOnline);
        Assert.Contains(DeviceChannelKind.WiredLocal, row.Kinds);
        Assert.Contains(DeviceChannelKind.Virtual, row.Kinds);
        Assert.True(row.ChannelRows.Count >= 2);
        Assert.Contains(row.ChannelRows, c => c.Channel == DeviceChannelKind.WiredLocal);
        Assert.Contains(row.ChannelRows, c => c.KindLabel == "虚拟");
        Assert.True(row.ChannelRows[0].ShowDeviceChrome);
        Assert.All(row.ChannelRows.Skip(1), c => Assert.False(c.ShowDeviceChrome));
    }

    [Fact]
    public void History_SameDeviceId_KeepsLatestRecordOnly()
    {
        var ledger = new DeviceLedger(_path);
        var older = Live("peer:Mi 10:172.16.3.58", "Mi 10");
        older.DeviceId = "cbabfbf11a2541e8a98cbfa58aef5eea";
        older.Address = "172.16.3.58:15155";
        ledger.MergeInto([older]);

        var newer = Live("dev:cbabfbf11a2541e8a98cbfa58aef5eea", "Mi 10");
        newer.DeviceId = "cbabfbf11a2541e8a98cbfa58aef5eea";
        newer.Address = "192.168.31.80:15155";
        ledger.MergeInto([newer]);

        Assert.Equal(1, ledger.Count);
        var rows = ledger.History([newer]);
        var row = Assert.Single(rows);
        Assert.Equal("cbabfbf11a2541e8a98cbfa58aef5eea", row.DeviceId);
        Assert.Equal("Mi 10", row.Name);
        Assert.Equal("192.168.31.80:15155", row.Address);
        Assert.True(row.IsOnline);
        Assert.Equal("在线", row.StatusText);
        Assert.Equal("删除", row.SecondaryActionText);
        Assert.False(row.WakeVisible);
    }

    [Fact]
    public void History_CollapsesLegacyDuplicatesOfSameMachine()
    {
        // 旧版本按发现路径各记一条（同机器名、同 MAC、无设备 Id）：历史页只许出现一行
        var ledger = new DeviceLedger(_path);
        ledger.MergeInto([Live("lan:PC-A", "PC-A", mac: "AA-BB-CC-DD-EE-FF")]);
        ledger.MergeInto([Live("relay:PC-A", "PC-A", mac: "AA-BB-CC-DD-EE-FF")]);
        ledger.MergeInto([Live("svc:PC-A", "PC-A", mac: "AA-BB-CC-DD-EE-FF")]);

        var rows = ledger.History();
        Assert.Single(rows);
        Assert.Equal("PC-A", rows[0].Name);
    }

    /// <summary>
    /// 台账按机器各存各的：只是布局槽位占位（名字从对端同步来的、本机没发现也没连上）的行不进台账，
    /// 否则每台电脑的历史里都会冒出别的电脑发现/配置的设备。
    /// </summary>
    [Fact]
    public void MergeInto_SkipsSlotOnlyPlaceholderRows()
    {
        var ledger = new DeviceLedger(_path);
        ledger.MergeInto([Live("local:PC-A", "PC-A", mac: "AA-BB-CC-DD-EE-FF", slotOnly: true)]);
        Assert.Equal(0, ledger.Count);

        ledger.MergeInto([Live("local:PC-A", "PC-A", mac: "AA-BB-CC-DD-EE-FF")]);
        Assert.Equal(1, ledger.Count);
        Assert.Single(ledger.History());
    }

    [Fact]
    public void MergeInto_AndHistory_SkipSignalingServer()
    {
        SignalingServerIdentity.ResetForTests();
        var ledger = new DeviceLedger(_path);
        ledger.MergeInto(
        [
            Live("peer:flyscreen-relay", "flyscreen-relay"),
            Live("svc-dev:ep1:dev1", "PC-A", mac: "AA-BB-CC-DD-EE-FF")
        ]);

        Assert.Equal(1, ledger.Count);
        Assert.DoesNotContain(ledger.History(), r => r.Name == "flyscreen-relay");
        Assert.Single(ledger.History(), r => r.Name == "PC-A");
    }

    [Fact]
    public void MergeInto_DropsAnonymousSameNameWhenOneIdentifiedDeviceExists()
    {
        var ledger = new DeviceLedger(_path);
        var identified = Live("dev:cbabfbf11a2541e8a98cbfa58aef5eea", "Mi 10", DeviceInventoryItem.KindLocal);
        identified.DeviceId = "cbabfbf11a2541e8a98cbfa58aef5eea";
        var anonymous = Live("peer:Mi 10:172.16.3.58", "Mi 10", DeviceInventoryItem.KindLocal);
        ledger.MergeInto([identified, anonymous]);

        Assert.Equal(1, ledger.Count);
        var row = Assert.Single(ledger.History());
        Assert.Equal("cbabfbf11a2541e8a98cbfa58aef5eea", row.DeviceId);
        Assert.Equal("Mi 10", row.Name);
    }

    [Fact]
    public void Normalize_RemovesPersistedAnonymousSameNameShadow()
    {
        File.WriteAllText(_path, """
            [
              {
                "Id": "dev:cbabfbf11a2541e8a98cbfa58aef5eea",
                "DeviceId": "cbabfbf11a2541e8a98cbfa58aef5eea",
                "Name": "Mi 10",
                "Kind": 0,
                "Address": "192.168.31.80:15155",
                "AddressSource": 1,
                "EndpointId": "",
                "Macs": [],
                "LastSeenUtc": "2026-12-28T12:04:11Z"
              },
              {
                "Id": "peer:Mi 10:172.16.3.58",
                "DeviceId": "",
                "Name": "Mi 10",
                "Kind": 0,
                "Address": "172.16.3.58:15155",
                "AddressSource": 3,
                "EndpointId": "",
                "Macs": [],
                "LastSeenUtc": "2026-12-28T11:56:40Z"
              }
            ]
            """);

        var ledger = new DeviceLedger(_path);
        var identified = Live("dev:cbabfbf11a2541e8a98cbfa58aef5eea", "Mi 10", DeviceInventoryItem.KindLocal);
        identified.DeviceId = "cbabfbf11a2541e8a98cbfa58aef5eea";
        ledger.MergeInto([identified]);

        Assert.Equal(1, ledger.Count);
        Assert.DoesNotContain(ledger.Entries, e => e.Id.StartsWith("peer:Mi 10", StringComparison.OrdinalIgnoreCase));
        Assert.Single(ledger.History());
    }

    public void Dispose()
    {
        SignalingServerIdentity.ResetForTests();
        try { if (File.Exists(_path)) File.Delete(_path); }
        catch { /* ignore */ }
    }
}
