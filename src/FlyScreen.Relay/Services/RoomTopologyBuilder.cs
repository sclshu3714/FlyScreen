using System.Collections.Concurrent;
using System.Net;
using System.Text;
using FlyScreen.Relay.Models;
using FlyScreen.Relay.Options;
using Microsoft.Extensions.Options;

namespace FlyScreen.Relay.Services;

/// <summary>
/// 房间拓扑聚合：把在线连接（直连 + 代持）、客户端实测上报、中继会话合成一张图。
/// 纯内存计算，O(n²)，房间上限 64 时约 2000 对；按 revision 缓存，避免 SSE 每秒重算。
/// </summary>
public sealed class RoomTopologyBuilder
{
    private static readonly string[] OverlayProviders =
        ["tailscale", "zerotier", "oray", "wireguard", "openvpn", "other"];

    private readonly DeviceRegistry _devices;
    private readonly AdminCatalog _catalog;
    private readonly RelaySessionManager _sessions;
    private readonly IOptionsMonitor<RelayOptions> _options;
    private readonly ConcurrentDictionary<string, CacheEntry> _cache = new(StringComparer.Ordinal);

    public RoomTopologyBuilder(
        DeviceRegistry devices,
        AdminCatalog catalog,
        RelaySessionManager sessions,
        IOptionsMonitor<RelayOptions> options)
    {
        _devices = devices;
        _catalog = catalog;
        _sessions = sessions;
        _options = options;
    }

    public RoomTopologySnapshot? Build(string roomId, long adminRevision)
    {
        if (string.IsNullOrWhiteSpace(roomId)) return null;
        var room = _catalog.FindRoom(roomId);
        if (room is null) return null;

        var stamp = unchecked(adminRevision * 1_000_003L + _devices.TopologyRevision);
        if (_cache.TryGetValue(roomId, out var hit) && hit.Stamp == stamp)
            return hit.Snapshot;

        var opts = _options.CurrentValue;
        var conns = _devices.ListConnections(roomId);
        var byDevice = conns
            .GroupBy(c => c.DeviceId, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);

        var ctxs = room.Devices
            .Select(d => new NodeCtx(d, byDevice.GetValueOrDefault(d.Id) ?? []))
            .OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var byId = ctxs.ToDictionary(c => c.Id, StringComparer.OrdinalIgnoreCase);

        var warnings = new List<string>();
        var (networks, lanOf, overlayOf) = BuildNetworks(ctxs, warnings);
        foreach (var ctx in ctxs)
        {
            ctx.LanNetworkId = lanOf.GetValueOrDefault(ctx.Id);
            ctx.OverlayNetworkIds = overlayOf.GetValueOrDefault(ctx.Id) ?? [];
        }

        var edges = new List<TopologyEdge>();
        var sessionList = _sessions.List();
        for (var i = 0; i < ctxs.Count; i++)
        for (var j = i + 1; j < ctxs.Count; j++)
            edges.Add(Analyze(ctxs[i], ctxs[j], sessionList, byId));

        var nodes = ctxs.Select(c => c.ToNode()).ToList();
        var online = nodes.Count(n => n.Online);
        var reachable = edges.Count(e => e.Kind is TopologyPaths.Lan or TopologyPaths.Overlay
            or TopologyPaths.RelayNode or TopologyPaths.RelayNodeViaService or TopologyPaths.Service
            && (e.Forward || e.Backward));

        var noReport = nodes.Count(n => n.Online && !n.HasReport);
        if (noReport > 0)
            warnings.Add($"warn.oldClient:{noReport}");

        var proxiedOutside = nodes.Count(n => n.IsProxied && n.ProxiedByNodeId is not null && !byId.ContainsKey(n.ProxiedByNodeId));
        if (proxiedOutside > 0)
            warnings.Add($"warn.proxyOutside:{proxiedOutside}");

        var signalingOnly = edges.Count(e => e.Kind == TopologyPaths.SignalingOnly);
        if (signalingOnly > 0)
            warnings.Add($"warn.signalingOnly:{signalingOnly}");

        var snapshot = new RoomTopologySnapshot
        {
            RoomId = room.RoomId,
            RoomNo = room.RoomNo,
            Revision = stamp,
            GeneratedAt = DateTimeOffset.UtcNow,
            Service = new TopologyServiceInfo
            {
                Name = opts.ServerName,
                PublicEdgeUrl = string.IsNullOrWhiteSpace(opts.PublicEdgeUrl) ? null : opts.PublicEdgeUrl,
                EdgePort = PortOf(opts.EdgeListen, 8443),
                AdminPort = PortOf(opts.AdminListen, 9080),
                StunPort = opts.StunUdpPort
            },
            Nodes = [.. nodes],
            Networks = [.. networks],
            Edges = [.. edges],
            Warnings = [.. warnings],
            OnlineCount = online,
            TotalCount = nodes.Count,
            ReachablePairs = reachable,
            TotalPairs = edges.Count
        };

        // 指纹只含拓扑相关字段：信令/字节等每秒变化不再触发 SSE 帧（Revision 保持不变）
        var fingerprint = Fingerprint(nodes, networks, edges, warnings);
        if (hit is not null && hit.Fingerprint == fingerprint)
        {
            _cache[roomId] = hit with { Stamp = stamp };
            return hit.Snapshot;
        }

        _cache[roomId] = new CacheEntry(stamp, fingerprint, snapshot);
        return snapshot;
    }

    // ---------- 网络域 ----------

    private static (List<TopologyNetwork> Networks, Dictionary<string, string?> LanOf, Dictionary<string, List<string>> OverlayOf)
        BuildNetworks(List<NodeCtx> ctxs, List<string> warnings)
    {
        var networks = new List<TopologyNetwork>();
        var lanOf = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        var overlayOf = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);

        // 1) 物理局域网段：按共享 lanEpoch 做连通分量（epoch 是广播域世代，比网段数字可靠）
        var parent = ctxs.ToDictionary(c => c.Id, c => c.Id, StringComparer.OrdinalIgnoreCase);
        string Find(string x)
        {
            while (!string.Equals(parent[x], x, StringComparison.OrdinalIgnoreCase)) x = parent[x] = parent[parent[x]];
            return x;
        }

        void Union(string a, string b)
        {
            var ra = Find(a);
            var rb = Find(b);
            if (!string.Equals(ra, rb, StringComparison.OrdinalIgnoreCase)) parent[rb] = ra;
        }

        var epochOwner = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var ctx in ctxs)
        foreach (var epoch in ctx.LanEpochIds)
        {
            if (epochOwner.TryGetValue(epoch, out var owner)) Union(owner, ctx.Id);
            else epochOwner[epoch] = ctx.Id;
        }

        var groups = ctxs.GroupBy(c => Find(c.Id), StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() >= 2 || g.Any(c => !string.IsNullOrWhiteSpace(c.PhysicalCidr)))
            .ToList();

        var usedFallback = false;
        foreach (var group in groups)
        {
            var members = group.ToList();
            var reported = members.All(m => m.HasReport);
            var cidr = MostCommon(members.Select(m => m.PhysicalCidr)
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Select(x => x!));
            if (members.Count < 2 && cidr is null) continue;

            var id = "lan:" + Hash8(string.Join("|", members.Select(m => m.Id).OrderBy(x => x, StringComparer.Ordinal)));
            var label = cidr is not null ? $"局域网 · {cidr}" : "局域网 · 同广播域";
            networks.Add(new TopologyNetwork
            {
                Id = id,
                Kind = "lan",
                Label = label,
                Cidr = cidr,
                Provider = null,
                MemberIds = [.. members.Select(m => m.Id)],
                Evidence = reported ? TopologyEvidenceKinds.Reported : TopologyEvidenceKinds.Inferred
            });
            foreach (var m in members) lanOf[m.Id] = id;
        }

        // 2) 无 epoch（旧端）时按物理网卡 CIDR 聚簇
        if (lanOf.Count == 0)
        {
            foreach (var group in ctxs.Where(c => !string.IsNullOrWhiteSpace(c.PhysicalCidr))
                         .GroupBy(c => c.PhysicalCidr!, StringComparer.OrdinalIgnoreCase)
                         .Where(g => g.Count() >= 2))
            {
                usedFallback = true;
                var id = "lan:" + Hash8(group.Key);
                networks.Add(new TopologyNetwork
                {
                    Id = id,
                    Kind = "lan",
                    Label = $"局域网 · {group.Key}",
                    Cidr = group.Key,
                    MemberIds = [.. group.Select(m => m.Id)],
                    Evidence = TopologyEvidenceKinds.Inferred
                });
                foreach (var m in group) lanOf[m.Id] = id;
            }
        }

        // 3) 虚拟局域网络：同 provider + 同网段
        foreach (var group in ctxs
                     .SelectMany(c => c.OverlayNics.Select(n => (Ctx: c, Nic: n)))
                     .Where(x => x.Nic.Prefix is > 0)
                     .GroupBy(x => $"{NormalizeProvider(x.Nic.Provider)}|{Cidr(x.Nic.Ipv4!, x.Nic.Prefix!.Value)}",
                         StringComparer.OrdinalIgnoreCase))
        {
            var members = group.Select(x => x.Ctx).Distinct().ToList();
            var provider = NormalizeProvider(group.First().Nic.Provider);
            var cidr = Cidr(group.First().Nic.Ipv4!, group.First().Nic.Prefix!.Value);
            var id = "ov:" + Hash8(group.Key);
            networks.Add(new TopologyNetwork
            {
                Id = id,
                Kind = "overlay",
                Label = $"虚拟局域网 · {ProviderLabel(provider)} {cidr}",
                Cidr = cidr,
                Provider = provider,
                MemberIds = [.. members.Select(m => m.Id)],
                Evidence = members.All(m => m.HasReport) ? TopologyEvidenceKinds.Reported : TopologyEvidenceKinds.Inferred
            });
            foreach (var m in members)
            {
                var list = overlayOf.TryGetValue(m.Id, out var found) ? found : overlayOf[m.Id] = [];
                if (!list.Contains(id)) list.Add(id);
            }
        }

        if (usedFallback)
            warnings.Add("warn.lanFallback:1");

        return (networks, lanOf, overlayOf);
    }

    // ---------- 单对判定 ----------

    private static TopologyEdge Analyze(
        NodeCtx a, NodeCtx b, IReadOnlyList<RelaySession> sessions, IReadOnlyDictionary<string, NodeCtx> byId)
    {
        var ra = a.FindPeer(b.Id, b.Name);
        var rb = b.FindPeer(a.Id, a.Name);
        var kindA = KindOf(ra);
        var kindB = KindOf(rb);
        var session = FindSession(sessions, a.Id, b.Id);

        string kind;
        string evidence;
        bool forward;
        bool backward;
        string? via = null;
        int? rtt = ra?.RttMs;
        int? rttBack = rb?.RttMs;
        string? address = FirstNonEmpty(ra?.Host, rb?.Host);
        string? error = FirstNonEmpty(ra?.Error, rb?.Error);

        if (kindA is not null || kindB is not null)
        {
            kind = PickKind(kindA, kindB)!;
            evidence = kindA is not null && kindB is not null
                ? string.Equals(kindA, kindB, StringComparison.Ordinal) ? TopologyEvidenceKinds.Reported : TopologyEvidenceKinds.Mixed
                : TopologyEvidenceKinds.Reported;
            forward = IsOk(ra);
            backward = IsOk(rb);
            via = FirstNonEmpty(ra?.ViaNodeId, rb?.ViaNodeId);
        }
        else
        {
            evidence = TopologyEvidenceKinds.Inferred;
            forward = a.Online && b.Online;
            backward = forward;

            var sharedLan = a.LanEpochIds.Overlaps(b.LanEpochIds)
                            || (!string.IsNullOrWhiteSpace(a.PhysicalCidr) && string.Equals(a.PhysicalCidr, b.PhysicalCidr, StringComparison.OrdinalIgnoreCase))
                            || (a.LanNetworkId is not null && string.Equals(a.LanNetworkId, b.LanNetworkId, StringComparison.Ordinal));
            var sharedOverlay = a.OverlayNetworkIds.Intersect(b.OverlayNetworkIds, StringComparer.Ordinal).Any();

            if (sharedLan)
            {
                kind = TopologyPaths.Lan;
            }
            else if (sharedOverlay)
            {
                kind = TopologyPaths.Overlay;
            }
            else if (a.IsProxied && !string.IsNullOrWhiteSpace(a.ProxiedBy))
            {
                // 本机由节点 C 代持：到 C 是局域网直连，到其它设备要 A→C→服务→B
                kind = string.Equals(a.ProxiedBy, b.Id, StringComparison.OrdinalIgnoreCase)
                    ? TopologyPaths.Lan
                    : TopologyPaths.RelayNodeViaService;
                if (kind != TopologyPaths.Lan) via = a.ProxiedBy;
            }
            else if (b.IsProxied && !string.IsNullOrWhiteSpace(b.ProxiedBy))
            {
                kind = string.Equals(b.ProxiedBy, a.Id, StringComparison.OrdinalIgnoreCase)
                    ? TopologyPaths.Lan
                    : TopologyPaths.RelayNodeViaService;
                if (kind != TopologyPaths.Lan) via = b.ProxiedBy;
            }
            else if (session is not null)
            {
                kind = TopologyPaths.Service;
            }
            else if (a.Online && b.Online)
            {
                kind = TopologyPaths.SignalingOnly;
            }
            else
            {
                kind = TopologyPaths.Unreachable;
                forward = backward = false;
            }
        }

        if (!a.Online || !b.Online)
        {
            forward &= a.Online && b.Online;
            backward &= a.Online && b.Online;
            if (!forward && !backward && kind is not (TopologyPaths.Unreachable or TopologyPaths.Service))
                kind = TopologyPaths.Unreachable;
        }

        if (kind == TopologyPaths.RelayNodeViaService && via is not null && session is not null)
        {
            // 代持链路同时存在服务会话：保留会话明细，边界仅作展示
        }
        else if (kind == TopologyPaths.Service && session is null)
        {
            evidence = TopologyEvidenceKinds.Reported;
        }

        return new TopologyEdge
        {
            From = a.Id,
            To = b.Id,
            Kind = kind,
            Evidence = evidence,
            Forward = forward,
            Backward = backward,
            RttMs = rtt,
            RttMsBack = rttBack,
            ViaNodeId = via,
            ViaNodeName = via is null ? null : byId.GetValueOrDefault(via)?.Name,
            SessionId = session?.SessionId,
            Bytes = session is null ? null : session.BytesAtoB + session.BytesBtoA,
            Address = address,
            Error = error,
            UpdatedAt = DateTimeOffset.UtcNow
        };
    }

    private static RelaySession? FindSession(IReadOnlyList<RelaySession> sessions, string a, string b)
        => sessions.FirstOrDefault(s =>
            (string.Equals(s.DeviceA, a, StringComparison.OrdinalIgnoreCase) && string.Equals(s.DeviceB, b, StringComparison.OrdinalIgnoreCase))
            || (string.Equals(s.DeviceA, b, StringComparison.OrdinalIgnoreCase) && string.Equals(s.DeviceB, a, StringComparison.OrdinalIgnoreCase)));

    private static string? KindOf(PeerReachability? peer) => peer?.Path?.Trim().ToLowerInvariant() switch
    {
        "lan" => TopologyPaths.Lan,
        "overlay" => TopologyPaths.Overlay,
        "relay-node" => TopologyPaths.RelayNode,
        "service" => TopologyPaths.Service,
        _ => null
    };

    private static bool IsOk(PeerReachability? peer)
    {
        if (peer is null) return false;
        if (string.Equals(peer.State, "fail", StringComparison.OrdinalIgnoreCase)) return false;
        return KindOf(peer) is not null;
    }

    private static string? PickKind(string? a, string? b)
    {
        static int Rank(string? k) => k switch
        {
            TopologyPaths.Lan => 5,
            TopologyPaths.Overlay => 4,
            TopologyPaths.RelayNode => 3,
            TopologyPaths.RelayNodeViaService => 2,
            TopologyPaths.Service => 1,
            _ => 0
        };

        return Rank(a) >= Rank(b) ? a : b;
    }

    private static string? FirstNonEmpty(params string?[] values)
        => values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v))?.Trim();

    // ---------- 工具 ----------

    internal static string Cidr(string ipv4, int prefix)
    {
        if (!IPAddress.TryParse(ipv4, out var ip)
            || ip.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork)
            return ipv4;
        var bytes = ip.GetAddressBytes();
        var mask = prefix <= 0 ? 0u : 0xFFFFFFFFu << (32 - Math.Min(prefix, 32));
        var value = ((uint)bytes[0] << 24) | ((uint)bytes[1] << 16) | ((uint)bytes[2] << 8) | bytes[3];
        value &= mask;
        return $"{value >> 24}.{(value >> 16) & 0xFF}.{(value >> 8) & 0xFF}.{value & 0xFF}/{Math.Min(prefix, 32)}";
    }

    private static string NormalizeProvider(string? provider)
    {
        var p = (provider ?? "").Trim().ToLowerInvariant();
        if (p.Length == 0) return "other";
        return OverlayProviders.Contains(p) ? p : "other";
    }

    private static string ProviderLabel(string provider) => provider switch
    {
        "tailscale" => "Tailscale",
        "zerotier" => "ZeroTier",
        "oray" => "蒲公英",
        "wireguard" => "WireGuard",
        "openvpn" => "OpenVPN",
        _ => "组网"
    };

    private static string? MostCommon(IEnumerable<string> values)
        => values.GroupBy(v => v, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(g => g.Count())
            .Select(g => (string?)g.Key)
            .FirstOrDefault();

    private static string Hash8(string text)
    {
        var hash = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text));
        return Convert.ToHexString(hash)[..8].ToLowerInvariant();
    }

    private static int PortOf(string? listen, int fallback)
    {
        var raw = (listen ?? "").Trim();
        var idx = raw.LastIndexOf(':');
        return idx > 0 && int.TryParse(raw[(idx + 1)..], out var port) && port is > 0 and <= 65535 ? port : fallback;
    }

    private static bool IsUnusableHost(string ip)
    {
        if (string.IsNullOrWhiteSpace(ip)) return true;
        if (!IPAddress.TryParse(ip, out var addr)) return true;
        if (IPAddress.IsLoopback(addr)) return true;
        var b = addr.GetAddressBytes();
        if (b.Length != 4) return false;
        if (b[0] == 0 || b[0] >= 224) return true;
        if (b[0] == 169 && b[1] == 254) return true;
        if (b[0] == 172 && b[1] == 17) return true;
        return false;
    }

    private static string Fingerprint(
        List<TopologyNode> nodes,
        List<TopologyNetwork> networks,
        List<TopologyEdge> edges,
        List<string> warnings)
    {
        var sb = new StringBuilder(4096);
        foreach (var n in nodes)
        {
            sb.Append(n.Id).Append('|').Append(n.Online ? '1' : '0').Append('|')
                .Append(n.Name).Append('|').Append(n.Platform).Append('|')
                .Append(n.IsRelayNode ? '1' : '0').Append(n.IsProxied ? '1' : '0').Append('|')
                .Append(n.ProxiedByNodeId).Append('|').Append(string.Join(',', n.Addresses)).Append(';');
        }

        foreach (var net in networks)
            sb.Append(net.Id).Append('|').Append(net.Kind).Append('|').Append(string.Join(',', net.MemberIds)).Append(';');

        foreach (var e in edges)
        {
            sb.Append(e.From).Append('>').Append(e.To).Append('|').Append(e.Kind).Append('|').Append(e.Evidence)
                .Append(e.Forward ? '1' : '0').Append(e.Backward ? '1' : '0')
                .Append('|').Append(e.RttMs).Append('|').Append(e.ViaNodeId).Append('|')
                .Append(e.SessionId).Append('|').Append(e.Bytes).Append('|')
                .Append(e.Address).Append('|').Append(e.Error).Append(';');
        }

        sb.Append(string.Join(',', warnings));
        return sb.ToString();
    }

    private sealed record CacheEntry(long Stamp, string Fingerprint, RoomTopologySnapshot Snapshot);

    private sealed class NodeCtx
    {
        public NodeCtx(AdminDeviceRow row, List<DeviceConnection> conns)
        {
            Conns = conns;
            Id = row.Id;
            Name = row.Name;
            Online = row.Online;
            Platform = conns.Select(c => c.Platform).FirstOrDefault(p => !string.IsNullOrWhiteSpace(p)) ?? row.Platform;
            TcpPort = conns.Select(c => c.TcpPort).FirstOrDefault(p => p is > 0) ?? row.TcpPort;
            LastSeen = conns.Count == 0 ? row.LastSeen : conns.Max(c => c.LastSeen);

            Nics = conns.Where(c => c.Nics.Count > 0).OrderBy(c => c.ProxyNodeId is null ? 0 : 1)
                .SelectMany(c => c.Nics).ToList();
            LanEpochIds = conns.SelectMany(c => c.LanEpochIds)
                .Where(e => !string.IsNullOrWhiteSpace(e))
                .Select(e => e.Trim())
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            HasReport = conns.Any(c => c.Topology is not null);

            PhysicalCidr = Nics
                .Where(n => n.Prefix is > 0 and <= 32
                            && (string.Equals(n.Kind, "physical", StringComparison.OrdinalIgnoreCase)
                                || string.Equals(n.Kind, "wifi", StringComparison.OrdinalIgnoreCase)))
                .Select(n => Cidr(n.Ipv4!, n.Prefix!.Value))
                .FirstOrDefault();

            var proxied = conns.FirstOrDefault(c => !string.IsNullOrWhiteSpace(c.ProxyNodeId));
            IsProxied = proxied is not null && !string.Equals(proxied.ProxyNodeId, Id, StringComparison.OrdinalIgnoreCase);
            ProxiedBy = IsProxied ? proxied!.ProxyNodeId : null;
            ProxiedByName = IsProxied ? proxied!.ProxyNodeName : null;
            IsRelayNode = conns.Any(c => c.Roles?.RelayNode == true)
                          || conns.Any(c => string.Equals(c.ProxyNodeId, Id, StringComparison.OrdinalIgnoreCase));
            if (IsProxied) IsRelayNode = false;

            OverlayNics = Nics.Where(n => n.Prefix is > 0
                                          && (n.Overlay == true
                                              || !string.IsNullOrWhiteSpace(n.Provider)
                                              || string.Equals(n.Kind, "overlay", StringComparison.OrdinalIgnoreCase)
                                              || string.Equals(n.Kind, "vpn", StringComparison.OrdinalIgnoreCase)))
                .ToList();

            Addresses = BuildAddresses(row, conns, Nics);
        }

        public string Id { get; }
        public string Name { get; }
        public bool Online { get; }
        public string? Platform { get; }
        public int? TcpPort { get; }
        public DateTimeOffset LastSeen { get; }
        public List<DeviceConnection> Conns { get; }
        public List<NicDescriptor> Nics { get; }
        public List<NicDescriptor> OverlayNics { get; }
        public HashSet<string> LanEpochIds { get; }
        public bool HasReport { get; }
        public string? PhysicalCidr { get; }
        public bool IsRelayNode { get; }
        public bool IsProxied { get; }
        public string? ProxiedBy { get; }
        public string? ProxiedByName { get; }
        public string[] Addresses { get; }
        public string? LanNetworkId { get; set; }
        public List<string> OverlayNetworkIds { get; set; } = [];

        public PeerReachability? FindPeer(string peerId, string peerName)
        {
            foreach (var conn in Conns.OrderBy(c => c.ProxyNodeId is null ? 0 : 1))
            {
                var peers = conn.Topology?.Peers;
                if (peers is not { Count: > 0 }) continue;
                foreach (var peer in peers)
                {
                    if (!string.IsNullOrWhiteSpace(peer.PeerId)
                        && string.Equals(peer.PeerId.Trim(), peerId, StringComparison.OrdinalIgnoreCase))
                        return peer;
                    if (!string.IsNullOrWhiteSpace(peer.PeerName)
                        && string.Equals(peer.PeerName.Trim(), peerName, StringComparison.OrdinalIgnoreCase))
                        return peer;
                }
            }

            return null;
        }

        public TopologyNode ToNode() => new()
        {
            Id = Id,
            Name = Name,
            Online = Online,
            Platform = Platform,
            TcpPort = TcpPort,
            Addresses = Addresses,
            IsRelayNode = IsRelayNode,
            IsProxied = IsProxied,
            ProxiedByNodeId = ProxiedBy,
            ProxiedByNodeName = ProxiedByName,
            LanNetworkId = LanNetworkId,
            OverlayNetworkIds = [.. OverlayNetworkIds],
            LastSeen = LastSeen,
            HasReport = HasReport
        };

        private static string[] BuildAddresses(AdminDeviceRow row, List<DeviceConnection> conns, List<NicDescriptor> nics)
        {
            var list = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            void Add(string? value)
            {
                var text = (value ?? "").Trim();
                if (text.Length == 0) return;
                // 去掉 ":port" / "[v6]:port"
                if (text.StartsWith('['))
                {
                    var end = text.IndexOf(']');
                    if (end > 0) text = text[1..end];
                }
                else
                {
                    var colon = text.LastIndexOf(':');
                    if (colon > 0 && text.Count(ch => ch == ':') == 1) text = text[..colon];
                }

                if (IsUnusableHost(text)) return;
                if (!seen.Add(text)) return;
                list.Add(text);
            }

            foreach (var nic in nics)
            {
                if (nic.Ipv4 is null) continue;
                Add(nic.Prefix is > 0 ? $"{nic.Ipv4}/{nic.Prefix}" : nic.Ipv4);
            }

            foreach (var candidate in conns.SelectMany(c => c.Candidates))
                Add(candidate.Address);
            foreach (var candidate in row.Candidates ?? [])
                Add(candidate.Address);

            return [.. list.Take(8)];
        }
    }
}
