using FlyScreen.Helpers.Localization;

namespace FlyScreen.Models;

/// <summary>
/// 设备管理「类型」列的真实发现通道。数值越小优先级越高（通信也按此顺序）。
/// 有线与无线可能同网也可能分网，分别记为有线本地 / 无线本地。
/// 本地优先于服务发现。有线 / 无线一律写进类型列（有线本地 / 无线本地），地址列只留 host:port。
/// 连接仍先有线后无线。
/// 虚拟局域网自动发现，显示「虚拟」，仍属远程一类，不能加入电脑布局。
/// 「远程」留给连接配置里真正可直接访问的设备。
/// </summary>
public static class DeviceChannelKind
{
    /// <summary>有线局域网直接发现。</summary>
    public const int WiredLocal = 1;
    /// <summary>无线局域网直接发现。</summary>
    public const int WirelessLocal = 2;
    /// <summary>通过中继节点直接发现。</summary>
    public const int Relay = 3;
    /// <summary>连接配置中真正远程、可直接访问的设备。</summary>
    public const int Remote = 4;
    /// <summary>通过信令服务发现。界面显示「服务」。</summary>
    public const int Signaling = 5;
    /// <summary>通过中继节点 + 信令服务发现。界面显示「中继 · 服务」。</summary>
    public const int RelaySignaling = 6;
    /// <summary>其它未能归入以上通道的发现。</summary>
    public const int Other = 7;
    /// <summary>虚拟局域网自动发现（Tailscale / 蒲公英等）。界面显示「虚拟」，属远程一类。</summary>
    public const int Virtual = 8;

    public static readonly int[] All =
    [
        WiredLocal, WirelessLocal, Relay, Remote, Signaling, RelaySignaling, Other, Virtual
    ];

    public static bool IsKnown(int channel)
        => channel is >= WiredLocal and <= Other || channel == Virtual;

    public static bool IsLocal(int channel)
        => channel is WiredLocal or WirelessLocal;

    /// <summary>虚拟仍按远程一类处理：可投影，但不能加入电脑布局。</summary>
    public static bool IsRemoteLike(int channel)
        => channel is Remote or Virtual or Relay;

    public static bool HasLocal(IReadOnlyList<int>? channels)
        => channels != null && channels.Any(IsLocal);

    public static string Label(int channel) => channel switch
    {
        WiredLocal => Loc.T("Net.Channel.WiredLocal"),
        WirelessLocal => Loc.T("Net.Channel.WirelessLocal"),
        Relay => Loc.T("Net.Channel.Relay"),
        Remote => Loc.T("Net.Channel.Remote"),
        Virtual => Loc.T("Net.Channel.Virtual"),
        Signaling => Loc.T("Net.Channel.Signaling"),
        RelaySignaling => Loc.T("Net.Channel.RelaySignaling"),
        _ => Loc.T("Net.Channel.Other")
    };

    public static int[] Normalize(IEnumerable<int>? channels)
    {
        var set = new SortedSet<int>();
        if (channels != null)
        {
            foreach (var c in channels)
            {
                if (IsKnown(c)) set.Add(c);
            }
        }

        return set.Count == 0 ? [Other] : [.. set];
    }

    public static int[] Union(IEnumerable<int>? a, IEnumerable<int>? b)
    {
        var set = new SortedSet<int>();
        foreach (var c in a ?? [])
            if (IsKnown(c)) set.Add(c);
        foreach (var c in b ?? [])
            if (IsKnown(c)) set.Add(c);
        return set.Count == 0 ? [Other] : [.. set];
    }

    public static bool Contains(IReadOnlyList<int>? channels, int channel)
        => channels != null && channels.Contains(channel);

    /// <summary>通信排序：虚拟与远程同级，避免 Virtual=8 被排到「其他」之后。</summary>
    public static int Priority(int channel)
        => channel == Virtual ? Remote : channel;

    public static int Best(IReadOnlyList<int>? channels)
    {
        if (channels is not { Count: > 0 }) return Other;
        var best = Other;
        var bestPri = Priority(Other);
        foreach (var c in channels)
        {
            if (!IsKnown(c)) continue;
            var pri = Priority(c);
            if (pri < bestPri || (pri == bestPri && c < best))
            {
                best = c;
                bestPri = pri;
            }
        }

        return best;
    }

    /// <summary>兼容旧 Kind：本地=0 / 远程=1 / 服务=2。有线或无线本地都视为本地；虚拟视为远程。</summary>
    public static int ToLegacyKind(IReadOnlyList<int>? channels)
    {
        var best = Best(channels);
        return best switch
        {
            WiredLocal or WirelessLocal => DeviceInventoryItem.KindLocal,
            Remote or Virtual or Relay => DeviceInventoryItem.KindRemote,
            _ => DeviceInventoryItem.KindService
        };
    }

    public static int[] FromLegacyKind(int kind) => kind switch
    {
        DeviceInventoryItem.KindLocal => [WiredLocal],
        DeviceInventoryItem.KindRemote => [Remote],
        DeviceInventoryItem.KindService => [Signaling],
        _ => [Other]
    };

    /// <summary>拆行展示用通道：中继+信令收成「中继 · 服务」，其余各占一行。</summary>
    public static int[] DisplayChannels(IReadOnlyList<int>? channels)
    {
        var list = Normalize(channels);
        var result = new List<int>();
        if (Contains(list, WiredLocal)) result.Add(WiredLocal);
        if (Contains(list, WirelessLocal)) result.Add(WirelessLocal);

        var relay = Contains(list, Relay) || Contains(list, RelaySignaling);
        var service = Contains(list, Signaling) || Contains(list, RelaySignaling);
        if (relay && service)
            result.Add(RelaySignaling);
        else if (relay)
            result.Add(Relay);
        else if (service)
            result.Add(Signaling);

        if (Contains(list, Virtual)) result.Add(Virtual);
        if (Contains(list, Remote)) result.Add(Remote);
        if (Contains(list, Other) && result.Count == 0)
            result.Add(Other);
        return result.Count == 0 ? [Other] : [.. result];
    }

    /// <summary>
    /// 单通道行的类型文案。有线 / 无线一律写「有线本地 / 无线本地」，不再收成「本地」。
    /// </summary>
    public static string RowLabel(int channel, bool isLocalMachine, IReadOnlyList<int>? deviceChannels)
    {
        _ = isLocalMachine;
        _ = deviceChannels;
        if (IsLocal(channel))
            return Label(channel);

        return channel == RelaySignaling ? Loc.T("Net.Channel.RelaySignaling") : Label(channel);
    }

    public static string FormatLabel(IReadOnlyList<int>? channels)
    {
        var list = Normalize(channels);
        var wired = Contains(list, WiredLocal);
        var wireless = Contains(list, WirelessLocal);
        var local = wired || wireless;
        var parts = new List<string>();

        if (local)
        {
            // 有本地就只展示本地口径，服务发现留给真正跨网的设备
            if (wired) parts.Add(Label(WiredLocal));
            if (wireless) parts.Add(Label(WirelessLocal));

            if (Contains(list, Virtual))
                parts.Add(Label(Virtual));
            if (Contains(list, Remote))
                parts.Add(Label(Remote));
            return string.Join(" · ", parts);
        }

        var relay = Contains(list, Relay) || Contains(list, RelaySignaling);
        var service = Contains(list, Signaling) || Contains(list, RelaySignaling);
        if (relay && service)
            parts.Add(Loc.T("Net.Channel.RelaySignaling"));
        else if (relay)
            parts.Add(Label(Relay));
        else if (service)
            parts.Add(Label(Signaling));

        if (Contains(list, Virtual))
            parts.Add(Label(Virtual));
        if (Contains(list, Remote))
            parts.Add(Label(Remote));
        if (Contains(list, Other) && parts.Count == 0)
            parts.Add(Label(Other));

        return parts.Count == 0 ? Label(Other) : string.Join(" · ", parts);
    }

    /// <summary>
    /// 筛选：0 全部；1 本地（有线或无线）；2 远程（含虚拟）；3 服务（中继 / 信令 / 中继信令 / 其他）。
    /// 多通道设备只要命中其中一条即显示。
    /// </summary>
    public static bool MatchesFilter(IReadOnlyList<int>? channels, int filterIndex)
    {
        if (filterIndex <= 0) return true;
        var list = channels ?? [];
        return filterIndex switch
        {
            1 => HasLocal(list),
            2 => Contains(list, Remote) || Contains(list, Virtual),
            3 => Contains(list, Relay)
                 || Contains(list, Signaling)
                 || Contains(list, RelaySignaling)
                 || Contains(list, Other),
            _ => true
        };
    }
}
