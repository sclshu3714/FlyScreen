using System.Net;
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

    /// <summary>
    /// 已建立 TCP 链路的实测地址：键=对端机器名，值=本机 socket 观测到的对端 IP。
    /// 设备管理优先用它——对端自报 / 中继快照里的 IP 可能是它选错的虚拟网卡。
    /// </summary>
    public IReadOnlyDictionary<string, string> LivePeerAddresses { get; init; }
        = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>本机在已建立链路上实际使用的 IP（对端看到的我方地址）。</summary>
    public string LiveLocalAddress { get; init; } = "";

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

        if (SharesHeardEpoch(peer, locallyHeardEpochs))
            return true;

        // UDP 局域网发现：Origin=Lan 且观测地址不是 overlay（观测来自真实收包，不是信令候选）
        if (peer.Origin == DiscoveryOrigin.Lan
            && HasNonOverlayLanObservation(peer.Ip, peer.ObservedIp))
            return true;

        if (peer.AlternateOrigin == DiscoveryOrigin.Lan
            && HasNonOverlayLanObservation(peer.AlternateIp, peer.AlternateObservedIp))
            return true;

        return false;
    }

    public static bool HasVirtualOverlayEvidence(DiscoveredPeer? peer)
    {
        if (peer == null) return false;
        if (HasPhysicalLanEvidence(peer, null)) return false;

        if (IsOverlayIp(peer.Ip) || IsOverlayIp(peer.ObservedIp)
            || IsOverlayIp(peer.AlternateIp) || IsOverlayIp(peer.AlternateObservedIp))
            return true;

        if (peer.Origin == DiscoveryOrigin.Remote || peer.AlternateOrigin == DiscoveryOrigin.Remote)
            return true;

        // 跨网且非服务：组网
        if (peer.Origin != DiscoveryOrigin.Service
            && peer.AlternateOrigin != DiscoveryOrigin.Service
            && IsCrossNetworkLike(peer))
            return true;

        return false;
    }

    /// <summary>
    /// 控制面 TCP 对端 socket IP 落在本机物理网卡：真实包路径，可用网段判断。
    /// （与信令里自报的 192.168.1.x 候选不同。）
    /// </summary>
    public static bool IsPhysicalLanSocketIp(string? socketIp)
        => !string.IsNullOrWhiteSpace(socketIp)
           && NicService.IsOnLocalPhysicalSubnet(socketIp)
           && !IsOverlayIp(socketIp);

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

    private static bool HasNonOverlayLanObservation(string? ip, string? observed)
    {
        // 必须有观测或宣告地址，且不是 overlay；不要求「落在本机网段」——
        // Origin=Lan 本身表示本机 UDP 收到过该对端。
        var host = !string.IsNullOrWhiteSpace(observed) ? observed : ip;
        if (string.IsNullOrWhiteSpace(host)) return false;
        return !IsOverlayIp(host);
    }

    private static bool IsCrossNetworkLike(DiscoveredPeer peer)
    {
        if (IsOverlayIp(peer.Ip) || IsOverlayIp(peer.ObservedIp))
            return true;
        var hasIp = !string.IsNullOrWhiteSpace(peer.Ip) || !string.IsNullOrWhiteSpace(peer.ObservedIp);
        if (!hasIp) return false;
        return !NicService.IsOnLocalPhysicalSubnet(peer.Ip)
               && !NicService.IsOnLocalPhysicalSubnet(peer.ObservedIp);
    }

    public static bool IsOverlayIp(string? ip)
    {
        if (string.IsNullOrWhiteSpace(ip)) return false;
        if (NicService.IsTailscaleCgNat(ip)) return true;
        // 蒲公英等常见虚拟组网段：仅作 overlay 启发式；真同网仍靠 UDP Origin=Lan / epoch
        if (!IPAddress.TryParse(ip.Trim(), out var addr)
            || addr.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork)
            return false;
        var b = addr.GetAddressBytes();
        // Oray 常见 172.16.0.0/12 中的组网地址与 Docker 172.17 区分：不在此一律当 overlay
        return false;
    }
}
