using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using FlyScreen.Relay.Models;
using FlyScreen.Relay.Options;
using FlyScreen.Services.Network;
using Microsoft.Extensions.Options;

namespace FlyScreen.Relay.Services;

public sealed class DeviceConnection
{
    public required string ConnectionId { get; init; }
    public required string DeviceId { get; init; }
    public required string RoomId { get; init; }
    public required WebSocket Socket { get; init; }
    public required CancellationTokenSource Lifetime { get; init; }
    public string Name { get; set; } = "";
    public string? Platform { get; set; }
    public string? PublicKey { get; set; }
    public int? TcpPort { get; set; }
    public List<AddressCandidate> Candidates { get; set; } = [];
    public string? RemoteAddress { get; set; }
    /// <summary>非空 = 该连接由中继节点代持（同设备可同时存在直连 + 代持两条连接）。</summary>
    public string? ProxyNodeId { get; set; }
    public string? ProxyNodeName { get; set; }
    /// <summary>hello 上报的网卡（topology.v1，可为空）。</summary>
    public List<NicDescriptor> Nics { get; set; } = [];
    public List<string> CachedWakeMacs { get; set; } = [];
    /// <summary>hello 上报的物理广播域世代。</summary>
    public List<string> LanEpochIds { get; set; } = [];
    public RelayRoles? Roles { get; set; }
    /// <summary>最近一次 topology.report（动态可达性）；null = 客户端未上报。</summary>
    public TopologyReport? Topology { get; set; }
    public DateTimeOffset TopologyAt { get; set; }
    /// <summary>上一次接受上报的时间（连接级限流，防刷）。</summary>
    public DateTimeOffset TopologyReportedAt { get; set; }
    public DateTimeOffset ConnectedAt { get; init; } = DateTimeOffset.UtcNow;
    public DateTimeOffset LastSeen { get; set; } = DateTimeOffset.UtcNow;
    public long BytesSent { get; set; }
    public long BytesReceived { get; set; }

    /// <summary>当前占用的中继会话（一设备可有多个，用 ConcurrentDictionary）。</summary>
    public ConcurrentDictionary<string, byte> RelaySessions { get; } = new(StringComparer.OrdinalIgnoreCase);

    private readonly SemaphoreSlim _sendLock = new(1, 1);
    private int _textSendWaiters;
    private int _audioBinaryWaiters;
    private int _mediaBinaryWaiters;

    public async Task SendTextAsync(string json, CancellationToken ct = default)
    {
        var bytes = Encoding.UTF8.GetBytes(json);
        Interlocked.Increment(ref _textSendWaiters);
        try
        {
            await _sendLock.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                if (Socket.State != WebSocketState.Open) return;
                await Socket.SendAsync(bytes, WebSocketMessageType.Text, true, ct).ConfigureAwait(false);
                BytesSent += bytes.Length;
            }
            finally
            {
                _sendLock.Release();
            }
        }
        finally
        {
            Interlocked.Decrement(ref _textSendWaiters);
        }
    }

    public async Task SendBinaryAsync(ReadOnlyMemory<byte> payload, CancellationToken ct = default)
    {
        var inner = payload.Length > 17 ? payload.Span[17] : (byte)0;
        var audio = payload.Length > 17 && AudioMessageTypes.IsAudio((MessageType)inner);
        var video = payload.Length > 17 && MediaMessageTypes.IsMedia((MessageType)inner);
        if (audio)
            Interlocked.Increment(ref _audioBinaryWaiters);
        else if (video)
            Interlocked.Increment(ref _mediaBinaryWaiters);
        try
        {
            while (true)
            {
                while (ShouldYieldRelaySend(audio, video))
                    await Task.Delay(1, ct).ConfigureAwait(false);

                await _sendLock.WaitAsync(ct).ConfigureAwait(false);
                if (ShouldYieldRelaySend(audio, video))
                {
                    _sendLock.Release();
                    continue;
                }

                try
                {
                    if (Socket.State != WebSocketState.Open) return;
                    await Socket.SendAsync(payload, WebSocketMessageType.Binary, true, ct).ConfigureAwait(false);
                    BytesSent += payload.Length;
                    return;
                }
                finally
                {
                    _sendLock.Release();
                }
            }
        }
        finally
        {
            if (audio)
                Interlocked.Decrement(ref _audioBinaryWaiters);
            else if (video)
                Interlocked.Decrement(ref _mediaBinaryWaiters);
        }
    }

    /// <summary>信令优先，其次声音，再画面，最后其余二进制。</summary>
    private bool ShouldYieldRelaySend(bool audio, bool video)
    {
        if (Volatile.Read(ref _textSendWaiters) > 0) return true;
        if (!audio && Volatile.Read(ref _audioBinaryWaiters) > 0) return true;
        if (!audio && !video && Volatile.Read(ref _mediaBinaryWaiters) > 0) return true;
        return false;
    }

    public DeviceDto ToDto() => new()
    {
        Id = DeviceId,
        Name = Name,
        RoomId = RoomId,
        Online = Socket.State == WebSocketState.Open,
        Platform = Platform,
        PublicKey = PublicKey,
        TcpPort = TcpPort,
        Candidates = Candidates.Count == 0 ? null : [.. Candidates],
        LastSeen = LastSeen,
        RemoteAddress = RemoteAddress,
        Macs = WakeMacs()
    };

    /// <summary>有线网卡 MAC 优先；没有有线时才退回无线。没有则 null。</summary>
    public List<string>? WakeMacs()
    {
        var wired = new List<string>();
        var wifi = new List<string>();
        foreach (var mac in CachedWakeMacs)
        {
            var normalized = WolService.NormalizeMac(mac);
            if (normalized is null) continue;
            if (!wired.Contains(normalized, StringComparer.OrdinalIgnoreCase)) wired.Add(normalized);
        }

        foreach (var nic in Nics)
        {
            var mac = WolService.NormalizeMac(nic.Mac);
            if (mac is null) continue;
            if (nic.Kind == "physical")
            {
                if (!wired.Contains(mac, StringComparer.OrdinalIgnoreCase)) wired.Add(mac);
            }
            else if (nic.Kind == "wifi")
            {
                if (!wifi.Contains(mac, StringComparer.OrdinalIgnoreCase)) wifi.Add(mac);
            }
        }

        var list = wired.Count > 0 ? wired : wifi;
        return list.Count == 0 ? null : list;
    }
}

public sealed class DeviceRegistry
{
    private readonly ConcurrentDictionary<string, DeviceConnection> _byConnection = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, string> _deviceToConnection = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, ConcurrentDictionary<string, byte>> _rooms = new(StringComparer.Ordinal);
    private readonly IOptionsMonitor<RelayOptions> _options;
    private readonly RelayStore _store;
    private readonly AdminChangeNotifier _adminNotify;
    private readonly ILogger<DeviceRegistry> _log;
    private long _topologyRevision;

    public DeviceRegistry(
        IOptionsMonitor<RelayOptions> options,
        RelayStore store,
        AdminChangeNotifier adminNotify,
        ILogger<DeviceRegistry> log)
    {
        _options = options;
        _store = store;
        _adminNotify = adminNotify;
        _log = log;
    }

    public int OnlineCount => _byConnection.Count;
    public int RoomCount => _rooms.Count;

    public bool ContainsRoom(string? roomId)
        => !string.IsNullOrEmpty(roomId) && _rooms.ContainsKey(roomId);

    public static string HashRoomKey(string roomKey)
    {
        var raw = (roomKey ?? "").Trim();
        if (raw.Length == 0) raw = "default";
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(raw));
        return Convert.ToHexString(hash)[..16].ToLowerInvariant();
    }

    public DeviceConnection Register(
        string connectionId,
        WebSocket socket,
        WireMessage hello,
        string? remoteAddress)
    {
        var opts = _options.CurrentValue;
        var deviceId = NormalizeDeviceId(hello.DeviceId);
        var roomId = HashRoomKey(hello.RoomKey ?? "");
        var name = string.IsNullOrWhiteSpace(hello.Name) ? deviceId[..Math.Min(8, deviceId.Length)] : hello.Name!.Trim();
        if (name.Length > 200) name = name[..200];

        var proxyNodeId = NormalizeProxyNodeId(hello.ProxyNode?.DeviceId);

        if (_rooms.TryGetValue(roomId, out var existing) && existing.Count >= opts.MaxDevicesPerRoom
            && !_deviceToConnection.ContainsKey(deviceId))
        {
            throw new InvalidOperationException($"房间已满（上限 {opts.MaxDevicesPerRoom}）");
        }

        // 同 deviceId：同路径（都直连 / 都由同一节点代持）视为重连，踢旧；
        // 不同路径（直连 ↔ 代持）并存，避免互踢导致「经中继节点 + 信令服务」链路闪断。
        if (_deviceToConnection.TryGetValue(deviceId, out var oldConnId))
        {
            _byConnection.TryGetValue(oldConnId, out var old);
            if (old is not null && SameRegistrationPath(old.ProxyNodeId, proxyNodeId))
            {
                if (_byConnection.TryRemove(oldConnId, out var removed))
                {
                    _log.LogInformation("设备 {DeviceId} 重连，关闭旧连接 {Old}", deviceId, oldConnId);
                    try { removed.Lifetime.Cancel(); } catch { /* ignore */ }
                    if (FindConnections(deviceId).Count == 0)
                        RemoveFromRoom(removed.RoomId, removed.DeviceId);
                }
            }
            else if (old is not null)
            {
                _log.LogInformation(
                    "设备 {DeviceId} 已有 {OldPath} 连接，新增 {NewPath} 连接（并存）",
                    deviceId,
                    string.IsNullOrWhiteSpace(old.ProxyNodeId) ? "直连" : $"代持({old.ProxyNodeId})",
                    proxyNodeId.Length == 0 ? "直连" : $"代持({proxyNodeId})");
            }
        }

        var conn = new DeviceConnection
        {
            ConnectionId = connectionId,
            DeviceId = deviceId,
            RoomId = roomId,
            Socket = socket,
            Lifetime = new CancellationTokenSource(),
            Name = name,
            Platform = hello.Platform,
            PublicKey = hello.PublicKey,
            TcpPort = hello.TcpPort,
            Candidates = hello.Candidates ?? [],
            RemoteAddress = remoteAddress,
            ProxyNodeId = proxyNodeId.Length == 0 ? null : proxyNodeId,
            ProxyNodeName = proxyNodeId.Length == 0 ? null : (hello.ProxyNode?.Name ?? "").Trim(),
            Nics = NormalizeNics(hello.Nics),
            CachedWakeMacs = NormalizeMacList(hello.WakeMacs),
            LanEpochIds = NormalizeEpochs(hello.LanEpochIds),
            Roles = hello.Roles
        };
        if (conn.CachedWakeMacs.Count == 0)
            conn.CachedWakeMacs = conn.WakeMacs() ?? [];

        _byConnection[connectionId] = conn;
        // 主连接优先直连：代注册连接后到不抢占直连
        _deviceToConnection[deviceId] = ResolvePrimaryConnectionId(deviceId, conn);
        var room = _rooms.GetOrAdd(roomId, _ => new ConcurrentDictionary<string, byte>(StringComparer.OrdinalIgnoreCase));
        room[deviceId] = 0;

        var roomNo = name;
        if (string.Equals(_deviceToConnection[deviceId], connectionId, StringComparison.Ordinal))
        {
            try
            {
                roomNo = _store.EnsureRoom(roomId, name, deviceId);
                _store.UpsertDevice(conn);
            }
            catch (Exception ex)
            {
                _log.LogWarning(ex, "写入注册库失败 {DeviceId}", deviceId);
            }
        }

        _log.LogInformation("设备注册 {DeviceId} name={Name} roomNo={RoomNo} room={Room} from={Remote} path={Path}",
            deviceId, name, roomNo, roomId, remoteAddress, conn.ProxyNodeId is null ? "direct" : $"proxy:{conn.ProxyNodeId}");
        _adminNotify.Notify();
        return conn;
    }

    /// <summary>deviceId 规范：去空白、限长 64（与 devices.device_id 列一致）。</summary>
    private string NormalizeDeviceId(string? raw)
    {
        var id = (raw ?? "").Trim();
        if (id.Length == 0) return Guid.NewGuid().ToString("N");
        if (id.Length > 64)
        {
            _log.LogWarning("设备 Id 超长（{Len}），按 64 截断 {Id}", id.Length, id[..16]);
            id = id[..64];
        }

        return id;
    }

    private static string NormalizeProxyNodeId(string? raw)
    {
        var id = (raw ?? "").Trim();
        return id.Length > 64 ? id[..64] : id;
    }

    private static bool SameRegistrationPath(string? a, string? b)
        => string.Equals((a ?? "").Trim(), (b ?? "").Trim(), StringComparison.OrdinalIgnoreCase);

    private static List<NicDescriptor> NormalizeNics(List<NicDescriptor>? nics)
    {
        if (nics is not { Count: > 0 }) return [];
        return nics
            .Where(n => n is not null && !string.IsNullOrWhiteSpace(n.Ipv4))
            .Take(32)
            .Select(n => new NicDescriptor
            {
                Kind = Trim(n.Kind, 16),
                Name = Trim(n.Name, 64),
                Ipv4 = Trim(n.Ipv4, 64),
                Prefix = n.Prefix is >= 0 and <= 128 ? n.Prefix : null,
                Mac = Trim(n.Mac, 32),
                Provider = Trim(n.Provider, 24),
                Overlay = n.Overlay
            })
            .ToList();
    }

    private static List<string> NormalizeMacList(List<string>? macs)
    {
        var list = new List<string>();
        foreach (var text in macs ?? [])
        {
            var mac = WolService.NormalizeMac(text);
            if (mac is null) continue;
            if (!list.Contains(mac, StringComparer.OrdinalIgnoreCase)) list.Add(mac);
        }

        return list;
    }

    private static List<string> NormalizeEpochs(List<string>? epochs)
        => epochs is not { Count: > 0 }
            ? []
            : epochs.Where(e => !string.IsNullOrWhiteSpace(e))
                .Select(e => e.Trim())
                .Where(e => e.Length <= 64)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(16)
                .ToList();

    private static string? Trim(string? value, int max)
    {
        var text = (value ?? "").Trim();
        if (text.Length == 0) return null;
        return text.Length > max ? text[..max] : text;
    }

    private string ResolvePrimaryConnectionId(string deviceId, DeviceConnection candidate)
    {
        var conns = FindConnections(deviceId);
        var direct = conns.FirstOrDefault(c => string.IsNullOrWhiteSpace(c.ProxyNodeId));
        if (direct is not null) return direct.ConnectionId;
        return candidate.ConnectionId;
    }

    public void Touch(DeviceConnection conn)
        => conn.LastSeen = DateTimeOffset.UtcNow;

    /// <summary>同设备全部在线连接（直连 + 代持）。</summary>
    public IReadOnlyList<DeviceConnection> FindConnections(string deviceId)
        => _byConnection.Values
            .Where(c => string.Equals(c.DeviceId, deviceId, StringComparison.OrdinalIgnoreCase))
            .ToList();

    /// <summary>房间内全部在线连接（含代持备份连接），供拓扑聚合。</summary>
    public IReadOnlyList<DeviceConnection> ListConnections(string roomId)
    {
        if (!_rooms.TryGetValue(roomId, out var set)) return [];
        var ids = set.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase);
        return _byConnection.Values.Where(c => ids.Contains(c.DeviceId)).ToList();
    }

    /// <summary>拓扑数据版本：每次上报自增，供管理页快照缓存失效。</summary>
    public long TopologyRevision => Interlocked.Read(ref _topologyRevision);

    public void UpdateTopology(DeviceConnection conn, TopologyReport report)
    {
        conn.Topology = report;
        conn.TopologyAt = DateTimeOffset.UtcNow;
        conn.LastSeen = conn.TopologyAt;
        // 上报里若带网卡/广播域/角色刷新（老端只发一次 hello），一并覆盖
        if (report.Nics is { Count: > 0 }) conn.Nics = NormalizeNics(report.Nics);
        var liveMacs = conn.WakeMacs();
        if (liveMacs is { Count: > 0 }) conn.CachedWakeMacs = liveMacs;
        if (report.LanEpochIds is { Count: > 0 }) conn.LanEpochIds = NormalizeEpochs(report.LanEpochIds);
        if (report.Roles is not null) conn.Roles = report.Roles;
        try { _store.UpsertDevice(conn); } catch { /* 拓扑刷新失败不影响在线状态 */ }
        Interlocked.Increment(ref _topologyRevision);
        // 拓扑变化不逐次唤醒管理页 SSE（1s 兜底），避免多设备周期上报打爆推送
    }

    public TopologyReport? GetTopology(string deviceId)
        => TryGetByDeviceId(deviceId, out var conn) ? conn?.Topology : null;

    public void UpdateCandidates(DeviceConnection conn, List<AddressCandidate>? candidates)
    {
        // null=忽略；空列表=清空（网卡全部失效时去掉历史 IP）
        if (candidates is null) return;
        conn.Candidates = candidates;
        conn.LastSeen = DateTimeOffset.UtcNow;
        try { _store.UpsertDevice(conn); }
        catch (Exception ex) { _log.LogDebug(ex, "更新设备候选失败 {DeviceId}", conn.DeviceId); }
        // 候选变更靠 SSE 1s 兜底刷新管理页，避免热路径狂唤
    }

    public bool TryGetByDeviceId(string deviceId, out DeviceConnection? conn)
    {
        conn = null;
        if (!_deviceToConnection.TryGetValue(deviceId, out var cid)) return false;
        return _byConnection.TryGetValue(cid, out conn);
    }

    /// <summary>在线用当前上报；离线用注册库里上次保存的有线 MAC。</summary>
    public List<string>? FindWakeMacs(string? deviceId, string roomId)
    {
        var id = (deviceId ?? "").Trim();
        if (id.Length == 0) return null;
        if (TryGetByDeviceId(id, out var live) && live is not null
            && string.Equals(live.RoomId, roomId, StringComparison.Ordinal))
            return live.WakeMacs();

        try
        {
            var stored = _store.FindDevice(id);
            if (stored is null) return null;
            if (!string.Equals(stored.RoomId, roomId, StringComparison.Ordinal)) return null;
            return stored.Macs is { Count: > 0 } ? stored.Macs : null;
        }
        catch
        {
            return null;
        }
    }

    public List<string>? FindWakeMacsAnyRoom(string? deviceId)
    {
        var id = (deviceId ?? "").Trim();
        if (id.Length == 0) return null;
        if (TryGetByDeviceId(id, out var live) && live is not null)
            return live.WakeMacs();
        try
        {
            var stored = _store.FindDevice(id);
            return stored?.Macs is { Count: > 0 } ? stored.Macs : null;
        }
        catch
        {
            return null;
        }
    }

    public bool TryGetByConnectionId(string connectionId, out DeviceConnection? conn)
        => _byConnection.TryGetValue(connectionId, out conn);

    public IReadOnlyList<DeviceDto> ListRoom(string roomId)
    {
        if (!_rooms.TryGetValue(roomId, out var set)) return [];
        var list = new List<DeviceDto>();
        foreach (var deviceId in set.Keys)
        {
            if (TryGetByDeviceId(deviceId, out var c) && c is not null)
                list.Add(c.ToDto());
        }
        return list.OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>全部在线设备（每设备一行，取主连接；直连 + 代持并存时不重复）。</summary>
    public IReadOnlyList<DeviceDto> ListAll()
        => _deviceToConnection.Values
            .Select(id => _byConnection.GetValueOrDefault(id))
            .Where(c => c is not null)
            .Select(c => c!.ToDto())
            .OrderBy(d => d.RoomId).ThenBy(d => d.Name, StringComparer.OrdinalIgnoreCase).ToList();

    public IReadOnlyList<(string RoomId, int Count)> ListRooms()
        => _rooms.Select(kv => (kv.Key, kv.Value.Count)).OrderBy(x => x.Key).ToList();

    public void Unregister(string connectionId)
    {
        if (!_byConnection.TryRemove(connectionId, out var conn)) return;

        var remaining = FindConnections(conn.DeviceId);
        if (_deviceToConnection.TryGetValue(conn.DeviceId, out var primary)
            && string.Equals(primary, connectionId, StringComparison.Ordinal))
        {
            // 主连接断开：优先提升直连备份，其次任一代持连接
            var next = remaining.FirstOrDefault(c => string.IsNullOrWhiteSpace(c.ProxyNodeId))
                       ?? remaining.FirstOrDefault();
            if (next is not null) _deviceToConnection[conn.DeviceId] = next.ConnectionId;
            else _deviceToConnection.TryRemove(conn.DeviceId, out _);
        }

        if (remaining.Count == 0)
        {
            RemoveFromRoom(conn.RoomId, conn.DeviceId);
            try
            {
                _store.Touch(conn.DeviceId, conn.LastSeen);
                _store.UpsertDevice(conn);
            }
            catch (Exception ex) { _log.LogDebug(ex, "更新离线时间失败 {DeviceId}", conn.DeviceId); }
            _log.LogInformation("设备离线 {DeviceId} room={Room}", conn.DeviceId, conn.RoomId);
        }
        else
        {
            _log.LogInformation("设备 {DeviceId} 关闭一条连接（{Path}），仍有 {Count} 条在线",
                conn.DeviceId, conn.ProxyNodeId is null ? "直连" : $"代持({conn.ProxyNodeId})", remaining.Count);
        }

        try { conn.Lifetime.Cancel(); } catch { /* ignore */ }
        _adminNotify.Notify();
    }

    public async Task<int> BroadcastRoomAsync(string roomId, string json, string? exceptDeviceId = null, CancellationToken ct = default)
    {
        if (!_rooms.TryGetValue(roomId, out var set)) return 0;
        var delivered = 0;
        foreach (var deviceId in set.Keys)
        {
            if (exceptDeviceId is not null
                && string.Equals(deviceId, exceptDeviceId, StringComparison.OrdinalIgnoreCase))
                continue;
            if (TryGetByDeviceId(deviceId, out var c) && c is not null)
            {
                try
                {
                    await c.SendTextAsync(json, ct).ConfigureAwait(false);
                    delivered++;
                }
                catch (Exception ex) { _log.LogDebug(ex, "广播失败 {DeviceId}", deviceId); }
            }
        }

        return delivered;
    }

    public async Task KickAsync(string deviceId)
    {
        if (!TryGetByDeviceId(deviceId, out var primary) || primary is null) return;
        foreach (var conn in FindConnections(deviceId))
        {
            try
            {
                await conn.SendTextAsync(JsonSerialize(new WireMessage
                {
                    Type = MessageTypes.Error,
                    Code = "kicked",
                    Message = "已被管理员踢出"
                })).ConfigureAwait(false);
                if (conn.Socket.State == WebSocketState.Open)
                    await conn.Socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "kicked", CancellationToken.None)
                        .ConfigureAwait(false);
            }
            catch { /* ignore */ }
            finally
            {
                try { conn.Lifetime.Cancel(); } catch { /* ignore */ }
                Unregister(conn.ConnectionId);
            }
        }
    }

    /// <summary>踢出在线连接（若有）并删除注册库中的设备记录。</summary>
    public async Task<bool> DeleteDeviceAsync(string deviceId)
    {
        if (string.IsNullOrWhiteSpace(deviceId)) return false;
        var wasOnline = TryGetByDeviceId(deviceId, out _);
        await KickAsync(deviceId).ConfigureAwait(false);
        var removed = false;
        try { removed = _store.DeleteDevice(deviceId); }
        catch (Exception ex) { _log.LogWarning(ex, "删除设备注册失败 {DeviceId}", deviceId); }
        if (removed || wasOnline) _adminNotify.Notify();
        return removed || wasOnline;
    }

    /// <summary>踢出房间内在线设备并删除房间及全部设备注册记录。</summary>
    public async Task<bool> DeleteRoomAsync(string roomId)
    {
        if (string.IsNullOrWhiteSpace(roomId)) return false;
        var online = ListRoom(roomId);
        foreach (var d in online)
            await KickAsync(d.Id).ConfigureAwait(false);

        var removed = false;
        try { removed = _store.DeleteRoom(roomId); }
        catch (Exception ex) { _log.LogWarning(ex, "删除房间失败 {RoomId}", roomId); }
        if (removed || online.Count > 0) _adminNotify.Notify();
        return removed || online.Count > 0;
    }

    public async Task<int> DeleteRoomsAsync(IEnumerable<string> roomIds)
    {
        var n = 0;
        foreach (var id in roomIds.Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (await DeleteRoomAsync(id).ConfigureAwait(false))
                n++;
        }
        return n;
    }

    public async Task<int> DeleteDevicesAsync(IEnumerable<string> deviceIds)
    {
        var n = 0;
        foreach (var id in deviceIds.Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (await DeleteDeviceAsync(id).ConfigureAwait(false))
                n++;
        }
        return n;
    }

    /// <summary>踢出全部在线设备并清空注册库。</summary>
    public async Task<int> ClearAllAsync()
    {
        foreach (var d in ListAll())
            await KickAsync(d.Id).ConfigureAwait(false);

        var cleared = 0;
        try { cleared = _store.ClearAll(); }
        catch (Exception ex) { _log.LogWarning(ex, "清空注册库失败"); }
        _adminNotify.Notify();
        return cleared;
    }

    private void RemoveFromRoom(string roomId, string deviceId)
    {
        if (!_rooms.TryGetValue(roomId, out var set)) return;
        set.TryRemove(deviceId, out _);
        if (set.IsEmpty) _rooms.TryRemove(roomId, out _);
    }

    public static string JsonSerialize(WireMessage msg)
        => System.Text.Json.JsonSerializer.Serialize(msg, Wire.JsonOptions);
}
