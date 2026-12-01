using FlyScreen.Services.Network;

namespace FlyScreen.Services.ScreenExtend;

/// <summary>
/// 主窗体「投影」目标（与设备管理远程/中转投影完全分离）。
/// 来源以「电脑布局」槽位为准；对端宣告 <see cref="PeerCaps.ScreenExtendSink"/> 即可接收（含手机）。
/// </summary>
public static class ScreenExtendTargets
{
    /// <summary>可开始投影的布局内已连通对端。</summary>
    public static IReadOnlyList<string> ListEligible(ConnectionManager connections)
    {
        var list = new List<string>();
        foreach (var name in ListForPicker(connections))
        {
            if (!connections.GetPeerStatus(name).Bidirectional) continue;
            list.Add(name);
        }

        list.Sort(StringComparer.OrdinalIgnoreCase);
        return list;
    }

    /// <summary>
    /// 主窗投影下拉：布局槽位中的合格对端。
    /// 手机槽位可能尚未写入对端名时，额外并入已连通且非远程的局域网对端。
    /// </summary>
    public static IReadOnlyList<string> ListForPicker(ConnectionManager connections, string? preferPeer = null)
    {
        var set = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var name in connections.LayoutPeers())
        {
            if (!IsEligiblePeer(connections, name)) continue;
            set.Add(name);
        }

        // 手机/平板：对端可能只在链路上（本机槽位未写入），补已连通的局域网对端
        if (IsMobileClient())
        {
            foreach (var name in connections.ListLivePeerNames())
            {
                if (set.Contains(name)) continue;
                if (connections.IsLayoutIneligiblePeer(name)) continue;
                if (!IsEligiblePeer(connections, name)) continue;
                set.Add(name);
            }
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

    private static bool IsMobileClient()
        => string.Equals(LocalPeerIdentity.DeviceClass, PeerDeviceClass.Phone, StringComparison.OrdinalIgnoreCase)
           || string.Equals(LocalPeerIdentity.DeviceClass, PeerDeviceClass.Tablet, StringComparison.OrdinalIgnoreCase);
}
