using System.Text.Json;
using System.Text.Json.Serialization;

namespace FlyScreen.Relay.Models;

/// <summary>
/// 边缘 WebSocket 文本帧协议（JSON）。
/// 二进制帧：16 字节 sessionId (GUID) + 密文载荷，仅在中继会话建立后使用。
/// </summary>
public static class Wire
{
    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        PropertyNameCaseInsensitive = true,
        WriteIndented = false
    };

    public const byte RelayFrameMagic = 0x01;
}

public sealed class WireMessage
{
    public string Type { get; set; } = "";

    // hello / register
    public string? DeviceId { get; set; }
    public string? Name { get; set; }
    public string? RoomKey { get; set; }
    public string? PublicKey { get; set; }
    public string? Platform { get; set; }
    public int? TcpPort { get; set; }
    public List<AddressCandidate>? Candidates { get; set; }

    // hello（可选，topology.v1）：网卡/广播域/角色，用于管理页拓扑图；旧端不发送
    public List<NicDescriptor>? Nics { get; set; }
    /// <summary>有线网卡 MAC：目标离线后仍可用于代发唤醒。旧端不发送。</summary>
    public List<string>? WakeMacs { get; set; }
    public List<string>? LanEpochIds { get; set; }
    public RelayRoles? Roles { get; set; }
    /// <summary>代注册方填入：本连接由该中继节点代持，规避同 deviceId 互踢。</summary>
    public ProxyNodeRef? ProxyNode { get; set; }
    /// <summary>topology.report 的载荷。</summary>
    public TopologyReport? Topology { get; set; }

    // welcome：服务端能力（老客户端忽略）
    public List<string>? Capabilities { get; set; }

    /// <summary>welcome：观众可打开 /view 的入口（局域网 / overlay / 公网）。老客户端忽略。</summary>
    public List<string>? ViewUrls { get; set; }

    // ping / pong
    public long? Ts { get; set; }

    // signal
    public string? To { get; set; }
    public string? From { get; set; }
    public string? MsgType { get; set; }
    public JsonElement? Payload { get; set; }

    // relay
    public string? PeerId { get; set; }
    public string? SessionId { get; set; }

    // server replies
    public string? ServerId { get; set; }
    public string? ServerName { get; set; }
    public DateTimeOffset? ServerTime { get; set; }
    public string? RoomId { get; set; }
    public StunHint? Stun { get; set; }
    public List<DeviceDto>? Devices { get; set; }
    public DeviceDto? Device { get; set; }
    public string? Code { get; set; }
    public string? Message { get; set; }
    public bool? Ok { get; set; }
    public ConnectAdvice? ConnectAdvice { get; set; }

    // wol.request / wol.result
    public string? RequestId { get; set; }
    /// <summary>目标 MAC（任意写法）；空则按设备网卡快照兜底。</summary>
    public List<string>? Macs { get; set; }
    /// <summary>WOL 端口；缺省 9 / 7。</summary>
    public List<int>? Ports { get; set; }
    /// <summary>wol.result：实际发出的魔术包个数。</summary>
    public int? Sent { get; set; }
}

public sealed class StunHint
{
    public string Host { get; set; } = "";
    public int Port { get; set; }
}

/// <summary>客户端侧连接建议：先 P2P（含 IPv6），失败再中继。</summary>
public sealed class ConnectAdvice
{
    /// <summary>prefer-p2p | prefer-relay</summary>
    public string Mode { get; set; } = "prefer-p2p";

    /// <summary>P2P 探测超时建议（毫秒）。</summary>
    public int P2PTimeoutMs { get; set; } = 5000;

    public string[] TryOrder { get; set; } = ["ipv6", "host", "srflx", "relay"];
}

public sealed class AddressCandidate
{
    /// <summary>host | srflx | ipv6 | relay</summary>
    public string Kind { get; set; } = "host";

    /// <summary>host:port 或 [ipv6]:port</summary>
    public string Address { get; set; } = "";

    public int Priority { get; set; }
}

public sealed class DeviceDto
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string RoomId { get; set; } = "";
    public bool Online { get; set; }
    public string? Platform { get; set; }
    public string? PublicKey { get; set; }
    public int? TcpPort { get; set; }
    public List<AddressCandidate>? Candidates { get; set; }
    public DateTimeOffset LastSeen { get; set; }
    public string? RemoteAddress { get; set; }

    /// <summary>物理/无线网卡 MAC：客户端据此在目标睡眠后仍能发 WOL。</summary>
    public List<string>? Macs { get; set; }
}

/// <summary>客户端上报的一张网卡（只取对拓扑有用的字段）。</summary>
public sealed class NicDescriptor
{
    /// <summary>physical | wifi | overlay | vpn | virtual</summary>
    public string? Kind { get; set; }
    public string? Name { get; set; }
    public string? Ipv4 { get; set; }
    /// <summary>CIDR 前缀长度（0-32）。</summary>
    public int? Prefix { get; set; }
    public string? Mac { get; set; }
    /// <summary>tailscale | zerotier | oray | wireguard | openvpn | other</summary>
    public string? Provider { get; set; }
    public bool? Overlay { get; set; }
}

/// <summary>设备在房间中的角色（中继节点 / 被代注册）。</summary>
public sealed class RelayRoles
{
    /// <summary>本机勾选了「作为中继节点」且对应服务已注册。</summary>
    public bool? RelayNode { get; set; }
    /// <summary>该服务地址（wss://…）。</summary>
    public string? ServiceAddress { get; set; }
    /// <summary>本连接由哪个中继节点代持（仅代注册方填写）。</summary>
    public ProxyNodeRef? ProxiedBy { get; set; }
}

/// <summary>中继节点身份引用。</summary>
public sealed class ProxyNodeRef
{
    public string? DeviceId { get; set; }
    public string? Name { get; set; }
    public string? ServiceAddress { get; set; }
}

/// <summary>topology.report：动态可达性。</summary>
public sealed class TopologyReport
{
    public long? Ts { get; set; }
    public int? Seq { get; set; }
    public List<NicDescriptor>? Nics { get; set; }
    public List<string>? LanEpochIds { get; set; }
    public NatInfo? Nat { get; set; }
    public List<PeerReachability>? Peers { get; set; }
    public RelayRoles? Roles { get; set; }
}

public sealed class NatInfo
{
    public string? PublicIp { get; set; }
    public string? Srflx { get; set; }
}

/// <summary>本机实测到的对端路径（仅本房间设备）。</summary>
public sealed class PeerReachability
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

public static class WireCapabilities
{
    /// <summary>服务端下发 manage 页拓扑所需的上报能力。</summary>
    public const string TopologyV1 = "topology.v1";

    /// <summary>服务端可在自身广播域代发 WOL 魔术包。</summary>
    public const string WolV1 = "wol.v1";
}

public static class MessageTypes
{
    // client → server
    public const string Hello = "hello";
    public const string Ping = "ping";
    public const string Candidates = "candidates";
    public const string Signal = "signal";
    public const string RelayOpen = "relay.open";
    public const string RelayClose = "relay.close";
    public const string DevicesQuery = "devices.query";
    /// <summary>客户端上报动态可达性（仅 welcome 宣告 topology.v1 后发送）。</summary>
    public const string TopologyReport = "topology.report";
    /// <summary>请服务端在本机广播域代发 WOL 魔术包。</summary>
    public const string WolRequest = "wol.request";

    // server → client
    public const string Welcome = "welcome";
    public const string Registered = "registered";
    public const string Devices = "devices";
    public const string DeviceUpdated = "device.updated";
    public const string Pong = "pong";
    public const string RelayReady = "relay.ready";
    public const string RelayPeerLeft = "relay.peer-left";
    public const string Error = "error";
}
