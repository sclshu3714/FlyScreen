using FlyScreen.Models;
using FlyScreen.Services.Network;
using Xunit;

namespace FlyScreen.Core.Tests;

/// <summary>
/// 同名设备各占一行：显示可以同名同 IP，但数据层必须靠 DeviceId / MAC 区分，绝不并成一条。
/// </summary>
public sealed class DeviceIdentityDistinctRowsTests : IDisposable
{
    private readonly string _path = Path.Combine(
        Path.GetTempPath(), "flyscreen-twin-test-" + Guid.NewGuid().ToString("N") + ".json");

    public void Dispose()
    {
        try
        {
            if (File.Exists(_path)) File.Delete(_path);
        }
        catch (IOException)
        {
            // 测试临时文件清理失败不影响结论
        }
    }

    private static PeerPathContext Ctx()
        => new()
        {
            PhysicalLanPeers = new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            VirtualOverlayPeers = new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            LocallyHeardEpochs = new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            LivePeerAddresses = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
            LiveLocalAddress = ""
        };

    private static DiscoveredPeer Peer(string name, string ip, string? mac, string? deviceId)
        => new()
        {
            MachineName = name,
            Ip = ip,
            ObservedIp = ip,
            TcpPort = 15155,
            Origin = DiscoveryOrigin.Lan,
            Macs = mac is null ? [] : [mac],
            DeviceId = deviceId ?? ""
        };

    private static List<DeviceInventoryItem> Build(IEnumerable<DiscoveredPeer> peers)
        => DeviceInventoryBuilder.Build(
            peers,
            slots: [],
            endpoints: [],
            bindings: [],
            localMachineName: "THIS-PC",
            projectingPeerNames: null,
            localDisplayIp: "10.10.1.15",
            pathContext: Ctx());

    private static DeviceInventoryItem Live(string id, string name, string? mac, string? deviceId)
        => new()
        {
            Id = id,
            Name = name,
            DeviceId = deviceId ?? "",
            Kind = DeviceInventoryItem.KindLocal,
            Address = "10.10.1.37:15155",
            StatusText = "在线",
            IsOnline = true,
            Macs = mac is null ? [] : [mac]
        };

    [Fact]
    public void Same_name_different_mac_same_ip_lists_two_rows()
    {
        // 两个局域网各有一台同名机，经信令后看到的地址还一样：必须两行
        var rows = Build([
            Peer("PC-A", "10.10.1.37", "1C-2B-3A-4D-5E-6F", null),
            Peer("PC-A", "10.10.1.37", "2C-3B-4A-5D-6E-7F", null)
        ]);

        var twins = rows.Where(r => r.Name == "PC-A").ToList();
        Assert.Equal(2, twins.Count);
        Assert.All(twins, r => Assert.StartsWith("mac:", r.Id));
    }

    [Fact]
    public void Same_name_different_device_id_lists_two_rows()
    {
        var rows = Build([
            Peer("PC-A", "10.10.1.37", "1C-2B-3A-4D-5E-6F", "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"),
            Peer("PC-A", "10.10.1.37", "2C-3B-4A-5D-6E-7F", "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb")
        ]);

        var twins = rows.Where(r => r.Name == "PC-A").ToList();
        Assert.Equal(2, twins.Count);
        Assert.Equal(2, twins.Select(r => r.DeviceId).Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }

    [Fact]
    public void Same_name_same_identity_lists_one_row()
    {
        // 同一台机器从两条路径被听到（MAC 与设备 Id 一致）：仍然只能一行
        var rows = Build([
            Peer("PC-A", "10.10.1.37", "1C-2B-3A-4D-5E-6F", "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"),
            Peer("PC-A", "192.168.31.9", "1C-2B-3A-4D-5E-6F", "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")
        ]);

        var twin = Assert.Single(rows, r => r.Name == "PC-A");
        Assert.Equal("dev:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", twin.Id);
    }

    [Fact]
    public void Ledger_keeps_same_name_different_mac_as_two_entries()
    {
        var ledger = new DeviceLedger(_path);
        ledger.MergeInto([
            Live("mac:1C-2B-3A-4D-5E-6F", "PC-A", "1C-2B-3A-4D-5E-6F", null),
            Live("mac:2C-3B-4A-5D-6E-7F", "PC-A", "2C-3B-4A-5D-6E-7F", null)
        ]);

        Assert.Equal(2, ledger.Count);
        Assert.Equal(2, ledger.Entries.Count(e => e.Name == "PC-A"));
    }

    [Fact]
    public void Ledger_absorbs_old_id_row_when_same_name_seen_once()
    {
        var ledger = new DeviceLedger(_path);
        // 旧版本给这台机器记的条目（旧设备 Id、未记录 MAC）
        ledger.MergeInto([Live("dev:cccccccccccccccccccccccccccccccc", "PC-A", null, "cccccccccccccccccccccccccccccccc")]);
        Assert.Equal(1, ledger.Count);

        // 重装后设备 Id 变了，同名同地址，且当前只有它一条实时行：应替换旧条目，不该多出一行历史
        var rows = ledger.MergeInto([Live("dev:dddddddddddddddddddddddddddddddd", "PC-A", null, "dddddddddddddddddddddddddddddddd")]);

        Assert.Equal(1, ledger.Count);
        Assert.Single(rows, r => r.Name == "PC-A");
    }

    [Fact]
    public void Ledger_upgrades_legacy_entry_only_when_mac_matches()
    {
        var ledger = new DeviceLedger(_path);
        // 旧版本留下的同名无 Id 条目（带 MAC）
        ledger.MergeInto([Live("local:PC-A", "PC-A", "1C-2B-3A-4D-5E-6F", null)]);
        Assert.Equal(1, ledger.Count);

        // 另一台同名机器带设备 Id 上来：MAC 不同，不能认领旧条目，必须新增一行
        ledger.MergeInto([Live("dev:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", "PC-A", "2C-3B-4A-5D-6E-7F",
            "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]);

        Assert.Equal(2, ledger.Count);

        // 老的那台自己带设备 Id 回来了：MAC 一致，应升级原条目而不是再加一行
        ledger.MergeInto([Live("dev:bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb", "PC-A", "1C-2B-3A-4D-5E-6F",
            "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb")]);

        Assert.Equal(2, ledger.Count);
        Assert.Contains(ledger.Entries, e => e.DeviceId == "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb");
    }
}
