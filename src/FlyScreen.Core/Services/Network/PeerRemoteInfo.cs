namespace FlyScreen.Services.Network;

/// <summary>对端在握手中宣告的身份与能力（缺省 = 旧端 Protocol v1）。</summary>
public sealed class PeerRemoteInfo
{
    public int ProtocolVersion { get; init; } = 1;
    public string? Platform { get; init; }
    public string? DeviceClass { get; init; }
    public string[] Caps { get; init; } = [];
    public string? AppVersion { get; init; }
    /// <summary>对端宣告的可直连投影邻居；null=未宣告（旧端）。</summary>
    public string[]? ReachablePeers { get; init; }

    /// <summary>对端是否宣告为某信令服务的中继节点。</summary>
    public bool IsRelayNode { get; init; }

    /// <summary>对端中继节点对应的信令服务地址。</summary>
    public string? RelayServiceAddress { get; init; }

    /// <summary>对端宣告的广播域世代。</summary>
    public string[] LanEpochIds { get; init; } = [];

    /// <summary>对端物理网卡 MAC（AA-BB-CC-DD-EE-FF）；旧端/未知为空，用于本机对它发 WOL。</summary>
    public string? Mac { get; init; }

    /// <summary>对端设备唯一 Id（32 位 hex）；旧端为空。同名同 IP 的两台机器靠它区分。</summary>
    public string? DeviceId { get; init; }

    /// <summary>旧端无 Caps 字段时为空数组，协商时视为「不限制本机能力」（兼容 v1）。</summary>
    public bool IsLegacy => Caps.Length == 0 && ProtocolVersion <= 1;

    public static PeerRemoteInfo FromHandshake(HandshakePayload? hs)
    {
        if (hs == null)
            return new PeerRemoteInfo();

        return new PeerRemoteInfo
        {
            ProtocolVersion = hs.ProtocolVersion <= 0 ? 1 : hs.ProtocolVersion,
            Platform = hs.Platform,
            DeviceClass = hs.DeviceClass,
            Caps = hs.Caps ?? [],
            AppVersion = hs.AppVersion,
            ReachablePeers = hs.ReachablePeers,
            IsRelayNode = hs.IsRelayNode,
            RelayServiceAddress = string.IsNullOrWhiteSpace(hs.RelayServiceAddress)
                ? null
                : hs.RelayServiceAddress.Trim(),
            LanEpochIds = hs.LanEpochIds?
                .Where(e => !string.IsNullOrWhiteSpace(e))
                .Select(e => e.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray() ?? [],
            Mac = FlyScreen.Services.Network.Wol.MagicPacket.Normalize(hs.Mac),
            DeviceId = string.IsNullOrWhiteSpace(hs.DeviceId) ? null : hs.DeviceId.Trim().ToLowerInvariant()
        };
    }

    public override string ToString()
    {
        var caps = Caps.Length == 0 ? "(legacy/无Caps)" : string.Join(",", Caps);
        return $"v{ProtocolVersion} {Platform ?? "?"}/{DeviceClass ?? "?"} Caps=[{caps}]";
    }
}
