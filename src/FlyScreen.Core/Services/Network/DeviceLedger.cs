using System.Text.Json;
using System.Text.Json.Serialization;
using FlyScreen.Models;
using FlyScreen.Services;

namespace FlyScreen.Services.Network;

/// <summary>台账条目：一台被发现过的设备（本机自身不入账）。</summary>
public sealed class DeviceLedgerEntry
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public int Kind { get; set; }
    public string Address { get; set; } = "";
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
            // 先按机器名收敛历史重复（旧版本按发现路径各记一条），再并入本次发现
            var changed = NormalizeByName(entries);

            foreach (var item in live)
            {
                if (item.IsLocalMachine || string.IsNullOrWhiteSpace(item.Id)) continue;

                var entry = entries.FirstOrDefault(e =>
                    string.Equals(e.Id, item.Id, StringComparison.Ordinal));
                if (entry is null && !string.IsNullOrWhiteSpace(item.Name))
                {
                    // 同一台设备换发现路径会得到新 Id；按名字复用已有条目，避免台账里堆成多行
                    entry = entries.FirstOrDefault(e =>
                        string.Equals((e.Name ?? "").Trim(), item.Name.Trim(), StringComparison.OrdinalIgnoreCase));
                }
                if (entry is null)
                {
                    entry = new DeviceLedgerEntry
                    {
                        Id = item.Id,
                        Name = item.Name ?? "",
                        Kind = item.Kind
                    };
                    entries.Add(entry);
                    changed = true;
                }
                else if (entry.Id != item.Id)
                {
                    // Id 跟随当前发现路径，保证「删除」按列表里这一行的 Id 一次删净
                    entry.Id = item.Id;
                    changed = true;
                }

                var macs = Wol.WolSender.NormalizeMacs(item.Macs);
                if (entry.Name != item.Name) { entry.Name = item.Name ?? ""; changed = true; }
                // 类型只升不降（服务 > 本地 > 远程）：同一台机器换发现路径时，标签稳定下来
                if (KindRank(item.Kind) < KindRank(entry.Kind))
                {
                    entry.Kind = item.Kind;
                    changed = true;
                }
                if (!string.IsNullOrWhiteSpace(item.Address) && item.Address != "—"
                    && entry.Address != item.Address)
                {
                    entry.Address = item.Address;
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

            var liveIds = new HashSet<string>(
                live.Where(i => !string.IsNullOrWhiteSpace(i.Id)).Select(i => i.Id),
                StringComparer.Ordinal);
            // 同名设备实时行已列出（如局域网行与服务行并存）时，不再补一条同名历史行
            var liveNames = new HashSet<string>(
                live.Where(i => !string.IsNullOrWhiteSpace(i.Name)).Select(i => i.Name.Trim()),
                StringComparer.OrdinalIgnoreCase);

            // 同名设备只补一条历史行：同一台机器可能因不同发现路径在台账里留下多个条目，
            // 若逐个输出，设备管理会出现「服务×2 + 本地 + 远程」四行。
            var offlineNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in entries.Where(e => !liveIds.Contains(e.Id)))
            {
                if (liveNames.Contains(entry.Name)) continue;
                if (!string.IsNullOrWhiteSpace(entry.Name)
                    && !offlineNames.Add(entry.Name.Trim()))
                    continue;
                offline.Add(new DeviceInventoryItem
                {
                    Id = entry.Id,
                    Name = entry.Name,
                    Kind = entry.Kind,
                    Address = string.IsNullOrWhiteSpace(entry.Address) ? "—" : entry.Address,
                    EndpointId = entry.EndpointId,
                    Macs = [.. entry.Macs],
                    IsHistorical = true,
                    IsOnline = false,
                    LastSeenUtc = entry.LastSeenUtc,
                    StatusText = FormatOfflineStatus(entry.LastSeenUtc)
                });
            }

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

    /// <summary>台账归并优先级：服务优先，其次本地，最后远程（数值越小越优先）。</summary>
    private static int KindRank(int kind) => kind switch
    {
        DeviceInventoryItem.KindService => 0,
        DeviceInventoryItem.KindLocal => 1,
        _ => 2
    };

    /// <summary>
    /// 同一台设备的多个台账条目按机器名归并为一条：
    /// 名称相同即视为同一台机器（FlyScreen 以 MachineName 作设备标识）。
    /// 保留「服务」类型那条，地址/端点取首个有值的，MAC 取并集，时间取最新。
    /// </summary>
    private static bool NormalizeByName(List<DeviceLedgerEntry> entries)
    {
        if (entries.Count < 2) return false;

        var groups = entries
            .Where(e => !string.IsNullOrWhiteSpace(e.Name))
            .GroupBy(e => e.Name.Trim(), StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() > 1)
            .ToList();
        if (groups.Count == 0) return false;

        foreach (var group in groups)
        {
            var ordered = group
                .OrderBy(e => KindRank(e.Kind))
                .ThenByDescending(e => e.LastSeenUtc)
                .ThenBy(e => e.Id, StringComparer.Ordinal)
                .ToList();
            var keep = ordered[0];

            var address = ordered
                .Select(e => e.Address)
                .FirstOrDefault(a => !string.IsNullOrWhiteSpace(a) && a != "—");
            if (!string.IsNullOrWhiteSpace(address))
                keep.Address = address;

            var endpointId = ordered
                .Select(e => e.EndpointId)
                .FirstOrDefault(id => !string.IsNullOrWhiteSpace(id));
            if (!string.IsNullOrWhiteSpace(endpointId))
                keep.EndpointId = endpointId;

            var macs = ordered
                .SelectMany(e => e.Macs ?? [])
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (macs.Count > 0)
                keep.Macs = macs;

            var lastSeen = ordered.Max(e => e.LastSeenUtc);
            if (lastSeen > keep.LastSeenUtc)
                keep.LastSeenUtc = lastSeen;

            foreach (var duplicate in ordered.Skip(1))
                entries.Remove(duplicate);
        }

        return true;
    }

    private static string FormatOfflineStatus(DateTime lastSeenUtc)
    {
        var local = lastSeenUtc == default
            ? (DateTime?)null
            : lastSeenUtc.ToLocalTime();
        return local is { } t
            ? $"离线 · 历史设备 · 上次在线 {t:MM-dd HH:mm}"
            : "离线 · 历史设备";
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
