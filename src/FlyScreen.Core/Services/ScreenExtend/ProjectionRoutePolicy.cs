using FlyScreen.Services.Network;

namespace FlyScreen.Services.ScreenExtend;

/// <summary>投影 Sink 候选（直连或经操作机一跳中继）。</summary>
public sealed record ProjectionSinkCandidate(
    string PeerName,
    string Label,
    bool ViaOperatorRelay);

public enum ProjectionRouteKind
{
    None,
    Direct,
    ViaOperatorRelay
}

public readonly record struct ProjectionRoute(
    ProjectionRouteKind Kind,
    string? RelayPeer);

/// <summary>
/// 投影拓扑选路：直连优先；可选经当前操作机一跳媒体中继。
/// </summary>
public static class ProjectionRoutePolicy
{
    /// <summary>本机作 Host 时的 Sink 列表（仅直连）。</summary>
    public static IReadOnlyList<ProjectionSinkCandidate> ListLocalSinkCandidates(
        ConnectionManager connections)
    {
        var self = LocalPeerIdentity.MachineName;
        var list = new List<ProjectionSinkCandidate>();
        foreach (var name in connections.GetLocalReachableProjectionPeers())
        {
            if (string.Equals(name, self, StringComparison.OrdinalIgnoreCase)) continue;
            list.Add(new ProjectionSinkCandidate(name, name, ViaOperatorRelay: false));
        }

        list.Sort((a, b) => string.Compare(a.PeerName, b.PeerName, StringComparison.OrdinalIgnoreCase));
        return list;
    }

    /// <summary>
    /// 请 <paramref name="hostPeer"/> 作 Host 时可选的 Sink。
    /// <paramref name="relayEnabled"/> 为 true 时并入操作机直连邻居（经本机中继）。
    /// </summary>
    public static IReadOnlyList<ProjectionSinkCandidate> ListSinkCandidatesForHost(
        ConnectionManager connections,
        string hostPeer,
        bool relayEnabled)
    {
        var host = (hostPeer ?? "").Trim();
        var self = LocalPeerIdentity.MachineName;
        if (string.IsNullOrWhiteSpace(host))
            return Array.Empty<ProjectionSinkCandidate>();

        if (string.Equals(host, self, StringComparison.OrdinalIgnoreCase))
            return ListLocalSinkCandidates(connections);

        var map = new Dictionary<string, ProjectionSinkCandidate>(StringComparer.OrdinalIgnoreCase);

        foreach (var name in GetHostDirectSinks(connections, host))
        {
            if (string.Equals(name, host, StringComparison.OrdinalIgnoreCase)) continue;
            map[name] = new ProjectionSinkCandidate(name, name, ViaOperatorRelay: false);
        }

        if (relayEnabled)
        {
            foreach (var local in ListLocalSinkCandidates(connections))
            {
                if (string.Equals(local.PeerName, host, StringComparison.OrdinalIgnoreCase)) continue;
                if (map.ContainsKey(local.PeerName)) continue; // 直连优先
                map[local.PeerName] = new ProjectionSinkCandidate(
                    local.PeerName,
                    local.PeerName + "（经本机）",
                    ViaOperatorRelay: true);
            }

            // 操作机自身也常是 Sink（直连回本机）
            if (!map.ContainsKey(self)
                && !string.Equals(host, self, StringComparison.OrdinalIgnoreCase))
            {
                // 本机须在 host 直连集，或中继开启时 host 已连通操作机
                if (HostListsPeer(connections, host, self)
                    || connections.IsPeerReachable(host))
                {
                    map[self] = new ProjectionSinkCandidate(self, self + "（本机）", ViaOperatorRelay: false);
                }
            }
        }

        // 中继关：确保本机若在直连集则带「本机」标注
        if (!relayEnabled && map.TryGetValue(self, out var selfCand) && !selfCand.Label.Contains('（'))
            map[self] = selfCand with { Label = self + "（本机）" };

        var result = map.Values.ToList();
        result.Sort((a, b) => string.Compare(a.PeerName, b.PeerName, StringComparison.OrdinalIgnoreCase));
        return result;
    }

    public static ProjectionRoute ResolveRoute(
        ConnectionManager connections,
        string hostPeer,
        string sinkPeer,
        bool relayEnabled,
        string? operatorPeer = null)
    {
        var host = (hostPeer ?? "").Trim();
        var sink = (sinkPeer ?? "").Trim();
        var op = string.IsNullOrWhiteSpace(operatorPeer)
            ? LocalPeerIdentity.MachineName
            : operatorPeer.Trim();

        if (string.IsNullOrWhiteSpace(host) || string.IsNullOrWhiteSpace(sink))
            return new ProjectionRoute(ProjectionRouteKind.None, null);
        if (string.Equals(host, sink, StringComparison.OrdinalIgnoreCase))
            return new ProjectionRoute(ProjectionRouteKind.None, null);

        if (string.Equals(host, op, StringComparison.OrdinalIgnoreCase))
        {
            // 本机作 Host：仅直连
            return connections.IsPeerReachable(sink) && ScreenExtendTargets.IsEligiblePeer(connections, sink)
                ? new ProjectionRoute(ProjectionRouteKind.Direct, null)
                : new ProjectionRoute(ProjectionRouteKind.None, null);
        }

        if (HostCanReachSinkDirect(connections, host, sink))
            return new ProjectionRoute(ProjectionRouteKind.Direct, null);

        if (relayEnabled
            && connections.IsPeerReachable(host)
            && (string.Equals(sink, op, StringComparison.OrdinalIgnoreCase)
                || connections.IsPeerReachable(sink)))
        {
            // sink=操作机：其实是直连到请求方，不必中继
            if (string.Equals(sink, op, StringComparison.OrdinalIgnoreCase)
                && HostCanReachSinkDirect(connections, host, sink))
                return new ProjectionRoute(ProjectionRouteKind.Direct, null);

            if (string.Equals(sink, op, StringComparison.OrdinalIgnoreCase))
                return new ProjectionRoute(ProjectionRouteKind.Direct, null);

            return new ProjectionRoute(ProjectionRouteKind.ViaOperatorRelay, op);
        }

        return new ProjectionRoute(ProjectionRouteKind.None, null);
    }

    private static IEnumerable<string> GetHostDirectSinks(ConnectionManager connections, string host)
    {
        var info = connections.GetPeerRemoteInfo(host);
        if (info?.ReachablePeers is { Length: > 0 } peers)
        {
            foreach (var p in peers)
            {
                if (string.IsNullOrWhiteSpace(p)) continue;
                yield return p.Trim();
            }
            yield break;
        }

        // 旧端未宣告：保守仅本机（操作机）
        yield return LocalPeerIdentity.MachineName;
    }

    private static bool HostListsPeer(ConnectionManager connections, string host, string peer)
    {
        foreach (var p in GetHostDirectSinks(connections, host))
        {
            if (string.Equals(p, peer, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    private static bool HostCanReachSinkDirect(ConnectionManager connections, string host, string sink)
    {
        // 本机即 Host
        if (string.Equals(host, LocalPeerIdentity.MachineName, StringComparison.OrdinalIgnoreCase))
            return connections.IsPeerReachable(sink);

        // 对端宣告含 sink，或本机作为 sink 且已连通 host（旧端回退）
        if (HostListsPeer(connections, host, sink))
            return true;

        var info = connections.GetPeerRemoteInfo(host);
        if (info?.ReachablePeers == null
            && string.Equals(sink, LocalPeerIdentity.MachineName, StringComparison.OrdinalIgnoreCase)
            && connections.IsPeerReachable(host))
            return true;

        return false;
    }
}
