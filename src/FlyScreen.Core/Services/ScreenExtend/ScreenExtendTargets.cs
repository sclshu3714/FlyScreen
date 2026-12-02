using FlyScreen.Services.Network;

namespace FlyScreen.Services.ScreenExtend;

/// <summary>
/// 主窗体「投影」目标。以本机已连通且可作 Sink 的对端为准（含信令/远程直连），
/// 与设备管理「请对端作 Host」路径分离。
/// </summary>
public static class ScreenExtendTargets
{
    /// <summary>可开始投影的已连通对端。</summary>
    public static IReadOnlyList<string> ListEligible(ConnectionManager connections)
    {
        var list = new List<string>();
        foreach (var name in ListForPicker(connections))
        {
            if (!connections.GetPeerStatus(name).Bidirectional
                && !connections.IsPeerReachable(name))
                continue;
            if (!connections.GetPeerStatus(name).Bidirectional
                && !connections.GetPeerStatus(name).AnyAlive)
                continue;
            // 主窗发起仍偏好双向；仅可达也允许（AdHoc/信令）
            if (connections.IsPeerReachable(name))
                list.Add(name);
        }

        list.Sort(StringComparer.OrdinalIgnoreCase);
        return list;
    }

    /// <summary>
    /// 主窗投影下拉：本机直连可投对端（布局 + 信令/远程已连通）。
    /// </summary>
    public static IReadOnlyList<string> ListForPicker(ConnectionManager connections, string? preferPeer = null)
    {
        var set = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var c in ProjectionRoutePolicy.ListLocalSinkCandidates(connections))
            set.Add(c.PeerName);

        // 兼容：布局内合格对端即使暂时未进 Reachable 列表也并入
        foreach (var name in connections.LayoutPeers())
        {
            if (!IsEligiblePeer(connections, name)) continue;
            if (connections.IsLayoutIneligiblePeer(name) && !connections.IsPeerReachable(name))
                continue;
            if (connections.IsPeerReachable(name))
                set.Add(name);
        }

        _ = preferPeer;
        return set.ToList();
    }

    /// <summary>
    /// 主窗投影接收端：宣告 ScreenExtendSink，或电脑/大屏形态。
    /// 手机/平板仅在对端明确宣告 Sink 时可选（旧端无 Sink 仍排除）。
    /// </summary>
    public static bool IsEligiblePeer(ConnectionManager connections, string peerName)
    {
        if (string.IsNullOrWhiteSpace(peerName)) return false;

        // 对端自身 Caps（勿用 PeerSupports/Intersect：手机 Host 无 Sink 时勿把本机 Sink 交掉）
        if (connections.PeerAdvertises(peerName, PeerCaps.ScreenExtendSink))
            return true;

        var info = connections.GetPeerRemoteInfo(peerName);
        var dc = info?.DeviceClass;

        if (string.Equals(dc, PeerDeviceClass.Phone, StringComparison.OrdinalIgnoreCase)
            || string.Equals(dc, PeerDeviceClass.Tablet, StringComparison.OrdinalIgnoreCase))
            return false; // 旧手机未宣告 Sink

        if (string.IsNullOrWhiteSpace(dc)
            || string.Equals(dc, PeerDeviceClass.Unknown, StringComparison.OrdinalIgnoreCase))
            return true; // 尚未握完手或旧端：仍允许列出

        return string.Equals(dc, PeerDeviceClass.Desktop, StringComparison.OrdinalIgnoreCase)
               || string.Equals(dc, PeerDeviceClass.Tv, StringComparison.OrdinalIgnoreCase);
    }
}
