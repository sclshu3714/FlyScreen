using System.Text.Json;
using System.Text.Json.Serialization;

namespace FlyScreen.Services.Network.Relay;

/// <summary>
/// 中转边缘 WebSocket JSON 协议（与 FlyScreen.Relay 一致，camelCase；不引用 Relay 工程）。
/// </summary>
public static class RelayWire
{
    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        PropertyNameCaseInsensitive = true,
        WriteIndented = false
    };
}

public sealed class RelayWireMessage
{
    public string Type { get; set; } = "";

    public string? DeviceId { get; set; }
    public string? Name { get; set; }
    public string? RoomKey { get; set; }
    public string? Platform { get; set; }
    public int? TcpPort { get; set; }
    public List<RelayAddressCandidate>? Candidates { get; set; }

    public long? Ts { get; set; }

    public string? To { get; set; }
    public string? From { get; set; }
    public string? MsgType { get; set; }
    public JsonElement? Payload { get; set; }

    public string? PeerId { get; set; }
    public string? SessionId { get; set; }

    public string? ServerId { get; set; }
    public string? ServerName { get; set; }
    public DateTimeOffset? ServerTime { get; set; }
    public string? RoomId { get; set; }
    public List<RelayDeviceDto>? Devices { get; set; }
    public RelayDeviceDto? Device { get; set; }
    public string? Code { get; set; }
    public string? Message { get; set; }
    public bool? Ok { get; set; }

    /// <summary>welcome 下发的服务端能力（老服务无此字段）。</summary>
    public List<string>? Capabilities { get; set; }

    /// <summary>welcome 下发的 STUN 提示；有它才能确认本机的反射地址（老服务无此字段）。</summary>
    public RelayStunHint? Stun { get; set; }

    /// <summary>welcome 下发的浏览器投影观看入口。旧服务无此字段。</summary>
    public List<string>? ViewUrls { get; set; }

    /// <summary>本机物理/无线 LanEpoch；旧信令忽略。</summary>
    public List<string>? LanEpochIds { get; set; }

    /// <summary>hello（topology.v1）：网卡快照，供管理页拓扑分层。</summary>
    public List<RelayNicDescriptor>? Nics { get; set; }

    /// <summary>本机有线网卡 MAC：目标离线后信令仍能代发唤醒。旧服务忽略。</summary>
    public List<string>? WakeMacs { get; set; }

    /// <summary>设备角色：中继节点 / 被代注册。</summary>
    public RelayRolesInfo? Roles { get; set; }

    /// <summary>代注册方填入：本连接的持有节点身份，规避同 deviceId 互踢。</summary>
    public ProxyNodeRefInfo? ProxyNode { get; set; }

    /// <summary>topology.report 载荷。</summary>
    public RelayTopologyReport? Topology { get; set; }

    /// <summary>wol.request / wol.result 的关联 Id。</summary>
    public string? RequestId { get; set; }

    /// <summary>wol.request 目标 MAC（任意写法）；空则由服务端按设备网卡快照兜底。</summary>
    public List<string>? Macs { get; set; }

    /// <summary>WOL 端口（缺省 9 / 7）。</summary>
    public List<int>? Ports { get; set; }

    /// <summary>wol.result：实际发出的魔术包个数。</summary>
    public int? Sent { get; set; }
}

/// <summary>一张网卡（只上报拓扑需要的字段）。</summary>
public sealed class RelayNicDescriptor
{
    /// <summary>physical | wifi | overlay | vpn | virtual</summary>
    public string? Kind { get; set; }
    public string? Name { get; set; }
    public string? Ipv4 { get; set; }
    /// <summary>CIDR 前缀长度。</summary>
    public int? Prefix { get; set; }
    public string? Mac { get; set; }
    /// <summary>tailscale | zerotier | oray | wireguard | openvpn | other</summary>
    public string? Provider { get; set; }
    public bool? Overlay { get; set; }
}

public sealed class RelayRolesInfo
{
    /// <summary>本机勾选「作为中继节点」且对应服务已注册。</summary>
    public bool? RelayNode { get; set; }
    public string? ServiceAddress { get; set; }
    /// <summary>本连接由哪个节点代持（仅代注册方填写）。</summary>
    public ProxyNodeRefInfo? ProxiedBy { get; set; }
}

public sealed class ProxyNodeRefInfo
{
    public string? DeviceId { get; set; }
    public string? Name { get; set; }
    public string? ServiceAddress { get; set; }
}

public sealed class RelayTopologyReport
{
    public long? Ts { get; set; }
    public int? Seq { get; set; }
    public List<RelayNicDescriptor>? Nics { get; set; }
    public List<string>? LanEpochIds { get; set; }
    public RelayNatInfo? Nat { get; set; }
    public List<RelayPeerReachability>? Peers { get; set; }
    public RelayRolesInfo? Roles { get; set; }
}

public sealed class RelayNatInfo
{
    public string? PublicIp { get; set; }
    public string? Srflx { get; set; }
}

/// <summary>本机实测到的对端路径（只报本房间设备）。</summary>
public sealed class RelayPeerReachability
{
    public string? PeerId { get; set; }
    public string? PeerName { get; set; }
    /// <summary>lan | overlay | relay-node | service | none</summary>
    public string? Path { get; set; }
    public string? Host { get; set; }
    public int? RttMs { get; set; }
    /// <summary>ok | fail</summary>
    public string? State { get; set; }
    public DateTimeOffset? LastOkAt { get; set; }
    public string? Error { get; set; }
    public string? ViaNodeId { get; set; }
}

public static class RelayCapabilities
{
    public const string TopologyV1 = "topology.v1";

    /// <summary>服务端可在自己所在广播域代发 WOL 魔术包（wol.request / wol.result）。</summary>
    public const string WolV1 = "wol.v1";
}

public sealed class RelayAddressCandidate
{
    public string Kind { get; set; } = RelayAddressKinds.Host;
    public string Address { get; set; } = "";
    public int Priority { get; set; }
}

/// <summary>welcome 里的 STUN 提示：客户端据此探测自己的反射地址。</summary>
public sealed class RelayStunHint
{
    public string? Host { get; set; }
    public int? Port { get; set; }

    public bool IsUsable => !string.IsNullOrWhiteSpace(Host) && Port is > 0 and <= 65535;
}

/// <summary>候选地址来源标记。只作标识与展示，拨号端按 Priority 逐个试。</summary>
public static class RelayAddressKinds
{
    /// <summary>设备自己上报的网卡地址（可能是虚拟网卡，选错很常见）。</summary>
    public const string Host = "host";

    /// <summary>IPv6 网卡地址。</summary>
    public const string Ipv6 = "ipv6";

    /// <summary>
    /// 中继节点与设备之间 TCP 连接实测的来源地址：由节点补报，不依赖设备选对网卡。
    /// </summary>
    public const string ProxyObserved = "proxy-observed";

    /// <summary>STUN 反射得到的公网出口地址（单机直连信令服务、无节点可观测时唯一的真实来源）。</summary>
    public const string Stun = "stun";
}

public sealed class RelayDeviceDto
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string RoomId { get; set; } = "";
    public bool Online { get; set; }
    public string? Platform { get; set; }
    public int? TcpPort { get; set; }
    public List<RelayAddressCandidate>? Candidates { get; set; }
    public DateTimeOffset LastSeen { get; set; }
    public string? RemoteAddress { get; set; }

    /// <summary>物理/无线网卡 MAC（hello 的 topology.v1 网卡快照派生）；旧服务不下发。</summary>
    public List<string>? Macs { get; set; }
}

public static class RelayMessageTypes
{
    public const string Hello = "hello";
    public const string Ping = "ping";
    public const string Candidates = "candidates";
    public const string Signal = "signal";
    public const string RelayOpen = "relay.open";
    public const string RelayClose = "relay.close";
    public const string Welcome = "welcome";    public const string Registered = "registered";
    public const string Devices = "devices";
    public const string DeviceUpdated = "device.updated";
    public const string Pong = "pong";
    public const string RelayReady = "relay.ready";
    public const string RelayPeerLeft = "relay.peer-left";
    public const string Error = "error";
    /// <summary>拓扑上报（仅服务端 welcome 宣告 topology.v1 后发送）。</summary>
    public const string TopologyReport = "topology.report";

    /// <summary>请信令服务在本机广播域代发 WOL 魔术包。</summary>
    public const string WolRequest = "wol.request";

    /// <summary>服务端唤醒结果（按 requestId 关联）。</summary>
    public const string WolResult = "wol.result";
}
