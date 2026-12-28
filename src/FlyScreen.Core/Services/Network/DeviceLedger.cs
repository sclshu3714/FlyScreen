using System.Text.Json;
using System.Text.Json.Serialization;
using FlyScreen.Models;
using FlyScreen.Services;

namespace FlyScreen.Services.Network;

/// <summary>台账条目：一台被发现过的设备（本机自身不入账）。</summary>
public sealed class DeviceLedgerEntry
{
    public string Id { get; set; } = "";

    /// <summary>设备唯一 Id（32 位 hex）。为空表示旧版本留下的条目或对方是旧端。</summary>
    public string DeviceId { get; set; } = "";

    public string Name { get; set; } = "";
    public int Kind { get; set; }
    public string Address { get; set; } = "";

    /// <summary>见 <see cref="DeviceAddressSource"/>；离线行沿用最后在线时的来源。</summary>
    public int AddressSource { get; set; }

    public string EndpointId { get; set; } = "";
    public List<string> Macs { get; set; } = [];
    public DateTime LastSeenUtc { get; set; }
}

/// <summary>
/// 设备管理的历史台账：设备管理列表 = 实时发现 + 台账里当前未发现的（离线行）。
/// 只增不删；用户删除条目后，若之后再被网络发现，会作为新设备重新入库。
/// </summary>
public sealed class DeviceLedger
{
    private static readonly Lazy<DeviceLedger> Lazy = new(() => new DeviceLedger());

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private readonly object _gate = new();
    private readonly string _filePath;
    private List<DeviceLedgerEntry>? _entries;

    /// <summary><paramref name="filePath"/> 仅供测试指向临时文件；正常用 <see cref="Current"/>。</summary>
    public DeviceLedger(string? filePath = null)
        => _filePath = string.IsNullOrWhiteSpace(filePath) ? FlyScreenDataPaths.DeviceLedgerFile : filePath!;

    public static DeviceLedger Current => Lazy.Value;

    /// <summary>当前所有历史设备（按最后在线时间倒序）。</summary>
    public IReadOnlyList<DeviceLedgerEntry> Entries
    {
        get
        {
            lock (_gate)
                return LoadLocked().OrderByDescending(e => e.LastSeenUtc).ToList();
        }
    }

    /// <summary>
    /// 把一次实时发现的清单并入台账，并返回「台账里有、本次没发现」的离线行。
    /// 本机自身不入账。
    /// </summary>
    public List<DeviceInventoryItem> MergeInto(List<DeviceInventoryItem> live)
    {
        if (live is null) return [];

        var now = DateTime.UtcNow;
        var offline = new List<DeviceInventoryItem>();

        lock (_gate)
        {
            var entries = LoadLocked();
            // 先收敛历史重复（旧版本按发现路径各记一条），再并入本次发现
            var changed = NormalizeByIdentity(entries);
            var purged = entries.RemoveAll(e =>
                SignalingServerIdentity.IsServerLedgerEntry(e.Name, e.DeviceId));
            if (purged > 0) changed = true;

            foreach (var item in live)
            {
                if (item.IsLocalMachine || string.IsNullOrWhiteSpace(item.Id)) continue;
                // 只是（可能从对端同步来的）布局槽位占位、本机没发现也没连上：不是本机发现的数据，不入台账。
                // 台账按机器各存各的：每台电脑只记自己发现过的设备，绝不共享别台的发现结果。
                if (item.IsSlotOnly) continue;
                // 信令服务是服务端，不是客户端：即使曾被虚拟局域网扫到，也不入台账
                if (SignalingServerIdentity.IsServerInventoryItem(item)) continue;

                var devId = (item.DeviceId ?? "").Trim().ToLowerInvariant();
                // 无 Id 的同名实时行：当前只有一台带 DeviceId 时归到那一台，避免再写出 peer:名字:IP 副行
                if (devId.Length == 0 && !string.IsNullOrWhiteSpace(item.Name))
                {
                    var owners = entries
                        .Where(e => !string.IsNullOrWhiteSpace(e.DeviceId)
                                    && string.Equals((e.Name ?? "").Trim(), item.Name.Trim(), StringComparison.OrdinalIgnoreCase)
                                    && MacsCompatible(e, item))
                        .ToList();
                    if (owners.Count == 1)
                    {
                        item.DeviceId = owners[0].DeviceId.Trim().ToLowerInvariant();
                        item.Id = "dev:" + item.DeviceId;
                        devId = item.DeviceId;
                    }
                }

                var entry = entries.FirstOrDefault(e =>
                    string.Equals(e.Id, item.Id, StringComparison.Ordinal));
                if (entry is null && devId.Length > 0)
                {
                    entry = entries.FirstOrDefault(e =>
                        string.Equals((e.DeviceId ?? "").Trim(), devId, StringComparison.OrdinalIgnoreCase));
                }
                if (entry is null && !string.IsNullOrWhiteSpace(item.Name))
                {
                    // 同一台设备换发现路径会得到新 Id 时按名字复用（同 DeviceId 的不会互相抢）：
                    // 新行有设备 Id → 只认领无 Id 的同名旧条目并升级；新行无 Id → 只匹配同样无 Id 的条目。
                    // 还必须 MAC 兼容：同名但 MAC 不同就是另一台机器，不能并成一条。
                    var name = item.Name.Trim();
                    var sameNameOwners = entries.Count(e =>
                        !string.IsNullOrWhiteSpace(e.DeviceId)
                        && string.Equals((e.Name ?? "").Trim(), name, StringComparison.OrdinalIgnoreCase));
                    entry = entries.FirstOrDefault(e =>
                        (string.IsNullOrWhiteSpace(e.DeviceId)
                         || string.IsNullOrWhiteSpace(devId)
                         || string.Equals((e.DeviceId ?? "").Trim(), devId, StringComparison.OrdinalIgnoreCase))
                        && (devId.Length > 0 || string.IsNullOrWhiteSpace(e.DeviceId) || sameNameOwners == 1)
                        && string.Equals((e.Name ?? "").Trim(), name, StringComparison.OrdinalIgnoreCase)
                        && MacsCompatible(e, item));
                }
                if (entry is null)
                {
                    entry = new DeviceLedgerEntry
                    {
                        Id = item.Id,
                        DeviceId = devId,
                        Name = item.Name ?? "",
                        Kind = item.Kind,
                        AddressSource = item.AddressSource
                    };
                    entries.Add(entry);
                    changed = true;
                }

                // 设备 Id 一经识别就固定成行主键：跨发现路径稳定，同名机器互不覆盖
                if (devId.Length > 0)
                {
                    if (!string.Equals(entry.DeviceId, devId, StringComparison.OrdinalIgnoreCase))
                    {
                        entry.DeviceId = devId;
                        changed = true;
                    }
                    var stableId = "dev:" + devId;
                    if (!string.Equals(entry.Id, stableId, StringComparison.Ordinal))
                    {
                        entry.Id = stableId;
                        changed = true;
                    }
                }
                else if (string.IsNullOrWhiteSpace(entry.DeviceId) && entry.Id != item.Id)
                {
                    // 无设备 Id（旧端）时退化为跟随当前发现路径。
                    // 已经识别出设备 Id 的条目不能被无 Id 影子改回 peer: 主键。
                    entry.Id = item.Id;
                    changed = true;
                }

                var macs = Wol.WolSender.NormalizeMacs(item.Macs);
                if (entry.Name != item.Name) { entry.Name = item.Name ?? ""; changed = true; }
                // 有实测链路证据（Link / 节点实测）时以本次判定为准：同一台机器从「服务」路径
                // 被重新识别到物理网口，标签必须跟着降级，否则会永久锁死成「服务」。
                // 只有自报/服务端出口这类间接证据才沿用「只升不降」，避免标签来回闪。
                var decidedByLink = item.AddressSource is >= DeviceAddressSource.Link
                    and <= DeviceAddressSource.ProxyObserved;
                if ((decidedByLink && entry.Kind != item.Kind)
                    || (!decidedByLink && KindRank(item.Kind) < KindRank(entry.Kind)))
                {
                    entry.Kind = item.Kind;
                    changed = true;
                }
                if (item.Address == "—" && item.AddressSource == DeviceAddressSource.Unknown
                    && entry.Address is { Length: > 0 } and not "—"
                    && entry.AddressSource >= DeviceAddressSource.SelfReported)
                {
                    // 本次已确认该设备与本机没有实测链路：以前按对端自报候选记下的地址不可信，
                    // 不能继续留在列表里当「设备 IP」（两个站点同网段时会指向根本不通的地址）。
                    // 曾经实测过（Link / 节点实测）的地址保留，离线历史行仍可参考。
                    entry.Address = "—";
                    entry.AddressSource = DeviceAddressSource.Unknown;
                    changed = true;
                }
                else if (!string.IsNullOrWhiteSpace(item.Address) && item.Address != "—"
                    && entry.Address != item.Address)
                {
                    entry.Address = item.Address;
                    // 地址换了，可信度跟着换（Go 端也可能变）
                    entry.AddressSource = item.AddressSource;
                    changed = true;
                }
                else if (item.AddressSource > DeviceAddressSource.Unknown
                         && item.AddressSource < entry.AddressSource)
                {
                    // 地址没变但本次是更强的证据（数值越小越可信）
                    entry.AddressSource = item.AddressSource;
                    changed = true;
                }
                if (!string.IsNullOrWhiteSpace(item.EndpointId) && entry.EndpointId != item.EndpointId)
                {
                    entry.EndpointId = item.EndpointId;
                    changed = true;
                }
                // MAC 并集：同一台机器不同发现路径可能各报有线/无线网卡，留着唤醒更可靠
                if (macs.Count > 0)
                {
                    var union = (entry.Macs ?? [])
                        .Concat(macs)
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .ToList();
                    if (union.Count != (entry.Macs?.Count ?? 0))
                    {
                        entry.Macs = union;
                        changed = true;
                    }
                }

                // 最后在线时间按分钟粒度落盘，避免每次刷新都写文件
                if (entry.LastSeenUtc == default || (now - entry.LastSeenUtc).TotalMinutes >= 1)
                {
                    entry.LastSeenUtc = now;
                    changed = true;
                }
                // 实时行拿到台账里的 MAC：保证刚发现的设备立刻可唤醒
                if (item.Macs.Count == 0 && entry.Macs is { Count: > 0 } knownMacs)
                    item.Macs = [.. knownMacs];
            }

            // 同一台机器更换设备 Id（重装、清配置、换网卡重生成）后，台账会留下带旧 Id 的同名条目。
            // 判据：同名实时行只有一条 + 地址相同 + MAC 不冲突 → 该名字当前只对应这一台，历史条目是它自己的旧影子；
            // 同名实时行多于一条（确实有两台同名机器）或 MAC 明确冲突 → 一条都不动，宁可多一行也不认错机器。
            foreach (var group in live
                         .Where(i => !string.IsNullOrWhiteSpace(i.Name))
                         .GroupBy(i => i.Name.Trim(), StringComparer.OrdinalIgnoreCase))
            {
                if (group.Count() != 1) continue;
                var item = group.First();
                var name = group.Key;
                var address = (item.Address ?? "").Trim();
                var stale = entries
                    .Where(e => !string.Equals(e.Id, item.Id, StringComparison.Ordinal)
                                && string.Equals((e.Name ?? "").Trim(), name, StringComparison.OrdinalIgnoreCase)
                                && string.Equals((e.Address ?? "").Trim(), address, StringComparison.OrdinalIgnoreCase)
                                && MacsCompatible(e, item))
                    .ToList();
                foreach (var old in stale)
                {
                    entries.Remove(old);
                    changed = true;
                }
            }

            var liveIds = new HashSet<string>(
                live.Where(i => !string.IsNullOrWhiteSpace(i.Id)).Select(i => i.Id),
                StringComparer.Ordinal);
            var liveDeviceIds = new HashSet<string>(
                live.Select(i => (i.DeviceId ?? "").Trim().ToLowerInvariant())
                    .Where(id => id.Length > 0),
                StringComparer.OrdinalIgnoreCase);
            // 同名设备实时行已列出（如局域网行与服务行并存）时，不再补一条同名历史行
            var liveNames = new HashSet<string>(
                live.Where(i => !string.IsNullOrWhiteSpace(i.Name)).Select(i => i.Name.Trim()),
                StringComparer.OrdinalIgnoreCase);

            // 无设备 Id 的旧条目按名字去重；有设备 Id 的条目是确定的一台机器，
            // 即使同名也要单独保留（同名两台机器都曾被发现过）。
            var offlineNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in entries.Where(e => !liveIds.Contains(e.Id)))
            {
                var entryDeviceId = (entry.DeviceId ?? "").Trim();
                if (entryDeviceId.Length > 0)
                {
                    if (liveDeviceIds.Contains(entryDeviceId)) continue;
                }
                else
                {
                    if (liveNames.Contains(entry.Name)) continue;
                    if (!string.IsNullOrWhiteSpace(entry.Name)
                        && !offlineNames.Add(entry.Name.Trim()))
                        continue;
                }

                offline.Add(new DeviceInventoryItem
                {
                    Id = entry.Id,
                    Name = entry.Name,
                    DeviceId = entryDeviceId.ToLowerInvariant(),
                    Kind = entry.Kind,
                    Address = string.IsNullOrWhiteSpace(entry.Address) ? "—" : entry.Address,
                    AddressSource = entry.AddressSource,
                    EndpointId = entry.EndpointId,
                    Macs = [.. entry.Macs],
                    IsHistorical = true,
                    IsOnline = false,
                    LastSeenUtc = entry.LastSeenUtc,
                    StatusText = "离线"
                });
            }

            // 实时行可能又写出无 Id 副条目：合并后再收敛一次，避免台账留下同名影子
            if (NormalizeByIdentity(entries))
                changed = true;

            if (changed)
                SaveLocked(entries);
        }

        // 历史离线行排在实时行之后：实时发现的永远在前
        var result = new List<DeviceInventoryItem>(live.Count + offline.Count);
        result.AddRange(live);
        result.AddRange(offline
            .OrderByDescending(i => i.LastSeenUtc)
            .ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase));
        return result;
    }

    /// <summary>删除台账条目（下次再被发现会重新入库）。</summary>
    public bool Forget(string id)
    {
        if (string.IsNullOrWhiteSpace(id)) return false;
        lock (_gate)
        {
            var entries = LoadLocked();
            var removed = entries.RemoveAll(e => string.Equals(e.Id, id, StringComparison.Ordinal)) > 0;
            if (removed)
            {
                SaveLocked(entries);
                AppLog.Info($"设备台账：已删除 {id}");
            }

            return removed;
        }
    }

    public int Count
    {
        get { lock (_gate) return LoadLocked().Count; }
    }

    /// <summary>
    /// 历史设备页：设备管理发现过的设备，相同设备 Id 只留最新一条。
    /// 行一律 <c>IsHistorical=true</c>（只给删除 / 唤醒，不给投影与移出布局），
    /// 状态只区分当前在线或离线。
    /// </summary>
    /// <param name="live">本次实时发现的清单，仅用于判定在线；可为空。</param>
    public List<DeviceInventoryItem> History(IReadOnlyList<DeviceInventoryItem>? live = null)
    {
        live ??= [];
        var liveIds = new HashSet<string>(
            live.Where(i => !string.IsNullOrWhiteSpace(i.Id)).Select(i => i.Id),
            StringComparer.Ordinal);
        var liveDeviceIds = new HashSet<string>(
            live.Select(i => (i.DeviceId ?? "").Trim().ToLowerInvariant()).Where(id => id.Length > 0),
            StringComparer.OrdinalIgnoreCase);
        var liveNames = new HashSet<string>(
            live.Where(i => !string.IsNullOrWhiteSpace(i.Name)).Select(i => i.Name.Trim()),
            StringComparer.OrdinalIgnoreCase);

        var rows = new List<DeviceInventoryItem>();
        lock (_gate)
        {
            var entries = LoadLocked();
            // 旧版本按发现路径各记一条，展示前必须收敛，绝不能出现重复的两行
            var historyChanged = NormalizeByIdentity(entries);
            if (entries.RemoveAll(e => SignalingServerIdentity.IsServerLedgerEntry(e.Name, e.DeviceId)) > 0)
                historyChanged = true;
            if (historyChanged)
                SaveLocked(entries);

            foreach (var entry in entries)
            {
                if (entry is null || string.IsNullOrWhiteSpace(entry.Id)) continue;
                if (SignalingServerIdentity.IsServerLedgerEntry(entry.Name, entry.DeviceId))
                    continue;
                var devId = (entry.DeviceId ?? "").Trim().ToLowerInvariant();
                var name = (entry.Name ?? "").Trim();
                // 有设备 Id 的按设备 Id 认（同名两台机器各算一台）；无 Id 的旧条目才退化为按 Id/名字认
                var online = devId.Length > 0
                    ? liveDeviceIds.Contains(devId) || liveIds.Contains(entry.Id)
                    : liveIds.Contains(entry.Id) || (name.Length > 0 && liveNames.Contains(name));
                // 设备 Id 缺失/换过（旧端、重装）时按「同名 + MAC 相交」认同一台：同名不同 MAC 是另一台机器
                if (!online && name.Length > 0 && liveNames.Contains(name)
                    && live.Any(l => string.Equals((l.Name ?? "").Trim(), name, StringComparison.OrdinalIgnoreCase)
                                     && HasSharedMac(entry, l)))
                    online = true;

                var liveMatch = FindLiveMatch(live, entry, devId, name);
                var item = new DeviceInventoryItem
                {
                    Id = entry.Id,
                    Name = entry.Name ?? "",
                    DeviceId = devId,
                    Kind = entry.Kind,
                    Address = string.IsNullOrWhiteSpace(entry.Address) ? "—" : entry.Address,
                    AddressSource = entry.AddressSource,
                    EndpointId = entry.EndpointId,
                    Macs = [.. entry.Macs],
                    IsHistorical = true,
                    IsOnline = online,
                    LastSeenUtc = entry.LastSeenUtc,
                    StatusText = online ? "在线" : "离线"
                };
                if (liveMatch != null)
                {
                    item.Kinds = liveMatch.Kinds;
                    item.Peer = liveMatch.Peer;
                    if (!string.IsNullOrWhiteSpace(liveMatch.Address) && liveMatch.Address != "—")
                        item.Address = liveMatch.Address;
                    item.AddressDisplay = liveMatch.AddressDisplay;
                    item.AddressSource = liveMatch.AddressSource;
                }

                rows.Add(item);
            }
        }

        // 在线的排前面，其次按最近在线时间倒序
        var ordered = rows
            .OrderByDescending(r => r.IsOnline)
            .ThenByDescending(r => r.LastSeenUtc)
            .ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        DeviceInventoryBuilder.EnsureChannelRows(ordered);
        return CollapseHistoryByDeviceId(ordered);
    }

    /// <summary>相同设备 Id 只保留最近一条；没有设备 Id 的旧条目仍按自身主键保留。</summary>
    private static List<DeviceInventoryItem> CollapseHistoryByDeviceId(List<DeviceInventoryItem> rows)
    {
        var kept = new List<DeviceInventoryItem>(rows.Count);
        var indexById = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in rows)
        {
            var id = (row.DeviceId ?? "").Trim();
            if (id.Length == 0)
            {
                kept.Add(row);
                continue;
            }

            if (!indexById.TryGetValue(id, out var hit))
            {
                indexById[id] = kept.Count;
                kept.Add(row);
                continue;
            }

            if (row.LastSeenUtc > kept[hit].LastSeenUtc)
                kept[hit] = row;
        }

        return kept;
    }

    private static DeviceInventoryItem? FindLiveMatch(
        IReadOnlyList<DeviceInventoryItem> live,
        DeviceLedgerEntry entry,
        string devId,
        string name)
    {
        foreach (var item in live)
        {
            var liveDevId = (item.DeviceId ?? "").Trim();
            if (devId.Length > 0 && liveDevId.Length > 0
                && string.Equals(devId, liveDevId, StringComparison.OrdinalIgnoreCase))
                return item;
            if (string.Equals(item.Id, entry.Id, StringComparison.Ordinal))
                return item;
            if (name.Length > 0
                && string.Equals((item.Name ?? "").Trim(), name, StringComparison.OrdinalIgnoreCase)
                && HasSharedMac(entry, item))
                return item;
        }

        // 无设备 Id 的旧影子：同名且当前只有一台实时设备时，跟那一台走，避免历史页再拆一行。
        if (devId.Length == 0 && name.Length > 0)
        {
            var liveSameName = live.Where(i =>
                    string.Equals((i.Name ?? "").Trim(), name, StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (liveSameName.Count == 1 && MacsCompatible(entry, liveSameName[0]))
                return liveSameName[0];
        }

        return null;
    }

    /// <summary>台账归并优先级：服务优先，其次本地，最后远程（数值越小越优先）。</summary>
    private static int KindRank(int kind) => kind switch
    {
        DeviceInventoryItem.KindService => 0,
        DeviceInventoryItem.KindLocal => 1,
        _ => 2
    };

    /// <summary>
    /// 收敛台账里的重复条目。
    /// 顺序很关键：<b>先按设备 Id 归并</b>，再只对「没有设备 Id 的旧条目」按机器名并入同名条目。
    /// 反之会误伤同名但确实是两台不同机器（两个不同设备 Id）的情形——那正是要靠设备 Id 分开的。
    /// </summary>
    private static bool NormalizeByIdentity(List<DeviceLedgerEntry> entries)
    {
        if (entries.Count < 2) return false;

        var changed = false;

        // 0) 已有设备 Id 的条目主键必须是 dev:，避免无 Id 影子把主键改回 peer:
        foreach (var entry in entries)
        {
            var id = (entry.DeviceId ?? "").Trim().ToLowerInvariant();
            if (id.Length == 0) continue;
            var stableId = "dev:" + id;
            if (string.Equals(entry.Id, stableId, StringComparison.Ordinal)) continue;
            entry.Id = stableId;
            changed = true;
        }

        // 1) 同一设备 Id 的多条 → 一条（历史版本按发现路径各记一条留下的）
        var byDevice = entries
            .Where(e => !string.IsNullOrWhiteSpace(e.DeviceId))
            .GroupBy(e => e.DeviceId.Trim(), StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() > 1)
            .ToList();
        foreach (var group in byDevice)
        {
            var ordered = group
                .OrderBy(e => KindRank(e.Kind))
                .ThenByDescending(e => e.LastSeenUtc)
                .ThenBy(e => e.Id, StringComparer.Ordinal)
                .ToList();
            var keep = ordered[0];
            MergeFields(keep, ordered);
            keep.Id = "dev:" + keep.DeviceId.Trim().ToLowerInvariant();
            foreach (var duplicate in ordered.Skip(1))
                entries.Remove(duplicate);
            changed = true;
        }

        // 2) 没有设备 Id 的旧条目：只有「同名且带设备 Id 的条目恰好一条」时才并入，
        //    否则保持独立（同名多台机器无法判断归属，宁可不合也不能认错）。
        var legacy = entries.Where(e => string.IsNullOrWhiteSpace(e.DeviceId)).ToList();
        if (legacy.Count > 0)
        {
            var ownedByName = entries
                .Where(e => !string.IsNullOrWhiteSpace(e.DeviceId) && !string.IsNullOrWhiteSpace(e.Name))
                .GroupBy(e => e.Name.Trim(), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);

            foreach (var group in legacy
                         .Where(e => !string.IsNullOrWhiteSpace(e.Name))
                         .GroupBy(e => e.Name.Trim(), StringComparer.OrdinalIgnoreCase)
                         .Select(g => g.ToList())
                         .ToList())
            {
                var rest = new List<DeviceLedgerEntry>(group);
                List<DeviceLedgerEntry>? owners = null;
                if (ownedByName.TryGetValue(group[0].Name.Trim(), out var found))
                {
                    owners = found;
                    if (owners.Count == 1)
                    {
                        // 只有一台带 Id 的同名条目：MAC 不冲突的旧条目才归它（同名另一台必须留着自己占行）
                        var target = owners[0];
                        var absorbed = rest.Where(e => MacsCompatible(target, e)).ToList();
                        if (absorbed.Count > 0)
                        {
                            var groupList = new List<DeviceLedgerEntry> { target };
                            groupList.AddRange(absorbed);
                            MergeFields(target, groupList);
                            foreach (var duplicate in absorbed)
                            {
                                rest.Remove(duplicate);
                                entries.Remove(duplicate);
                            }
                            changed = true;
                        }
                    }
                }

                // 没有带 Id 的同名条目：余下旧条目按 MAC 分簇收敛（同 MAC 即同一台，
                // 无 MAC 的旧条目只能自己一簇）。MAC 冲突的簇绝不合并——同名两台各占一条。
                if (owners is { Count: > 1 } || rest.Count < 2) continue;
                foreach (var cluster in rest
                             .GroupBy(e => e.Macs is { Count: > 0 } ? e.Macs[0].Trim().ToUpperInvariant() : "")
                             .Where(c => c.Count() > 1)
                             .ToList())
                {
                    var ordered = cluster
                        .OrderBy(e => KindRank(e.Kind))
                        .ThenByDescending(e => e.LastSeenUtc)
                        .ThenBy(e => e.Id, StringComparer.Ordinal)
                        .ToList();
                    var keep = ordered[0];
                    MergeFields(keep, ordered);
                    foreach (var duplicate in ordered.Skip(1))
                        entries.Remove(duplicate);
                    changed = true;
                }
            }
        }

        // 3) 同名、设备 Id 不同，但两边记录的 MAC 确实相交 → 同一台机器换了设备 Id（重装/清配置后重新生成），
        //    并入最近一次看到的那条。两条都无 MAC 或 MAC 不同则不动，宁可多一行也不认错机器。
        foreach (var group in entries
                     .Where(e => !string.IsNullOrWhiteSpace(e.DeviceId) && !string.IsNullOrWhiteSpace(e.Name))
                     .GroupBy(e => e.Name.Trim(), StringComparer.OrdinalIgnoreCase)
                     .Where(g => g.Count() > 1)
                     .ToList())
        {
            var ordered = group
                .OrderByDescending(e => e.LastSeenUtc)
                .ThenBy(e => e.Id, StringComparer.Ordinal)
                .ToList();
            var keep = ordered[0];
            var absorbed = ordered.Skip(1).Where(e => HasSharedMac(keep, e)).ToList();
            if (absorbed.Count == 0) continue;
            var merged = new List<DeviceLedgerEntry> { keep };
            merged.AddRange(absorbed);
            MergeFields(keep, merged);
            foreach (var duplicate in absorbed)
                entries.Remove(duplicate);
            changed = true;
        }

        return changed;
    }

    /// <summary>MAC 是否兼容（任一方没有 MAC 视为无从判定，按兼容处理；双方都有则必须相交）。</summary>
    private static bool MacsCompatible(DeviceLedgerEntry entry, DeviceInventoryItem item)
    {
        if (entry.Macs is not { Count: > 0 }) return true;
        if (item.Macs is not { Count: > 0 }) return true;
        return entry.Macs.Intersect(item.Macs, StringComparer.OrdinalIgnoreCase).Any();
    }

    private static bool MacsCompatible(DeviceLedgerEntry left, DeviceLedgerEntry right)
    {
        if (left.Macs is not { Count: > 0 }) return true;
        if (right.Macs is not { Count: > 0 }) return true;
        return left.Macs.Intersect(right.Macs, StringComparer.OrdinalIgnoreCase).Any();
    }

    /// <summary>两边都记录过 MAC 且确有重合：可判定为同一台（同网卡/同机箱）。</summary>
    private static bool HasSharedMac(DeviceLedgerEntry entry, DeviceInventoryItem item)
    {
        if (entry.Macs is not { Count: > 0 } left) return false;
        if (item.Macs is not { Count: > 0 } right) return false;
        return left.Intersect(right, StringComparer.OrdinalIgnoreCase).Any();
    }

    /// <summary>两条台账条目都记录过 MAC 且确有重合。</summary>
    private static bool HasSharedMac(DeviceLedgerEntry left, DeviceLedgerEntry right)
    {
        if (left.Macs is not { Count: > 0 } a) return false;
        if (right.Macs is not { Count: > 0 } b) return false;
        return a.Intersect(b, StringComparer.OrdinalIgnoreCase).Any();
    }

    /// <summary>把一组条目里「更好的值」并到 keep 上：地址/端点取首个有效，MAC 取并集，时间取最新。</summary>
    private static void MergeFields(DeviceLedgerEntry keep, IReadOnlyList<DeviceLedgerEntry> group)
    {
        var address = group
            .Select(e => e.Address)
            .FirstOrDefault(a => !string.IsNullOrWhiteSpace(a) && a != "—");
        if (!string.IsNullOrWhiteSpace(address))
            keep.Address = address;

        var endpointId = group
            .Select(e => e.EndpointId)
            .FirstOrDefault(id => !string.IsNullOrWhiteSpace(id));
        if (!string.IsNullOrWhiteSpace(endpointId))
            keep.EndpointId = endpointId;

        var deviceId = group
            .Select(e => e.DeviceId)
            .FirstOrDefault(id => !string.IsNullOrWhiteSpace(id));
        if (!string.IsNullOrWhiteSpace(deviceId))
            keep.DeviceId = deviceId.Trim().ToLowerInvariant();

        var macs = group
            .SelectMany(e => e.Macs ?? [])
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (macs.Count > 0)
            keep.Macs = macs;

        var lastSeen = group.Max(e => e.LastSeenUtc);
        if (lastSeen > keep.LastSeenUtc)
            keep.LastSeenUtc = lastSeen;
    }

    private List<DeviceLedgerEntry> LoadLocked()
    {
        if (_entries != null) return _entries;

        var list = new List<DeviceLedgerEntry>();
        try
        {
            var path = _filePath;
            if (File.Exists(path))
            {
                var json = File.ReadAllText(path);
                var loaded = JsonSerializer.Deserialize<List<DeviceLedgerEntry>>(json, Json);
                if (loaded is { Count: > 0 })
                {
                    foreach (var e in loaded)
                    {
                        if (e is null || string.IsNullOrWhiteSpace(e.Id)) continue;
                        e.Name ??= "";
                        e.DeviceId ??= "";
                        e.Address ??= "";
                        e.EndpointId ??= "";
                        e.Macs ??= [];
                        list.Add(e);
                    }
                }
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn($"设备台账读取失败：{ex.Message}");
        }

        _entries = list;
        return _entries;
    }

    private void SaveLocked(List<DeviceLedgerEntry> entries)
    {
        try
        {
            var path = _filePath;
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);
            // 上限保护：只保留最近 500 台，避免无限膨胀
            var snapshot = entries
                .OrderByDescending(e => e.LastSeenUtc)
                .Take(500)
                .ToList();
            if (snapshot.Count != entries.Count)
            {
                entries.Clear();
                entries.AddRange(snapshot);
            }

            File.WriteAllText(path, JsonSerializer.Serialize(entries, Json));
        }
        catch (Exception ex)
        {
            AppLog.Warn($"设备台账写入失败：{ex.Message}");
        }
    }
}
