using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using FlyScreen.Services.Network.Relay;

namespace FlyScreen.Services.Network.Topology;

/// <summary>
/// 中继拓扑上报数据源：网卡、广播域、对端可达性、角色。
/// 数据由各本机服务注入（<see cref="LanEpochsProvider"/> 等），本类只做归一化与打包，
/// 不发网络请求、不持有连接，便于单测。
/// </summary>
public static class NetworkTopologyCollector
{
    /// <summary>物理/无线广播域世代（DiscoveryService.GetLocalPhysicalLanEpochIds）。</summary>
    public static Func<IReadOnlyList<string>>? LanEpochsProvider { get; set; }

    /// <summary>本机实测到的对端路径（ConnectionManager 依据发现/控制面链路生成）。</summary>
    public static Func<IReadOnlyList<RelayPeerReachability>>? PeersProvider { get; set; }

    /// <summary>本机角色（勾选「作为中继节点」）。</summary>
    public static Func<RelayRolesInfo?>? RolesProvider { get; set; }

    private static readonly string[] VmKeywords =
    [
        "VirtualBox", "VMware", "Hyper-V", "HyperV", "vEthernet", "Docker", "WSL",
        "Bluetooth", "Teredo", "ISATAP", "NPCAP", "Npcap", "Loopback", "Pseudo"
    ];

    private static readonly (string Key, string Provider)[] OverlayProviders =
    [
        ("tailscale", "tailscale"),
        ("zerotier", "zerotier"),
        ("oray", "oray"),
        ("oraybox", "oray"),
        ("pgyer", "oray"),
        ("pgyvisitor", "oray"),
        ("蒲公英", "oray"),
        ("wireguard", "wireguard"),
        ("openvpn", "openvpn"),
        ("tap-windows", "openvpn"),
        ("tap adapter", "openvpn"),
        ("sangfor", "other"),
        ("inode", "other"),
        ("easyconnect", "other"),
        ("sslvpn", "other"),
        ("anyconnect", "other"),
        ("fortinet", "other"),
        ("softether", "other"),
        ("hamachi", "other")
    ];

    /// <summary>当前网卡快照（含 overlay；跳过环回、APIPA、Docker/VM 虚拟口）。</summary>
    public static List<RelayNicDescriptor> CollectNics()
    {
        var list = new List<RelayNicDescriptor>();
        try
        {
            foreach (var nic in NicService.GetAllNetworkInterfacesCached())
            {
                if (nic.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                if (nic.OperationalStatus != OperationalStatus.Up) continue;

                var (overlay, kind, provider) = Classify(nic);
                if (kind is null) continue;

                IPInterfaceProperties props;
                try { props = nic.GetIPProperties(); }
                catch { continue; }

                foreach (var uni in props.UnicastAddresses)
                {
                    if (uni.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                    if (IsUnusable(uni.Address)) continue;

                    var prefix = 0;
                    try { prefix = MaskToPrefix(uni.IPv4Mask); }
                    catch { prefix = 0; }

                    list.Add(new RelayNicDescriptor
                    {
                        Kind = kind,
                        Name = Sanitize(nic.Name, 64),
                        Ipv4 = uni.Address.ToString(),
                        Prefix = prefix is > 0 and <= 32 ? prefix : null,
                        Mac = kind == "physical" || kind == "wifi" ? FormatMac(nic.GetPhysicalAddress()) : null,
                        Provider = provider,
                        Overlay = overlay
                    });
                }
            }
        }
        catch
        {
            // 网卡枚举失败：拓扑降级为服务端推断，不影响主流程
        }

        // Android 等平台枚举网卡常失败或拿不到掩码：用 Wifi 提示地址补一条，WOL 才能打到子网广播
        try
        {
            var hint = NicService.PreferredIpv4Hint?.Invoke();
            if (!string.IsNullOrWhiteSpace(hint)
                && IPAddress.TryParse(hint, out var hintIp)
                && hintIp.AddressFamily == AddressFamily.InterNetwork
                && !IPAddress.IsLoopback(hintIp)
                && !list.Any(n => string.Equals(n.Ipv4, hint, StringComparison.OrdinalIgnoreCase)))
            {
                list.Add(new RelayNicDescriptor
                {
                    Kind = "wifi",
                    Name = "wlan",
                    Ipv4 = hint,
                    Prefix = 24
                });
            }
        }
        catch
        {
            // 提示地址不可用时仍返回已枚举结果
        }

        return list
            .GroupBy(n => n.Ipv4 ?? "", StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .Take(24)
            .ToList();
    }

    public static List<string> CollectLanEpochs()
    {
        try
        {
            var epochs = LanEpochsProvider?.Invoke();
            if (epochs is not { Count: > 0 }) return [];
            return epochs.Where(e => !string.IsNullOrWhiteSpace(e))
                .Select(e => e.Trim())
                .Where(e => e.Length <= 64)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(16)
                .ToList();
        }
        catch
        {
            return [];
        }
    }

    public static List<RelayPeerReachability> CollectPeers()
    {
        try
        {
            var peers = PeersProvider?.Invoke();
            return peers is { Count: > 0 } ? [.. peers.Take(128)] : [];
        }
        catch
        {
            return [];
        }
    }

    public static RelayRolesInfo? CollectRoles()
    {
        try
        {
            return RolesProvider?.Invoke();
        }
        catch
        {
            return null;
        }
    }

    /// <summary>组装一次完整上报（hello 与周期上报共用同一份网卡/广播域口径）。</summary>
    public static RelayTopologyReport BuildReport(int seq)
    {
        var nics = CollectNics();
        var epochs = CollectLanEpochs();
        var peers = CollectPeers();
        return new RelayTopologyReport
        {
            Ts = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            Seq = seq,
            Nics = nics.Count > 0 ? nics : null,
            LanEpochIds = epochs.Count > 0 ? epochs : null,
            Peers = peers.Count > 0 ? peers : null,
            Roles = CollectRoles()
        };
    }

    private static (bool Overlay, string? Kind, string? Provider) Classify(NetworkInterface nic)
    {
        var text = (nic.Name + " " + nic.Description).ToLowerInvariant();

        // 虚拟机/容器/蓝牙等先排除，避免 Teredo「Tunneling」等被 overlay 关键字误收
        foreach (var key in VmKeywords)
        {
            if (text.Contains(key, StringComparison.OrdinalIgnoreCase))
                return (false, null, null);
        }

        foreach (var (key, provider) in OverlayProviders)
        {
            if (!text.Contains(key, StringComparison.OrdinalIgnoreCase)) continue;
            var kind = provider is "other" ? "vpn" : "overlay";
            return (true, kind, provider);
        }

        if (nic.NetworkInterfaceType is NetworkInterfaceType.Tunnel) return (false, null, null);
        if (nic.NetworkInterfaceType is NetworkInterfaceType.Wireless80211) return (false, "wifi", null);
        return (false, "physical", null);
    }

    private static bool IsUnusable(IPAddress ip)
    {
        if (IPAddress.IsLoopback(ip)) return true;
        var b = ip.GetAddressBytes();
        if (b.Length != 4) return true;
        if (b[0] == 0 || b[0] >= 224) return true;
        if (b[0] == 169 && b[1] == 254) return true;
        // Docker 默认 bridge：信令侧一律不当设备地址
        if (b[0] == 172 && b[1] == 17) return true;
        return false;
    }

    /// <summary>子网掩码 → CIDR 前缀（逐位统计，避免依赖 BitOperations 的平台差异）。</summary>
    internal static int MaskToPrefix(IPAddress? mask)
    {
        if (mask is null) return 0;
        var bytes = mask.GetAddressBytes();
        if (bytes.Length != 4) return 0;
        var bits = 0;
        foreach (var value in bytes)
        {
            for (var i = 7; i >= 0; i--)
            {
                if ((value & (1 << i)) == 0) continue;
                bits++;
            }
        }

        return bits;
    }

    private static string? FormatMac(PhysicalAddress? address)
    {
        var bytes = address?.GetAddressBytes();
        return bytes is not { Length: 6 } ? null : string.Join("-", bytes.Select(b => b.ToString("X2")));
    }

    private static string? Sanitize(string? value, int max)
    {
        var text = (value ?? "").Trim();
        if (text.Length == 0) return null;
        return text.Length > max ? text[..max] : text;
    }
}
