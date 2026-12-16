namespace FlyScreen.Relay.Models;

/// <summary>拓扑路径类型（序列化为小写字符串，前端直接按字符串判定）。</summary>
public static class TopologyPaths
{
    public const string Lan = "lan";
    public const string Overlay = "overlay";
    public const string RelayNode = "relay-node";
    public const string RelayNodeViaService = "relay-node-via-service";
    public const string Service = "service";
    public const string SignalingOnly = "signaling";
    public const string Unreachable = "unreachable";
}

/// <summary>证据来源：实测上报 / 服务端推断 / 两者都有。</summary>
public static class TopologyEvidenceKinds
{
    public const string Reported = "reported";
    public const string Inferred = "inferred";
    public const string Mixed = "mixed";
}

public static class TopologyNodeKinds
{
    public const string Device = "device";
}

public sealed class TopologyNode
{
    public string Id { get; init; } = "";
    public string Kind { get; init; } = TopologyNodeKinds.Device;
    public string Name { get; init; } = "";
    public bool Online { get; init; }
    public string? Platform { get; init; }
    public int? TcpPort { get; init; }
    public string[] Addresses { get; init; } = [];
    /// <summary>勾选「作为中继节点」的设备。</summary>
    public bool IsRelayNode { get; init; }
    /// <summary>由中继节点代注册的设备。</summary>
    public bool IsProxied { get; init; }
    public string? ProxiedByNodeId { get; init; }
    public string? ProxiedByNodeName { get; init; }
    public string? LanNetworkId { get; init; }
    public string[] OverlayNetworkIds { get; init; } = [];
    public DateTimeOffset LastSeen { get; init; }
    /// <summary>是否有客户端实测上报（false = 图上信息全靠推断）。</summary>
    public bool HasReport { get; init; }
}

public sealed class TopologyNetwork
{
    public string Id { get; init; } = "";
    /// <summary>lan | overlay</summary>
    public string Kind { get; init; } = "lan";
    public string Label { get; init; } = "";
    public string? Cidr { get; init; }
    public string? Provider { get; init; }
    public string[] MemberIds { get; init; } = [];
    public string Evidence { get; init; } = TopologyEvidenceKinds.Inferred;
}

public sealed class TopologyEdge
{
    public string From { get; init; } = "";
    public string To { get; init; } = "";
    public string Kind { get; init; } = TopologyPaths.SignalingOnly;
    public string Evidence { get; init; } = TopologyEvidenceKinds.Inferred;
    /// <summary>From → To 方向可达。</summary>
    public bool Forward { get; init; }
    /// <summary>To → From 方向可达。</summary>
    public bool Backward { get; init; }
    public int? RttMs { get; init; }
    public int? RttMsBack { get; init; }
    public string? ViaNodeId { get; init; }
    public string? ViaNodeName { get; init; }
    public string? SessionId { get; init; }
    public long? Bytes { get; init; }
    public string? Address { get; init; }
    public string? Error { get; init; }
    public DateTimeOffset UpdatedAt { get; init; } = DateTimeOffset.UtcNow;

    /// <summary>双向都通 / 只有单向（用于 UI 标注）。</summary>
    public string Direction => Forward && Backward ? "both" : Forward ? "forward" : Backward ? "backward" : "none";
}

public sealed class TopologyServiceInfo
{
    public string Id { get; init; } = "service";
    public string Name { get; init; } = "";
    public string? PublicEdgeUrl { get; init; }
    public int EdgePort { get; init; }
    public int AdminPort { get; init; }
    public int StunPort { get; init; }
    public DateTimeOffset ServerTime { get; init; } = DateTimeOffset.UtcNow;
}

public sealed class RoomTopologySnapshot
{
    public string RoomId { get; init; } = "";
    public string RoomNo { get; init; } = "";
    public long Revision { get; init; }
    public DateTimeOffset GeneratedAt { get; init; } = DateTimeOffset.UtcNow;
    public TopologyServiceInfo Service { get; init; } = new();
    public TopologyNode[] Nodes { get; init; } = [];
    public TopologyNetwork[] Networks { get; init; } = [];
    public TopologyEdge[] Edges { get; init; } = [];
    public string[] Warnings { get; init; } = [];
    public int OnlineCount { get; init; }
    public int TotalCount { get; init; }
    public int ReachablePairs { get; init; }
    public int TotalPairs { get; init; }
}
