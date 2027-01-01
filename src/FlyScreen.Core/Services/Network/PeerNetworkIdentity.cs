using FlyScreen.Models;

namespace FlyScreen.Services.Network;

/// <summary>相对本机观测到的对端连通路径（非设备全局唯一类型）。</summary>
public enum PeerPathKind : byte
{
    None = 0,
    /// <summary>本机物理/无线广播域内可达（UDP 发现 / 物理口 TCP / 共享 LanEpoch）。</summary>
    PhysicalLan = 1,
    /// <summary>仅经 Tailscale/蒲公英等虚拟组网观测。</summary>
    VirtualOverlay = 2,
    /// <summary>仅经信令房间出现，本机无局域网/组网路径。</summary>
    Signaling = 3
}

/// <summary>供设备管理 / 服务去重使用的本机路径快照。</summary>
public sealed class PeerPathContext
{
    public static PeerPathContext Empty { get; } = new()
    {
        PhysicalLanPeers = new HashSet<string>(StringComparer.OrdinalIgnoreCase),
        VirtualOverlayPeers = new HashSet<string>(StringComparer.OrdinalIgnoreCase),
        LocallyHeardEpochs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    };

    public required IReadOnlySet<string> PhysicalLanPeers { get; init; }
    public required IReadOnlySet<string> VirtualOverlayPeers { get; init; }
    public required IReadOnlySet<string> LocallyHeardEpochs { get; init; }

    /// <summary>经布局内中继节点直接看到、本机并无局域网路径的对端。</summary>
    public IReadOnlySet<string> RelayDirectPeers { get; init; }
        = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// 已建立 TCP 链路的实测地址：键=对端机器名，值=本机 socket 观测到的对端 IP。
    /// 设备管理优先用它——对端自报 / 中继快照里的 IP 可能是它选错的虚拟网卡。
    /// </summary>
    public IReadOnlyDictionary<string, string> LivePeerAddresses { get; init; }
        = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>本机在已建立链路上实际使用的 IP（对端看到的我方地址）。</summary>
    public string LiveLocalAddress { get; init; } = "";

    /// <summary>按对端记录的本机 socket 本地 IP，用来区分有线口还是无线口。</summary>
    public IReadOnlyDictionary<string, string> LiveLocalAddresses { get; init; }
        = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>最近在本机有线口收到对端发现包的本机单播 IPv4。</summary>
    public string HeardLocalWired { get; init; } = "";

    /// <summary>最近在本机无线口收到对端发现包的本机单播 IPv4。</summary>
    public string HeardLocalWireless { get; init; } = "";

    /// <summary>
    /// 握手中对端宣告的设备 Id（键=对端机器名）。旧端为空；
    /// 同名同 IP 的两台机器只能靠它区分，展示 Id 应带它而不是靠名字。
    /// </summary>
    public IReadOnlyDictionary<string, string> LivePeerDeviceIds { get; init; }
        = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    public PeerPathKind Resolve(
        string name,
        DiscoveredPeer? peer,
        bool appearsInServiceDeviceList)
    {
        name = (name ?? "").Trim();
        if (name.Length == 0) return PeerPathKind.None;

        if (PhysicalLanPeers.Contains(name)
            || PeerNetworkPaths.HasPhysicalLanEvidence(peer, LocallyHeardEpochs))
            return PeerPathKind.PhysicalLan;

        if (RelayDirectPeers.Contains(name))
            return PeerPathKind.VirtualOverlay;

        if (VirtualOverlayPeers.Contains(name)
            || PeerNetworkPaths.HasVirtualOverlayEvidence(peer))
            return PeerPathKind.VirtualOverlay;

        if (appearsInServiceDeviceList
            || peer is { Origin: DiscoveryOrigin.Service }
            || peer is { AlternateOrigin: DiscoveryOrigin.Service })
            return PeerPathKind.Signaling;

        return PeerPathKind.None;
    }

    /// <summary>本机已有物理局域网路径时，服务列表应剔除该名（勿用 RFC1918 数字重合）。</summary>
    public bool ShouldOmitFromServiceList(string? name, DiscoveredPeer? peer = null)
    {
        name = (name ?? "").Trim();
        if (name.Length == 0) return false;
        return Resolve(name, peer, appearsInServiceDeviceList: true) == PeerPathKind.PhysicalLan;
    }

    public static int ToInventoryKind(PeerPathKind path) => path switch
    {
        PeerPathKind.PhysicalLan => DeviceInventoryItem.KindLocal,
        PeerPathKind.VirtualOverlay => DeviceInventoryItem.KindRemote,
        PeerPathKind.Signaling => DeviceInventoryItem.KindService,
        _ => DeviceInventoryItem.KindRemote
    };
}

/// <summary>路径判定纯函数（禁止用「候选 IP 落在本机网段数字」当作同局域网证明）。</summary>
public static class PeerNetworkPaths
{
    public static bool HasPhysicalLanEvidence(
        DiscoveredPeer? peer,
        IReadOnlySet<string>? locallyHeardEpochs)
    {
        if (peer == null) return false;

        // 组网对端只有在物理口近期真正发现到时才抬成本地；
        // 邻居表残留地址不能单独取消 overlay-only。
        if (IsOverlayOnlyPeer(peer))
            return false;

        // 物理口刚收到过发现包：必须是对端自己的局域网观测地址。
        // 信令服务与本机同网时，转发包的来源是服务端，不能把远端设备抬成本地。
        if (HasRecentPeerLanArrival(peer))
            return true;

        // 共享 epoch 只证明「对端自称在某个广播域」；还必须是物理口邻居，
        // 否则蒲公英转发的 UDP / 重叠网段会把跨网设备误标成本地。
        if (SharesHeardEpoch(peer, locallyHeardEpochs)
            && (IsPeerOwnDirectLanObservation(peer.ObservedIp, peer.Ip)
                || IsPeerOwnDirectLanObservation(peer.Ip, peer.Ip)
                || IsPeerOwnDirectLanObservation(peer.AlternateObservedIp, peer.AlternateIp)
                || IsPeerOwnDirectLanObservation(peer.AlternateIp, peer.AlternateIp)))
            return true;

        // UDP 局域网发现：必须是物理口直达或已解析邻居，不能只看网段数字
        if (peer.Origin == DiscoveryOrigin.Lan
            && HasPhysicalLanObservation(peer.Ip, peer.ObservedIp))
            return true;

        if (peer.AlternateOrigin == DiscoveryOrigin.Lan
            && HasPhysicalLanObservation(peer.AlternateIp, peer.AlternateObservedIp))
            return true;

        return IsPeerOwnDirectLanObservation(peer.ObservedIp, peer.Ip)
               || IsPeerOwnDirectLanObservation(peer.Ip, peer.Ip)
               || IsPeerOwnDirectLanObservation(peer.AlternateObservedIp, peer.AlternateIp)
               || IsPeerOwnDirectLanObservation(peer.AlternateIp, peer.AlternateIp);
    }

    public static bool HasVirtualOverlayEvidence(DiscoveredPeer? peer)
    {
        if (peer == null) return false;

        if (IsOverlayIp(peer.Ip) || IsOverlayIp(peer.ObservedIp)
            || IsOverlayIp(peer.AlternateIp) || IsOverlayIp(peer.AlternateObservedIp))
            return true;

        if (peer.Origin == DiscoveryOrigin.Virtual || peer.AlternateOrigin == DiscoveryOrigin.Virtual)
            return true;

        return false;
    }

    /// <summary>对端观测地址全部不在本机物理网段。</summary>
    public static bool IsCrossNetworkHost(DiscoveredPeer peer) => IsCrossNetworkLike(peer);

    /// <summary>观测/宣告主机是否落在本机物理或无线网段（仅网段数字，不证明直达）。</summary>
    public static bool IsPhysicalLanHost(string? ip)
        => !string.IsNullOrWhiteSpace(ip)
           && NicService.IsOnLocalPhysicalSubnet(ip)
           && !IsOverlayIp(ip);

    /// <summary>
    /// 对端在本机物理/无线广播域内直达：网段重合，且邻居表已解析出 MAC。
    /// </summary>
    public static bool IsDirectPhysicalLanHost(string? ip)
    {
        if (!IsPhysicalLanHost(ip)) return false;
        return LanNeighborScanner.MediumOfResolvedNeighbor(ip) != NicService.LocalMedium.None;
    }

    /// <summary>对端自己的物理局域网地址。信令服务端点即使与本机同网，也不是这台设备。</summary>
    public static bool IsPeerPhysicalLanHost(string? ip)
        => !SignalingServerIdentity.IsServerHost(ip) && IsPhysicalLanHost(ip);

    /// <summary>对端在本机广播域内直达，且地址不是信令服务。</summary>
    public static bool IsPeerDirectPhysicalLanHost(string? ip)
        => !SignalingServerIdentity.IsServerHost(ip) && IsDirectPhysicalLanHost(ip);

    /// <summary>
    /// 近期物理口收包，且观测到来源是对端自己的局域网地址。
    /// 观测地址缺失时才退回宣告地址；服务端转发地址一律不算。
    /// </summary>
    public static bool HasRecentPeerLanArrival(DiscoveredPeer? peer)
    {
        if (peer is not { HasRecentPhysicalArrival: true } || IsOverlayOnlyPeer(peer))
            return false;

        if (IsPeerOwnLanObservation(peer.ObservedIp, peer.Ip)
            || IsPeerOwnLanObservation(peer.AlternateObservedIp, peer.AlternateIp))
            return true;

        if (string.IsNullOrWhiteSpace(peer.ObservedIp) && IsPeerPhysicalLanHost(peer.Ip))
            return true;
        if (string.IsNullOrWhiteSpace(peer.AlternateObservedIp) && IsPeerPhysicalLanHost(peer.AlternateIp))
            return true;

        return false;
    }

    /// <summary>
    /// 观测地址是对端自己，而不是同网信令把远端宣告转过来。
    /// 宣告地址不在本机网段、观测地址却在本机网段且两者不同：转发源，不能当本地。
    /// </summary>
    public static bool IsPeerOwnLanObservation(string? observedIp, string? advertisedIp)
    {
        if (IsForwardedLanObservation(observedIp, advertisedIp))
            return false;
        return IsPeerPhysicalLanHost(observedIp);
    }

    /// <summary>UDP 来源落在本机网段，但对端宣告的是另一处地址：来源是转发节点。</summary>
    public static bool IsForwardedLanObservation(string? observedIp, string? advertisedIp)
    {
        var observed = (observedIp ?? "").Trim();
        var advertised = (advertisedIp ?? "").Trim();
        if (observed.Length == 0 || advertised.Length == 0)
            return false;
        if (string.Equals(observed, advertised, StringComparison.OrdinalIgnoreCase))
            return false;
        if (SignalingServerIdentity.IsServerHost(observed))
            return true;
        if (!IsPhysicalLanHost(observed))
            return false;
        if (IsOverlayIp(advertised) || NicService.IsTailscaleCgNat(advertised))
            return false;
        // 对端自己也在本机网段（多网卡）时，观测地址仍可能是它的另一块物理网卡
        if (IsPhysicalLanHost(advertised))
            return false;
        return true;
    }

    /// <summary>
    /// 控制面 TCP 对端是否走物理局域网。已建立的 socket 本身就是直达证据；
    /// 仍要求对端地址落在物理网段，避免把虚拟网地址当本地。
    /// </summary>
    public static bool IsPhysicalLanSocketIp(string? socketIp)
        => IsPhysicalLanHost(socketIp);

    /// <summary>对端本地通道：优先邻居所在口，其次收包口，再次唯一匹配的本机网段。</summary>
    public static int[] CollectLocalChannels(DiscoveredPeer? peer, string? livePeerIp = null, string? liveLocalIp = null)
    {
        var set = new SortedSet<int>();
        if (peer != null)
        {
            if (HasRecentPeerLanArrival(peer) && !IsOverlayOnlyPeer(peer))
            {
                if (peer.HasRecentWiredArrival)
                    set.Add(DeviceChannelKind.WiredLocal);
                if (peer.HasRecentWirelessArrival)
                    set.Add(DeviceChannelKind.WirelessLocal);
            }

            AddPeerNeighborMedia(set, peer.ObservedIp);
            AddPeerNeighborMedia(set, peer.Ip);
            AddPeerNeighborMedia(set, peer.AlternateObservedIp);
            AddPeerNeighborMedia(set, peer.AlternateIp);
        }

        AddPeerNeighborMedia(set, livePeerIp);
        // 已建立物理链路时，本机 socket 本地 IP 直接标明走的是有线口还是无线口
        if (IsPeerPhysicalLanHost(livePeerIp) || (!IsOverlayIp(livePeerIp) && IsPeerDirectPhysicalLanHost(livePeerIp)))
            AddMedium(set, NicService.MediumOfLocalIp(liveLocalIp));

        if (peer is { IsMobileDevice: true } && set.Remove(DeviceChannelKind.WiredLocal))
            set.Add(DeviceChannelKind.WirelessLocal);

        return [.. set];
    }

    /// <summary>对端记录里是否出现虚拟局域网地址或虚拟发现来源。</summary>
    public static bool HasOverlayAddressEvidence(DiscoveredPeer? peer)
    {
        if (peer == null) return false;
        if (IsOverlayIp(peer.Ip) || IsOverlayIp(peer.ObservedIp)
            || IsOverlayIp(peer.AlternateIp) || IsOverlayIp(peer.AlternateObservedIp))
            return true;
        if (NicService.IsTailscaleCgNat(peer.Ip) || NicService.IsTailscaleCgNat(peer.ObservedIp)
            || NicService.IsTailscaleCgNat(peer.AlternateIp) || NicService.IsTailscaleCgNat(peer.AlternateObservedIp))
            return true;
        return peer.Origin == DiscoveryOrigin.Virtual
               || peer.AlternateOrigin == DiscoveryOrigin.Virtual;
    }

    /// <summary>物理口近期收到发现，且对端局域网地址已是直达邻居。</summary>
    public static bool HasLivePhysicalLanDiscovery(DiscoveredPeer? peer)
    {
        if (peer is not { HasRecentPhysicalArrival: true })
            return false;
        return IsPeerOwnDirectLanObservation(peer.ObservedIp, peer.Ip)
               || IsPeerOwnDirectLanObservation(peer.Ip, peer.Ip)
               || IsPeerOwnDirectLanObservation(peer.AlternateObservedIp, peer.AlternateIp)
               || IsPeerOwnDirectLanObservation(peer.AlternateIp, peer.AlternateIp);
    }

    /// <summary>
    /// 组网对端在没有近期物理口发现前，不把邻居表残留地址当本地。
    /// 手机切到与本机同一 Wi-Fi 并被物理口发现后，本地通道要重新出现。
    /// 本机物理口控制面一旦接通，路径快照会另行写入 PhysicalLanPeers。
    /// </summary>
    public static bool MobileOverlayDefersPhysicalLan(DiscoveredPeer? peer)
    {
        if (peer == null || !HasOverlayAddressEvidence(peer))
            return false;
        if (HasLivePhysicalLanDiscovery(peer))
            return false;
        if (peer.IsMobileDevice)
            return true;
        return string.IsNullOrWhiteSpace(peer.DeviceClass)
               && string.IsNullOrWhiteSpace(peer.Platform);
    }

    /// <summary>
    /// 对端当前只走虚拟局域网：至少有一个 overlay 地址，且没有正在工作的物理口路径。
    /// 邻居表里残留的局域网地址不能单独取消 overlay-only；物理口近期发现到直达邻居后，本地通道与虚拟通道并存。
    /// </summary>
    public static bool IsOverlayOnlyPeer(DiscoveredPeer? peer)
    {
        if (peer == null) return false;
        var hosts = new[]
        {
            peer.ObservedIp, peer.Ip, peer.AlternateObservedIp, peer.AlternateIp
        };
        var anyOverlay = false;
        var anyDirectLan = false;
        foreach (var host in hosts)
        {
            if (string.IsNullOrWhiteSpace(host)) continue;
            if (IsOverlayIp(host) || NicService.IsTailscaleCgNat(host))
            {
                anyOverlay = true;
                continue;
            }

            if (IsPeerDirectPhysicalLanHost(host))
                anyDirectLan = true;
        }

        if (!anyOverlay)
            anyOverlay = peer.Origin == DiscoveryOrigin.Virtual
                         || peer.AlternateOrigin == DiscoveryOrigin.Virtual;
        if (!anyOverlay) return false;
        if (MobileOverlayDefersPhysicalLan(peer)) return true;
        // 没有近期物理口收包时，ARP 邻居不足以把组网对端改判成本地
        if (anyDirectLan && peer.HasRecentPhysicalArrival)
            return false;
        return true;
    }

    private static void AddMedium(SortedSet<int> set, NicService.LocalMedium medium)
    {
        var channel = NicService.ToLocalChannel(medium);
        if (channel > 0) set.Add(channel);
    }

    private static void AddPeerNeighborMedia(SortedSet<int> set, string? ip)
    {
        if (!IsPeerPhysicalLanHost(ip) || NicService.IsTailscaleCgNat(ip))
            return;
        foreach (var medium in LanNeighborScanner.MediaOfResolvedNeighbor(ip))
            AddMedium(set, medium);
    }

    public static bool SharesHeardEpoch(
        DiscoveredPeer? peer,
        IReadOnlySet<string>? locallyHeardEpochs)
    {
        if (peer?.LanEpochIds is not { Count: > 0 } || locallyHeardEpochs is not { Count: > 0 })
            return false;
        foreach (var e in peer.LanEpochIds)
        {
            if (string.IsNullOrWhiteSpace(e)) continue;
            if (locallyHeardEpochs.Contains(e.Trim()))
                return true;
        }

        return false;
    }

    public static List<RelayDiscoveredDevice> WithoutPhysicalLanPeers(
        IEnumerable<RelayDiscoveredDevice>? devices,
        PeerPathContext? pathContext,
        IReadOnlyDictionary<string, DiscoveredPeer>? peersByName)
    {
        if (devices == null) return [];
        var ctx = pathContext ?? PeerPathContext.Empty;
        var list = new List<RelayDiscoveredDevice>();
        foreach (var d in devices)
        {
            if (d == null || string.IsNullOrWhiteSpace(d.Name)) continue;
            DiscoveredPeer? peer = null;
            peersByName?.TryGetValue(d.Name.Trim(), out peer);
            if (ctx.ShouldOmitFromServiceList(d.Name, peer))
                continue;
            list.Add(new RelayDiscoveredDevice
            {
                Id = d.Id,
                Name = d.Name,
                Online = d.Online,
                RttMs = d.RttMs,
                TcpPort = d.TcpPort,
                RemoteAddress = d.RemoteAddress,
                CandidateAddresses = d.CandidateAddresses is { Count: > 0 }
                    ? d.CandidateAddresses.ToList()
                    : []
            });
        }

        return list
            .OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static bool HasPhysicalLanObservation(string? ip, string? observed)
    {
        var host = !string.IsNullOrWhiteSpace(observed) ? observed : ip;
        return IsPeerOwnDirectLanObservation(host, ip);
    }

    private static bool IsPeerOwnDirectLanObservation(string? observedIp, string? advertisedIp)
    {
        if (IsForwardedLanObservation(observedIp, advertisedIp))
            return false;
        return IsPeerDirectPhysicalLanHost(observedIp);
    }

    private static bool IsCrossNetworkLike(DiscoveredPeer peer)
    {
        if (IsOverlayIp(peer.Ip) || IsOverlayIp(peer.ObservedIp)
            || IsOverlayIp(peer.AlternateIp) || IsOverlayIp(peer.AlternateObservedIp))
            return true;
        var hasIp = !string.IsNullOrWhiteSpace(peer.Ip) || !string.IsNullOrWhiteSpace(peer.ObservedIp)
                    || !string.IsNullOrWhiteSpace(peer.AlternateIp) || !string.IsNullOrWhiteSpace(peer.AlternateObservedIp);
        if (!hasIp) return false;
        return !IsPeerDirectPhysicalLanHost(peer.Ip)
               && !IsPeerDirectPhysicalLanHost(peer.ObservedIp)
               && !IsPeerDirectPhysicalLanHost(peer.AlternateIp)
               && !IsPeerDirectPhysicalLanHost(peer.AlternateObservedIp)
               && !HasRecentPeerLanArrival(peer);
    }

    public static bool IsOverlayIp(string? ip)
    {
        if (string.IsNullOrWhiteSpace(ip)) return false;
        if (NicService.IsTailscaleCgNat(ip)) return true;
        // 落在本机 overlay 网卡（Tailscale / 蒲公英等）同网段，才算虚拟局域网地址
        return NicService.IsOnLocalOverlaySubnet(ip);
    }
}
