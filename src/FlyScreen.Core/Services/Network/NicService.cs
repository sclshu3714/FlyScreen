using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using FlyScreen.Helpers.Localization;
using FlyScreen.Models;

namespace FlyScreen.Services.Network;

public static class NicService
{
    /// <summary>
    /// GetAllNetworkInterfaces 在 Windows 上很慢；设备管理刷新会连调多次。
    /// 短缓存让同一次 UI 刷新只枚举一次。
    /// </summary>
    private const int NicEnumCacheMs = 1500;
    private static readonly object NicEnumGate = new();
    private static NetworkInterface[]? _rawNicsCache;
    private static long _rawNicsCacheTicks;
    private static IReadOnlyList<NicInfo>? _usableNicsCache;
    private static long _usableNicsCacheTicks;
    private static IReadOnlyList<NicInfo>? _allNicsCache;
    private static long _allNicsCacheTicks;

    private static readonly string[] VirtualKeywords =
    [
        "VirtualBox", "VMware", "Hyper-V", "HyperV", "WSL", "Docker", "vEthernet",
        "Bluetooth", "Teredo", "ISATAP", "NPCAP", "Npcap", "TAP-Windows", "TAP Adapter",
        "WireGuard", "OpenVPN", "Hamachi", "Tailscale", "ZeroTier", "Cisco AnyConnect",
        "Fortinet", "Check Point", "VPN", "Pseudo", "Hosted Network", "Wi-Fi Direct",
        "Microsoft Wi-Fi Direct", "Kernel Debug", "Loopback", "Virtual Adapter",
        // 「Virtual Network Adapter」不含连续的 “Virtual Adapter”，以太网类型虚拟口曾被当成有线本地
        "Virtual Network Adapter", "Virtual Network", "虚拟网络适配器", "虚拟网络",
        // 企业/蒲公英等 VPN：名称不一定含 “VPN” 字样
        "Oray", "OrayBox", "iNode", "SoftEther", "Sangfor", "EasyConnect", "SSLVPN",
        "OpenVPN Connect", "DCO Adapter"
    ];

    /// <summary>可参与发现突发宣告的 overlay 网卡关键字（含 Tunnel 类型）。</summary>
    private static readonly string[] OverlayKeywords =
    [
        "Tailscale", "WireGuard", "ZeroTier", "Hamachi", "OpenVPN", "TUN",
        "TAP-Windows", "TAP Adapter",
        // 蒲公英等虚拟局域网：要参与发现宣告，但仍不算本机物理口
        "Oray", "OrayBox", "Pgyer", "蒲公英"
    ];

    /// <summary>平台注入的优先 IPv4（如 Android WifiManager），在枚举网卡之前采用。</summary>
    public static Func<string?>? PreferredIpv4Hint { get; set; }

    public static bool IsAutomaticPreference(string? nicId, string? ip)
        => string.Equals(nicId, NicInfo.AutomaticId, StringComparison.OrdinalIgnoreCase)
           || string.Equals(ip, "0.0.0.0", StringComparison.OrdinalIgnoreCase);

    public static bool IsAutomatic(NicInfo? nic)
        => nic != null && nic.IsAutomatic;

    /// <summary>「自动」：监听所有网卡（TCP/UDP bind 0.0.0.0），适合 Tailscale/多网卡。</summary>
    public static NicInfo CreateAutomatic()
    {
        var label = Loc.T("Net.NicAuto");
        return new NicInfo
        {
            Id = NicInfo.AutomaticId,
            Name = label,
            Description = label,
            IPv4 = "0.0.0.0",
            SubnetMask = "0.0.0.0",
            IsUp = true
        };
    }

    public static IReadOnlyList<NicInfo> ListIpv4Nics()
        => EnumerateIpv4Nics(usableOnly: false);

    /// <summary>仅保留可通信的物理/无线网卡地址，去掉 APIPA、虚拟网卡等。</summary>
    public static IReadOnlyList<NicInfo> ListUsableIpv4Nics()
        => ListPathIpv4Nics().Where(IsLanIdentityNic).ToList();

    /// <summary>
    /// 本机当前能走局域网路径的单播 IPv4。含被名字误判的口，不含 overlay / 蜂窝 / APIPA。
    /// 设备管理用它认 TCP 实测地址和同网段对端，避免可用口枚举漏掉真实局域网卡后本机显示「—」。
    /// </summary>
    public static IReadOnlyList<NicInfo> ListPathIpv4Nics()
        => EnumerateIpv4Nics(usableOnly: false)
            .Where(n => n.IsUp
                        && !string.IsNullOrWhiteSpace(n.IPv4)
                        && n.IPv4 != "0.0.0.0"
                        && IPAddress.TryParse(n.IPv4, out var addr)
                        && IsUsableUnicast(addr)
                        && !IsCellularAdapter(n)
                        && !IsTailscaleCgNat(n.IPv4)
                        && !IsOverlayNicInfo(n))
            .ToList();

    /// <summary>
    /// 发现宣告用网卡列表：物理口；<paramref name="includeOverlay"/> 时含 Tailscale/WireGuard 等（含 Tunnel）。
    /// 周期宣告与刷新突发均用此列表做逐口发送。
    /// </summary>
    public static IReadOnlyList<NicInfo> ListAnnounceIpv4Nics(bool includeOverlay)
    {
        if (!includeOverlay)
            return ListUsableIpv4Nics();

        var list = new List<NicInfo>();
        foreach (var nic in GetAllNetworkInterfacesCached())
        {
            if (nic.NetworkInterfaceType == NetworkInterfaceType.Loopback)
                continue;
            if (nic.OperationalStatus != OperationalStatus.Up
                && nic.OperationalStatus != OperationalStatus.Unknown)
                continue;

            // Tunnel 仅保留已知 overlay，避免收进无关隧道
            if (nic.NetworkInterfaceType == NetworkInterfaceType.Tunnel
                && !IsOverlayAdapter(nic))
                continue;
            // Oray/企业 VPN 等虚拟口不参与逐口宣告（否则本机地址会被刷成 172.x）。
            // Hyper-V 外部交换机上的 vEthernet 带着本机真实局域网地址，要参与宣告。
            if (IsVirtualAdapter(nic) && !IsOverlayAdapter(nic) && !IsLanIdentityAdapter(nic))
                continue;

            var props = nic.GetIPProperties();
            foreach (var uni in props.UnicastAddresses)
            {
                if (uni.Address.AddressFamily != AddressFamily.InterNetwork)
                    continue;
                if (!IsUsableUnicast(uni.Address))
                    continue;

                list.Add(new NicInfo
                {
                    Id = nic.Id,
                    Name = nic.Name,
                    Description = nic.Description,
                    IPv4 = uni.Address.ToString(),
                    SubnetMask = uni.IPv4Mask?.ToString() ?? "255.255.255.0",
                    IsUp = nic.OperationalStatus == OperationalStatus.Up
                });
            }
        }

        return list
            .GroupBy(n => n.IPv4, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .OrderByDescending(n => n.IsUp)
            .ThenBy(n => NicPreferenceRank(n))
            .ThenBy(n => n.Name)
            .ToList();
    }

    /// <summary>Tailscale / WireGuard / ZeroTier 等 overlay 适配器。</summary>
    public static bool IsOverlayAdapter(NetworkInterface nic)
    {
        var text = nic.Name + " " + nic.Description;
        foreach (var key in OverlayKeywords)
        {
            if (string.Equals(key, "TUN", StringComparison.OrdinalIgnoreCase))
            {
                if (LooksLikeTunAdapter(text))
                    return true;
                continue;
            }

            if (text.Contains(key, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    /// <summary>对端地址是否落在本机某块虚拟局域网（overlay）网卡同网段。</summary>
    public static bool IsOnLocalOverlaySubnet(string? peerIp)
    {
        if (string.IsNullOrWhiteSpace(peerIp) || IsTailscaleCgNat(peerIp))
            return IsTailscaleCgNat(peerIp);
        foreach (var nic in ListAnnounceIpv4Nics(includeOverlay: true))
        {
            if (string.IsNullOrWhiteSpace(nic.IPv4) || string.IsNullOrWhiteSpace(nic.SubnetMask))
                continue;
            if (!IsOverlayNicInfo(nic)) continue;
            if (SameSubnet(nic.IPv4, nic.SubnetMask, peerIp))
                return true;
        }

        return false;
    }

    /// <summary>网卡信息是否属于虚拟局域网 overlay（供地址判定，不参与物理口本地通道）。</summary>
    public static bool IsOverlayNicInfo(NicInfo nic)
    {
        var text = nic.Name + " " + nic.Description;
        foreach (var key in OverlayKeywords)
        {
            if (string.Equals(key, "TUN", StringComparison.OrdinalIgnoreCase))
            {
                if (LooksLikeTunAdapter(text))
                    return true;
                continue;
            }

            if (text.Contains(key, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return IsTailscaleCgNat(nic.IPv4);
    }

    /// <summary>设置页下拉：自动 + 可用物理/无线网卡（不含 Tailscale 等虚拟适配器）。</summary>
    public static IReadOnlyList<NicInfo> ListSelectableIpv4Nics()
    {
        var list = new List<NicInfo> { CreateAutomatic() };
        list.AddRange(ListUsableIpv4Nics());
        return list;
    }

    /// <summary>系统网卡快照（短缓存）。换网后最多延迟 <see cref="NicEnumCacheMs"/>。</summary>
    public static NetworkInterface[] GetAllNetworkInterfacesCached()
    {
        lock (NicEnumGate)
        {
            var now = Environment.TickCount64;
            if (_rawNicsCache != null && now - _rawNicsCacheTicks < NicEnumCacheMs)
                return _rawNicsCache;
            try
            {
                _rawNicsCache = NetworkInterface.GetAllNetworkInterfaces();
            }
            catch
            {
                _rawNicsCache ??= [];
            }

            _rawNicsCacheTicks = now;
            // 原始枚举一变，派生列表一并失效
            _usableNicsCache = null;
            _allNicsCache = null;
            return _rawNicsCache;
        }
    }

    /// <summary>强制下次枚举重新问系统（网卡变更通知后可调）。</summary>
    public static void InvalidateNetworkInterfaceCache()
    {
        lock (NicEnumGate)
        {
            _rawNicsCache = null;
            _usableNicsCache = null;
            _allNicsCache = null;
            _rawNicsCacheTicks = 0;
            _usableNicsCacheTicks = 0;
            _allNicsCacheTicks = 0;
        }
    }

    private static IReadOnlyList<NicInfo> EnumerateIpv4Nics(bool usableOnly)
    {
        lock (NicEnumGate)
        {
            var now = Environment.TickCount64;
            if (usableOnly)
            {
                if (_usableNicsCache != null && now - _usableNicsCacheTicks < NicEnumCacheMs)
                    return _usableNicsCache;
            }
            else if (_allNicsCache != null && now - _allNicsCacheTicks < NicEnumCacheMs)
            {
                return _allNicsCache;
            }
        }

        var list = new List<NicInfo>();
        foreach (var nic in GetAllNetworkInterfacesCached())
        {
            if (nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
                continue;
            if (usableOnly)
            {
                if (nic.OperationalStatus != OperationalStatus.Up)
                    continue;
                // USB 网卡等可能报 Unknown，不能因此漏掉真实局域网口
                if (nic.NetworkInterfaceType is NetworkInterfaceType.Ppp)
                    continue;
                if (IsVirtualAdapter(nic))
                    continue;
            }
            else if (nic.OperationalStatus != OperationalStatus.Up && nic.OperationalStatus != OperationalStatus.Unknown)
            {
                continue;
            }

            var props = nic.GetIPProperties();
            foreach (var uni in props.UnicastAddresses)
            {
                if (uni.Address.AddressFamily != AddressFamily.InterNetwork)
                    continue;
                if (IPAddress.IsLoopback(uni.Address))
                    continue;

                var ip = uni.Address.ToString();
                if (usableOnly && !IsUsableUnicast(uni.Address))
                    continue;

                list.Add(new NicInfo
                {
                    Id = nic.Id,
                    Name = nic.Name,
                    Description = nic.Description,
                    IPv4 = ip,
                    SubnetMask = uni.IPv4Mask?.ToString() ?? "255.255.255.0",
                    IsUp = nic.OperationalStatus == OperationalStatus.Up
                });
            }
        }

        var result = list
            .OrderByDescending(n => n.IsUp)
            .ThenBy(n => NicPreferenceRank(n))
            .ThenBy(n => n.Name)
            .ToList();

        lock (NicEnumGate)
        {
            var now = Environment.TickCount64;
            if (usableOnly)
            {
                _usableNicsCache = result;
                _usableNicsCacheTicks = now;
            }
            else
            {
                _allNicsCache = result;
                _allNicsCacheTicks = now;
            }
        }

        return result;
    }

    /// <summary>越小越优先：有线/Wi‑Fi &gt; 其它 &gt; 蜂窝。</summary>
    private static int NicPreferenceRank(NicInfo n)
    {
        if (IsCellularAdapter(n)) return 2;
        if (PreferWifiOrEthernet(n)) return 0;
        return 1;
    }

    private static bool PreferWifiOrEthernet(NicInfo n)
    {
        var text = n.Name + " " + n.Description;
        return text.Contains("以太网", StringComparison.OrdinalIgnoreCase)
               || text.Contains("Ethernet", StringComparison.OrdinalIgnoreCase)
               || text.Contains("eth", StringComparison.OrdinalIgnoreCase)
               || text.Contains("Wi-Fi", StringComparison.OrdinalIgnoreCase)
               || text.Contains("WiFi", StringComparison.OrdinalIgnoreCase)
               || text.Contains("WLAN", StringComparison.OrdinalIgnoreCase)
               || text.Contains("wlan", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsCellularAdapter(NicInfo n)
    {
        var text = n.Name + " " + n.Description;
        return text.Contains("rmnet", StringComparison.OrdinalIgnoreCase)
               || text.Contains("ccmni", StringComparison.OrdinalIgnoreCase)
               || text.Contains("wwan", StringComparison.OrdinalIgnoreCase)
               || text.Contains("mobile", StringComparison.OrdinalIgnoreCase)
               || text.Contains("cellular", StringComparison.OrdinalIgnoreCase)
               || text.Contains("蜂窝", StringComparison.OrdinalIgnoreCase)
               || text.Contains("手机网络", StringComparison.OrdinalIgnoreCase);
    }
    private static bool IsVirtualAdapter(NetworkInterface nic)
    {
        if (LooksLikeVirtualAdapter(nic.Name, nic.Description))
            return true;
        return nic.NetworkInterfaceType == NetworkInterfaceType.Ppp;
    }

    /// <summary>
    /// 名称/描述像虚拟口。以太网类型的「Virtual Network Adapter」以前漏判，
    /// 会被当成有线本地，同网 10.10.x 对端就会被标成远程。
    /// </summary>
    internal static bool LooksLikeVirtualAdapter(string? name, string? description)
    {
        var text = (name ?? "") + " " + (description ?? "");
        foreach (var key in VirtualKeywords)
        {
            if (text.Contains(key, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return text.Contains("Virtual", StringComparison.OrdinalIgnoreCase)
               || text.Contains("虚拟网络", StringComparison.OrdinalIgnoreCase)
               || text.Contains("虚拟网卡", StringComparison.OrdinalIgnoreCase)
               || LooksLikeTunAdapter(text);
    }

    /// <summary>TUN 只按独立词匹配，避免误伤普通网卡描述。</summary>
    private static bool LooksLikeTunAdapter(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        return text.Contains("TUN Adapter", StringComparison.OrdinalIgnoreCase)
               || text.Contains("TUN/TAP", StringComparison.OrdinalIgnoreCase)
               || text.StartsWith("TUN", StringComparison.OrdinalIgnoreCase)
               || text.Contains(" TUN", StringComparison.OrdinalIgnoreCase)
               || text.Contains("(TUN", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>把 IPv4 映射的 IPv6 还原成 IPv4；其它地址原样返回。</summary>
    public static string NormalizeIpv4(string? ip)
    {
        ip = (ip ?? "").Trim();
        if (ip.Length == 0) return "";
        if (!IPAddress.TryParse(ip, out var addr)) return ip;
        if (addr.IsIPv4MappedToIPv6) addr = addr.MapToIPv4();
        return addr.ToString();
    }

    /// <summary>该 IPv4 是否落在本机某块 overlay 口上。</summary>
    public static bool IsOverlayLocalIpv4(string? ip)
    {
        ip = NormalizeIpv4(ip);
        if (ip.Length == 0) return false;
        if (IsTailscaleCgNat(ip)) return true;
        var nic = FindByIpv4(ip);
        if (nic != null && IsOverlayNicInfo(nic))
            return true;

        // Tunnel 口不进 ListIpv4Nics，仍要认出蒲公英 / Tailscale 本机地址
        foreach (var raw in GetAllNetworkInterfacesCached())
        {
            if (!IsOverlayAdapter(raw)) continue;
            try
            {
                foreach (var uni in raw.GetIPProperties().UnicastAddresses)
                {
                    if (uni.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                    if (string.Equals(NormalizeIpv4(uni.Address.ToString()), ip, StringComparison.OrdinalIgnoreCase))
                        return true;
                }
            }
            catch
            {
                // 部分平台读不到 overlay 单播地址
            }
        }

        return false;
    }

    /// <summary>
    /// TCP / 发现实际用到的本机单播 IPv4。overlay 口不算局域网通路。
    /// </summary>
    public static bool IsLanPathLocalIpv4(string? ip)
    {
        ip = NormalizeIpv4(ip);
        if (ip.Length == 0 || ip == "0.0.0.0" || IsApipa(ip) || IsTailscaleCgNat(ip))
            return false;
        foreach (var nic in ListPathIpv4Nics())
        {
            if (string.Equals(nic.IPv4, ip, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    /// <summary>对端是否与该本机 IPv4 所在口同网段。</summary>
    public static bool IsOnLocalNicSubnet(string? localIp, string? peerIp)
    {
        localIp = NormalizeIpv4(localIp);
        peerIp = NormalizeIpv4(peerIp);
        if (localIp.Length == 0 || peerIp.Length == 0) return false;
        foreach (var nic in ListPathIpv4Nics())
        {
            if (!string.Equals(nic.IPv4, localIp, StringComparison.OrdinalIgnoreCase))
                continue;
            if (string.IsNullOrWhiteSpace(nic.SubnetMask)) return false;
            return SameSubnet(nic.IPv4, nic.SubnetMask, peerIp);
        }

        return false;
    }

    private static bool IsUsableUnicast(IPAddress address)
    {
        if (IPAddress.IsLoopback(address)) return false;
        var bytes = address.GetAddressBytes();
        if (bytes.Length != 4) return false;
        if (bytes[0] == 0) return false;           // 0.0.0.0/8
        if (bytes[0] == 169 && bytes[1] == 254) return false; // APIPA
        if (bytes[0] == 224) return false;         // multicast
        if (bytes[0] >= 240) return false;         // reserved / broadcast-ish
        return true;
    }

    private static bool IsApipa(string ip)
    {
        if (!IPAddress.TryParse(ip, out var addr)) return false;
        var b = addr.GetAddressBytes();
        return b.Length == 4 && b[0] == 169 && b[1] == 254;
    }

    public static NicInfo? ResolvePreferred(string? nicId, string? ip)
    {
        // 显式选择「自动」时绑定所有网卡；空配置仍回退物理网卡（兼容旧设置）
        if (IsAutomaticPreference(nicId, ip))
            return CreateAutomatic();

        var all = ListUsableIpv4Nics();
        if (all.Count == 0) all = ListIpv4Nics();

        string? hint = null;
        try { hint = PreferredIpv4Hint?.Invoke(); } catch { /* ignore */ }
        if (!string.IsNullOrWhiteSpace(hint)
            && IPAddress.TryParse(hint, out var hintAddr)
            && IsUsableUnicast(hintAddr))
        {
            var byHint = all.FirstOrDefault(n => n.IPv4 == hint);
            if (byHint != null) return byHint;
            // 枚举不到时仍用 Wi‑Fi IP 宣告（Android 常见）
            return new NicInfo
            {
                Id = "platform-wifi",
                Name = "Wi-Fi",
                Description = "Platform Wi-Fi",
                IPv4 = hint!,
                SubnetMask = "255.255.255.0",
                IsUp = true
            };
        }

        if (!string.IsNullOrWhiteSpace(ip))
        {
            var byIp = all.FirstOrDefault(n => n.IPv4 == ip);
            if (byIp != null) return byIp;
        }

        if (!string.IsNullOrWhiteSpace(nicId))
        {
            var byId = all.FirstOrDefault(n => n.Id == nicId);
            if (byId != null) return byId;
        }

        return PickBestUsableNic(all);
    }

    /// <summary>选一块适合局域网宣告/发现的物理网卡（以太网/Wi‑Fi 优先，排除虚拟与蜂窝）。</summary>
    public static NicInfo? PickBestUsableNic(IReadOnlyList<NicInfo>? all = null)
    {
        all ??= ListUsableIpv4Nics();
        if (all.Count == 0) all = ListIpv4Nics();
        return all.FirstOrDefault(n => PreferWifiOrEthernet(n) && !IsCellularAdapter(n))
               ?? all.FirstOrDefault(n => !IsCellularAdapter(n)
                   && !n.Description.Contains("Virtual", StringComparison.OrdinalIgnoreCase)
                   && !n.Description.Contains("VMware", StringComparison.OrdinalIgnoreCase)
                   && !n.Description.Contains("Hyper-V", StringComparison.OrdinalIgnoreCase)
                   && !n.Description.Contains("WSL", StringComparison.OrdinalIgnoreCase)
                   && !n.Name.Contains("vEthernet", StringComparison.OrdinalIgnoreCase))
               ?? all.FirstOrDefault();
    }

    /// <summary>
    /// 宣告用网卡：物理以太网 / Wi‑Fi，以及带默认网关的 Hyper-V 外部桥；排除 WSL、各类 VPN 与 CG‑NAT。
    /// 多网卡、虚拟网卡是常态，宣告地址绝不能落到隔离虚拟口上，否则对端永远连不回来。
    /// </summary>
    public static NicInfo? PickAnnounceNic(IReadOnlyList<NicInfo>? all = null)
    {
        all ??= ListUsableIpv4Nics();
        if (all.Count == 0) all = ListIpv4Nics();

        var physical = all
            .Where(n => IsLanIdentityNic(n) && !IsCellularAdapter(n) && !IsTailscaleCgNat(n.IPv4))
            .ToList();

        return physical.FirstOrDefault(PreferWifiOrEthernet)
               ?? physical.FirstOrDefault()
               ?? PickBestUsableNic(all);
    }

    /// <summary>按名称/描述判定是否为虚拟网卡（与 <see cref="IsVirtualAdapter"/> 同口径，供 <see cref="NicInfo"/> 使用）。</summary>
    public static bool IsVirtualNicInfo(NicInfo nic)
        => LooksLikeVirtualAdapter(nic.Name, nic.Description);

    /// <summary>
    /// Hyper-V 外部交换机把真实局域网桥到 vEthernet。名字含虚拟，但地址就是本机上网口。
    /// </summary>
    internal static bool IsBridgedLanVirtualAdapter(string? name, string? description)
    {
        var text = (name ?? "") + " " + (description ?? "");
        return text.Contains("Hyper-V", StringComparison.OrdinalIgnoreCase)
               || text.Contains("HyperV", StringComparison.OrdinalIgnoreCase)
               || text.Contains("vEthernet", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>本机局域网身份口：普通物理/无线，或带默认网关的 Hyper-V 桥接 vEthernet。</summary>
    public static bool IsLanIdentityNic(NicInfo nic)
    {
        if (string.IsNullOrWhiteSpace(nic.IPv4) || nic.IPv4 == "0.0.0.0" || IsApipa(nic.IPv4))
            return false;
        if (IsCellularAdapter(nic) || IsTailscaleCgNat(nic.IPv4) || IsOverlayNicInfo(nic))
            return false;
        if (!IsVirtualNicInfo(nic))
            return true;
        return IsBridgedLanVirtualAdapter(nic.Name, nic.Description) && NicHasDefaultIpv4Gateway(nic);
    }

    private static bool IsLanIdentityAdapter(NetworkInterface nic)
    {
        if (IsOverlayAdapter(nic) || nic.NetworkInterfaceType is NetworkInterfaceType.Tunnel or NetworkInterfaceType.Ppp)
            return false;
        if (!IsVirtualAdapter(nic))
            return nic.OperationalStatus is OperationalStatus.Up or OperationalStatus.Unknown;
        return IsBridgedLanVirtualAdapter(nic.Name, nic.Description) && AdapterHasDefaultIpv4Gateway(nic);
    }

    private static bool NicHasDefaultIpv4Gateway(NicInfo nic)
    {
        if (string.IsNullOrWhiteSpace(nic.Id)) return false;
        foreach (var raw in GetAllNetworkInterfacesCached())
        {
            if (!string.Equals(raw.Id, nic.Id, StringComparison.OrdinalIgnoreCase))
                continue;
            return AdapterHasDefaultIpv4Gateway(raw);
        }

        return false;
    }

    private static bool AdapterHasDefaultIpv4Gateway(NetworkInterface nic)
    {
        try
        {
            foreach (var gw in nic.GetIPProperties().GatewayAddresses)
            {
                if (gw.Address.AddressFamily != AddressFamily.InterNetwork)
                    continue;
                if (IPAddress.IsLoopback(gw.Address) || gw.Address.Equals(IPAddress.Any))
                    continue;
                var bytes = gw.Address.GetAddressBytes();
                if (bytes.Length == 4 && bytes[0] == 0)
                    continue;
                return true;
            }
        }
        catch
        {
            // 部分平台读不到网关
        }

        return false;
    }

    public static NicInfo? FindByIpv4(string? ip)    {
        ip = NormalizeIpv4(ip);
        if (ip.Length == 0 || ip == "0.0.0.0") return null;
        return ListUsableIpv4Nics().FirstOrDefault(n =>
                   string.Equals(n.IPv4, ip, StringComparison.OrdinalIgnoreCase))
               ?? ListPathIpv4Nics().FirstOrDefault(n =>
                   string.Equals(n.IPv4, ip, StringComparison.OrdinalIgnoreCase))
               ?? ListIpv4Nics().FirstOrDefault(n =>
                   string.Equals(n.IPv4, ip, StringComparison.OrdinalIgnoreCase));
    }

    public static bool SameSubnet(string ipA, string maskA, string ipB)
    {
        try
        {
            var a = IPAddress.Parse(ipA).GetAddressBytes();
            var m = IPAddress.Parse(maskA).GetAddressBytes();
            var b = IPAddress.Parse(ipB).GetAddressBytes();
            for (var i = 0; i < 4; i++)
            {
                if ((a[i] & m[i]) != (b[i] & m[i]))
                    return false;
            }

            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Tailscale/CGNAT 100.64.0.0/10。</summary>
    public static bool IsTailscaleCgNat(string? ip)
    {
        if (!IPAddress.TryParse(ip, out var addr) || addr.AddressFamily != AddressFamily.InterNetwork)
            return false;
        var b = addr.GetAddressBytes();
        return b[0] == 100 && b[1] >= 64 && b[1] <= 127;
    }

    /// <summary>
    /// 对端地址是否落在本机某块物理/无线网卡同网段（用于设备管理「本地 vs 远程」）。
    /// Tailscale CGNAT 一律视为跨网。网段数字重合只是必要条件，不能单独证明同局域网。
    /// </summary>
    public static bool IsOnLocalPhysicalSubnet(string? peerIp)
    {
        peerIp = NormalizeIpv4(peerIp);
        if (string.IsNullOrWhiteSpace(peerIp)
            || !IPAddress.TryParse(peerIp, out var addr)
            || !IsUsableUnicast(addr))
            return false;
        if (IsTailscaleCgNat(peerIp))
            return false;

        foreach (var nic in ListPathIpv4Nics())
        {
            if (string.IsNullOrWhiteSpace(nic.IPv4) || nic.IPv4 == "0.0.0.0")
                continue;
            if (!IsLanIdentityNic(nic) || MediumOfPathNic(nic) == LocalMedium.None)
                continue;
            if (SameSubnet(nic.IPv4, nic.SubnetMask, peerIp))
                return true;
        }

        return false;
    }

    /// <summary>本机该 IPv4 是否属于物理/无线口（非 VPN / 虚拟网卡）。</summary>
    public static bool IsPhysicalLocalIpv4(string? ip)
    {
        ip = NormalizeIpv4(ip);
        if (ip.Length == 0 || ip == "0.0.0.0") return false;
        foreach (var nic in ListPathIpv4Nics())
        {
            if (!string.Equals(nic.IPv4, ip, StringComparison.OrdinalIgnoreCase))
                continue;
            if (!IsLanIdentityNic(nic) || MediumOfPathNic(nic) == LocalMedium.None)
                return false;
            return true;
        }

        return false;
    }

    /// <summary>本机物理接入介质。有线与无线可能同网，也可能分属不同局域网。</summary>
    public enum LocalMedium : byte
    {
        None = 0,
        Wired = 1,
        Wireless = 2
    }

    /// <summary>UDP 收包落点：有线口 / 无线口 / 虚拟或 overlay 口 / 未知。</summary>
    public enum PacketArrivalKind : byte
    {
        Unknown = 0,
        Wired = 1,
        Wireless = 2,
        OverlayOrVirtual = 3
    }

    public static bool IsLocalArrival(PacketArrivalKind arrival)
        => arrival is PacketArrivalKind.Wired or PacketArrivalKind.Wireless;

    public static int ToLocalChannel(LocalMedium medium) => medium switch
    {
        LocalMedium.Wired => Models.DeviceChannelKind.WiredLocal,
        LocalMedium.Wireless => Models.DeviceChannelKind.WirelessLocal,
        _ => 0
    };

    public static int ToLocalChannel(PacketArrivalKind arrival) => arrival switch
    {
        PacketArrivalKind.Wired => Models.DeviceChannelKind.WiredLocal,
        PacketArrivalKind.Wireless => Models.DeviceChannelKind.WirelessLocal,
        _ => 0
    };

    /// <summary>单测可注入：有线与无线是否分属不同局域网。null 时读本机网卡。</summary>
    internal static bool? LocalMediaNeedSplitLabelsForTests { get; set; }

    /// <summary>
    /// 本机同时接着有线与无线，且两口不在同一局域网时，类型才区分「有线本地 / 无线本地」。
    /// 只接一口，或两口同网，一律显示「本地」。
    /// </summary>
    public static bool LocalMediaNeedSplitLabels()
    {
        if (LocalMediaNeedSplitLabelsForTests is bool forced)
            return forced;

        var wired = new List<NicInfo>();
        var wireless = new List<NicInfo>();
        foreach (var nic in ListUsableIpv4Nics())
        {
            var medium = MediumOfNic(nic);
            if (medium == LocalMedium.Wired) wired.Add(nic);
            else if (medium == LocalMedium.Wireless) wireless.Add(nic);
        }

        if (wired.Count == 0 || wireless.Count == 0)
            return false;

        foreach (var w in wired)
        {
            if (string.IsNullOrWhiteSpace(w.IPv4) || string.IsNullOrWhiteSpace(w.SubnetMask))
                continue;
            foreach (var f in wireless)
            {
                if (string.IsNullOrWhiteSpace(f.IPv4) || string.IsNullOrWhiteSpace(f.SubnetMask))
                    continue;
                if (SameSubnet(w.IPv4, w.SubnetMask, f.IPv4) || SameSubnet(f.IPv4, f.SubnetMask, w.IPv4))
                    return false;
            }
        }

        return true;
    }

    /// <summary>单测可注入本机有线 / 无线 IPv4。null 时读本机网卡。</summary>
    internal static (string? Wired, string? Wireless)? LocalMediumAddressesForTests { get; set; }

    /// <summary>
    /// 本机当前有线、无线 IPv4，供设备管理本机行地址列展示。
    /// 没有该介质或地址不可用时对应项为空串。
    /// </summary>
    public static (string Wired, string Wireless) LocalMediumIpv4s()
    {
        if (LocalMediumAddressesForTests is { } forced)
            return ((forced.Wired ?? "").Trim(), (forced.Wireless ?? "").Trim());

        return (PickLocalMediumIpv4(LocalMedium.Wired), PickLocalMediumIpv4(LocalMedium.Wireless));
    }

    /// <summary>在可用网卡里挑一块指定介质的 IPv4；同介质多块时优先以太网 / Wi‑Fi 名称。</summary>
    private static string PickLocalMediumIpv4(LocalMedium medium)
    {
        NicInfo? best = null;
        foreach (var nic in ListPathIpv4Nics())
        {
            if (!IsLanIdentityNic(nic) || MediumOfPathNic(nic) != medium) continue;
            var ip = (nic.IPv4 ?? "").Trim();
            if (ip.Length == 0 || ip == "0.0.0.0" || IsApipa(ip)) continue;
            if (best == null || (!PreferWifiOrEthernet(best) && PreferWifiOrEthernet(nic)))
                best = nic;
        }

        if (best != null)
            return (best.IPv4 ?? "").Trim();

        foreach (var nic in ListUsableIpv4Nics())
        {
            if (!IsLanIdentityNic(nic) || MediumOfNic(nic) != medium) continue;
            var ip = (nic.IPv4 ?? "").Trim();
            if (ip.Length == 0 || ip == "0.0.0.0" || IsApipa(ip)) continue;
            if (best == null || (!PreferWifiOrEthernet(best) && PreferWifiOrEthernet(nic)))
                best = nic;
        }

        return (best?.IPv4 ?? "").Trim();
    }

    /// <summary>本机当前已连接的有线 / 无线通道，供本机行展示。</summary>
    public static int[] LocalChannelsOfThisMachine()
    {
        var set = new SortedSet<int>();
        foreach (var nic in ListPathIpv4Nics())
        {
            if (!IsLanIdentityNic(nic)) continue;
            var medium = MediumOfPathNic(nic);
            var channel = ToLocalChannel(medium);
            if (channel > 0) set.Add(channel);
        }

        return set.Count == 0 ? [Models.DeviceChannelKind.WiredLocal] : [.. set];
    }

    public static LocalMedium MediumOfLocalIp(string? ip)
    {
        ip = NormalizeIpv4(ip);
        if (ip.Length == 0) return LocalMedium.None;
        foreach (var nic in ListPathIpv4Nics())
        {
            if (!string.Equals(nic.IPv4, ip, StringComparison.OrdinalIgnoreCase))
                continue;
            if (!IsLanIdentityNic(nic))
                return LocalMedium.None;
            return MediumOfPathNic(nic);
        }

        return LocalMedium.None;
    }

    /// <summary>对端是否落在指定介质（有线或无线）的本机网段。</summary>
    public static bool IsOnLocalMediumSubnet(string? peerIp, LocalMedium medium)
    {
        if (medium == LocalMedium.None || string.IsNullOrWhiteSpace(peerIp) || IsTailscaleCgNat(peerIp))
            return false;
        peerIp = NormalizeIpv4(peerIp);
        foreach (var nic in ListPathIpv4Nics())
        {
            if (string.IsNullOrWhiteSpace(nic.IPv4) || string.IsNullOrWhiteSpace(nic.SubnetMask))
                continue;
            if (!IsLanIdentityNic(nic) || MediumOfPathNic(nic) != medium) continue;
            if (SameSubnet(nic.IPv4, nic.SubnetMask, peerIp))
                return true;
        }

        return false;
    }

    /// <summary>对端地址落在哪一块本机物理网段。有线、无线同时命中时不猜，返回 None。</summary>
    public static LocalMedium MediumOfPeerOnLocalSubnet(string? peerIp)
    {
        if (string.IsNullOrWhiteSpace(peerIp) || IsTailscaleCgNat(peerIp))
            return LocalMedium.None;

        LocalMedium hit = LocalMedium.None;
        peerIp = NormalizeIpv4(peerIp);
        foreach (var nic in ListPathIpv4Nics())
        {
            if (string.IsNullOrWhiteSpace(nic.IPv4) || string.IsNullOrWhiteSpace(nic.SubnetMask))
                continue;
            if (!IsLanIdentityNic(nic)) continue;
            if (!SameSubnet(nic.IPv4, nic.SubnetMask, peerIp))
                continue;
            var medium = MediumOfPathNic(nic);
            if (medium == LocalMedium.None) continue;
            if (hit == LocalMedium.None) hit = medium;
            else if (hit != medium) return LocalMedium.None;
        }

        return hit;
    }

    public static LocalMedium MediumOfNic(NicInfo nic)
    {
        if (!IsLanIdentityNic(nic))
            return LocalMedium.None;
        var text = nic.Name + " " + nic.Description;
        if (text.Contains("Wi-Fi", StringComparison.OrdinalIgnoreCase)
            || text.Contains("WiFi", StringComparison.OrdinalIgnoreCase)
            || text.Contains("WLAN", StringComparison.OrdinalIgnoreCase)
            || text.Contains("Wireless", StringComparison.OrdinalIgnoreCase)
            || text.Contains("无线", StringComparison.OrdinalIgnoreCase)
            || text.Contains("wlan", StringComparison.OrdinalIgnoreCase))
            return LocalMedium.Wireless;
        return LocalMedium.Wired;
    }

    /// <summary>通路口介质：overlay 除外；名字像虚拟但拿着局域网地址时仍按有线/无线认。</summary>
    public static LocalMedium MediumOfPathNic(NicInfo nic)
    {
        if (IsCellularAdapter(nic) || IsTailscaleCgNat(nic.IPv4) || IsOverlayNicInfo(nic))
            return LocalMedium.None;
        var text = nic.Name + " " + nic.Description;
        if (text.Contains("Wi-Fi", StringComparison.OrdinalIgnoreCase)
            || text.Contains("WiFi", StringComparison.OrdinalIgnoreCase)
            || text.Contains("WLAN", StringComparison.OrdinalIgnoreCase)
            || text.Contains("Wireless", StringComparison.OrdinalIgnoreCase)
            || text.Contains("无线", StringComparison.OrdinalIgnoreCase)
            || text.Contains("wlan", StringComparison.OrdinalIgnoreCase))
            return LocalMedium.Wireless;
        return LocalMedium.Wired;
    }

    public static LocalMedium MediumOfAdapter(NetworkInterface nic)
    {
        if (IsOverlayAdapter(nic)
            || nic.NetworkInterfaceType is NetworkInterfaceType.Tunnel or NetworkInterfaceType.Ppp)
            return LocalMedium.None;
        if (IsVirtualAdapter(nic) && !IsLanIdentityAdapter(nic))
            return LocalMedium.None;
        if (nic.NetworkInterfaceType == NetworkInterfaceType.Wireless80211)
            return LocalMedium.Wireless;
        var text = nic.Name + " " + nic.Description;
        if (text.Contains("Wi-Fi", StringComparison.OrdinalIgnoreCase)
            || text.Contains("WiFi", StringComparison.OrdinalIgnoreCase)
            || text.Contains("WLAN", StringComparison.OrdinalIgnoreCase)
            || text.Contains("Wireless", StringComparison.OrdinalIgnoreCase)
            || text.Contains("无线", StringComparison.OrdinalIgnoreCase)
            || text.Contains("wlan", StringComparison.OrdinalIgnoreCase))
            return LocalMedium.Wireless;
        if (nic.NetworkInterfaceType is NetworkInterfaceType.Ethernet
            or NetworkInterfaceType.GigabitEthernet
            or NetworkInterfaceType.FastEthernetT
            or NetworkInterfaceType.FastEthernetFx)
            return LocalMedium.Wired;
        return LocalMedium.Wired;
    }

    /// <summary>根据 PKTINFO 的接口索引或目的地址判断收包网卡类型。</summary>
    public static PacketArrivalKind ClassifyPacketArrival(int interfaceIndex, string? destinationIp)
    {
        if (interfaceIndex > 0)
        {
            var nic = FindNicByIndex(interfaceIndex);
            if (nic != null)
            {
                var medium = MediumOfAdapter(nic);
                if (medium == LocalMedium.Wired) return PacketArrivalKind.Wired;
                if (medium == LocalMedium.Wireless) return PacketArrivalKind.Wireless;
                return PacketArrivalKind.OverlayOrVirtual;
            }
        }

        var dest = (destinationIp ?? "").Trim();
        if (dest.Length == 0 || dest == "0.0.0.0" || dest == "255.255.255.255")
            return PacketArrivalKind.Unknown;

        var localMedium = MediumOfLocalIp(dest);
        if (localMedium == LocalMedium.Wired) return PacketArrivalKind.Wired;
        if (localMedium == LocalMedium.Wireless) return PacketArrivalKind.Wireless;

        var any = FindByIpv4(dest);
        if (any != null)
            return PacketArrivalKind.OverlayOrVirtual;

        // 子网广播：目的地址落在某物理口网段
        var subnetMedium = MediumOfPeerOnLocalSubnet(dest);
        if (subnetMedium == LocalMedium.Wired) return PacketArrivalKind.Wired;
        if (subnetMedium == LocalMedium.Wireless) return PacketArrivalKind.Wireless;

        return PacketArrivalKind.Unknown;
    }

    /// <summary>
    /// 把收包 PKTINFO 映射成本机该网卡的单播 IPv4。
    /// 广播包的目的地址往往是 10.10.1.255 / 255.255.255.255，不能当成本机 IP。
    /// </summary>
    public static bool TryResolveArrivalLocalIpv4(
        int interfaceIndex,
        string? destinationIp,
        out string localIpv4,
        out PacketArrivalKind arrival)
    {
        localIpv4 = "";
        arrival = PacketArrivalKind.Unknown;

        if (interfaceIndex > 0)
        {
            var nic = FindNicByIndex(interfaceIndex);
            if (nic != null)
            {
                arrival = ArrivalOfAdapter(nic);
                localIpv4 = PickNicUnicastIpv4(nic, destinationIp);
                return localIpv4.Length > 0;
            }
        }

        var dest = (destinationIp ?? "").Trim();
        if (dest.Length == 0 || dest == "0.0.0.0" || dest == "255.255.255.255")
            return false;

        var info = FindByIpv4(dest);
        if (info != null
            && IPAddress.TryParse(dest, out var destAddr)
            && IsUsableUnicast(destAddr))
        {
            localIpv4 = dest;
            var medium = MediumOfNic(info);
            arrival = medium == LocalMedium.Wireless
                ? PacketArrivalKind.Wireless
                : medium == LocalMedium.Wired
                    ? PacketArrivalKind.Wired
                    : PacketArrivalKind.OverlayOrVirtual;
            return true;
        }

        // 目的是某物理口的子网广播：用该口单播地址，不用广播地址本身
        foreach (var nic in ListUsableIpv4Nics())
        {
            if (string.IsNullOrWhiteSpace(nic.IPv4) || string.IsNullOrWhiteSpace(nic.SubnetMask))
                continue;
            if (!IsSubnetBroadcast(nic.IPv4, nic.SubnetMask, dest))
                continue;
            var medium = MediumOfNic(nic);
            if (medium == LocalMedium.None) continue;
            localIpv4 = nic.IPv4.Trim();
            arrival = medium == LocalMedium.Wireless
                ? PacketArrivalKind.Wireless
                : PacketArrivalKind.Wired;
            return localIpv4.Length > 0;
        }

        return false;
    }

    private static PacketArrivalKind ArrivalOfAdapter(NetworkInterface nic)
    {
        var medium = MediumOfAdapter(nic);
        if (medium == LocalMedium.Wired) return PacketArrivalKind.Wired;
        if (medium == LocalMedium.Wireless) return PacketArrivalKind.Wireless;
        return PacketArrivalKind.OverlayOrVirtual;
    }

    private static string PickNicUnicastIpv4(NetworkInterface nic, string? preferred)
    {
        var want = (preferred ?? "").Trim();
        var first = "";
        try
        {
            foreach (var uni in nic.GetIPProperties().UnicastAddresses)
            {
                if (uni.Address.AddressFamily != AddressFamily.InterNetwork)
                    continue;
                if (!IsUsableUnicast(uni.Address))
                    continue;
                var ip = uni.Address.ToString();
                if (first.Length == 0) first = ip;
                if (want.Length > 0 && string.Equals(ip, want, StringComparison.OrdinalIgnoreCase))
                    return ip;
            }
        }
        catch
        {
            // 部分平台读不到单播地址
        }

        return first;
    }

    private static bool IsSubnetBroadcast(string localIp, string mask, string dest)
    {
        try
        {
            var ip = IPAddress.Parse(localIp).GetAddressBytes();
            var m = IPAddress.Parse(mask).GetAddressBytes();
            var d = IPAddress.Parse(dest).GetAddressBytes();
            if (ip.Length != 4 || m.Length != 4 || d.Length != 4) return false;
            for (var i = 0; i < 4; i++)
            {
                var bcast = (byte)(ip[i] | ~m[i]);
                if (d[i] != bcast) return false;
            }

            return true;
        }
        catch
        {
            return false;
        }
    }

    private static NetworkInterface? FindNicByIndex(int index)
    {
        foreach (var nic in GetAllNetworkInterfacesCached())
        {
            try
            {
                var v4 = nic.GetIPProperties().GetIPv4Properties();
                if (v4 != null && v4.Index == index)
                    return nic;
            }
            catch
            {
                // 部分平台不提供 IPv4 索引
            }
        }

        return null;
    }

    /// <summary>
    /// 本机访问目标地址时，操作系统会选用的那块网卡的 IPv4。
    /// 信令注册 / 代注册用它作为「这次请求走的网卡」。
    /// </summary>
    public static string? TryGetLocalIpv4UsedToReach(string? hostOrIp, int port = 9)
    {
        var host = (hostOrIp ?? "").Trim();
        if (host.Length == 0) return null;
        try
        {
            IPAddress? dest = null;
            if (IPAddress.TryParse(host, out var parsed))
            {
                dest = parsed;
            }
            else
            {
                var addrs = Dns.GetHostAddresses(host);
                dest = addrs.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork)
                       ?? addrs.FirstOrDefault();
            }

            if (dest is null) return null;
            if (dest.IsIPv4MappedToIPv6) dest = dest.MapToIPv4();
            if (dest.AddressFamily is not (AddressFamily.InterNetwork or AddressFamily.InterNetworkV6))
                return null;

            using var udp = new Socket(dest.AddressFamily, SocketType.Dgram, ProtocolType.Udp);
            udp.Connect(dest, port is > 0 and <= 65535 ? port : 9);
            if (udp.LocalEndPoint is not IPEndPoint ep) return null;
            var addr = ep.Address;
            if (addr.IsIPv4MappedToIPv6) addr = addr.MapToIPv4();
            if (addr.AddressFamily != AddressFamily.InterNetwork) return null;
            if (IPAddress.IsLoopback(addr) || IPAddress.Any.Equals(addr)) return null;
            if (!IsUsableUnicast(addr)) return null;
            return addr.ToString();
        }
        catch
        {
            return null;
        }
    }

    public static async Task<string?> ResolveHostAsync(string hostOrIp, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(hostOrIp))
            return null;
        if (IPAddress.TryParse(hostOrIp, out _))
            return hostOrIp;

        // Windows 计算机名（无点）通常不在 DNS 里，免去 GetAddrInfo「不知道这样的主机」
        if (!hostOrIp.Contains('.', StringComparison.Ordinal))
            return null;

        try
        {
            var addrs = await Dns.GetHostAddressesAsync(hostOrIp, ct).ConfigureAwait(false);
            var v4 = addrs.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork);
            return v4?.ToString();
        }
        catch (SocketException)
        {
            return null;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return null;
        }
    }
}
