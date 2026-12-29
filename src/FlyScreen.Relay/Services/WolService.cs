using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using Microsoft.Extensions.Logging;

namespace FlyScreen.Relay.Services;

/// <summary>
/// 中继侧 WOL：服务端在本机所在二层广播域代客户端发魔术包。
/// 跨网段客户端只能走这条——它自己的广播到不了目标机所在网段。
/// 贝锐/蒲公英等虚拟局域网是三层转发，广播过不去；必须绑到物理/无线口再发。
/// 注意部署：容器需 host 网络（否则广播只到 Docker 网桥），且中继机要与目标机同网段。
/// </summary>
public static class WolService
{
    public const int PacketLength = 102;
    public static readonly int[] DefaultPorts = [9, 7];

    /// <summary>解析 MAC 文本（- : . 或 12 位纯十六进制），归一为 AA-BB-CC-DD-EE-FF。</summary>
    public static string? NormalizeMac(string? text)
    {
        var raw = (text ?? "").Trim();
        if (raw.Length == 0) return null;

        Span<byte> buffer = stackalloc byte[6];
        var count = 0;
        var high = -1;
        foreach (var ch in raw)
        {
            if (ch is '-' or ':' or '.' or ' ')
            {
                if (high >= 0) return null;
                continue;
            }

            var nibble = HexValue(ch);
            if (nibble < 0) return null;
            if (high < 0)
            {
                high = nibble;
                continue;
            }

            if (count >= 6) return null;
            buffer[count++] = (byte)((high << 4) | nibble);
            high = -1;
        }

        if (high >= 0 || count != 6) return null;
        if (buffer.IndexOfAnyExcept((byte)0) < 0) return null;
        if ((buffer[0] & 0x01) != 0) return null;

        var parts = new string[6];
        for (var i = 0; i < 6; i++) parts[i] = buffer[i].ToString("X2");
        return string.Join("-", parts);
    }

    public static byte[] BuildPacket(string mac)
    {
        var normalized = NormalizeMac(mac) ?? throw new ArgumentException("MAC 不合法", nameof(mac));
        var bytes = normalized.Split('-').Select(h => Convert.ToByte(h, 16)).ToArray();
        var packet = new byte[PacketLength];
        packet.AsSpan(0, 6).Fill(0xFF);
        for (var i = 0; i < 16; i++)
            bytes.CopyTo(packet.AsSpan(6 + i * 6, 6));
        return packet;
    }

    /// <summary>
    /// 发魔术包：每块物理/无线网卡单独绑定后，向该口子网广播与受限广播投递；
    /// 可选额外单播/定向广播走同网段那一口。虚拟局域网口不参与。
    /// </summary>
    public static async Task<(bool Ok, int Sent, string Message)> SendAsync(
        IReadOnlyList<string> macs,
        IEnumerable<int>? ports = null,
        IEnumerable<string>? extraTargets = null,
        int repeat = 3,
        int gapMs = 150,
        CancellationToken ct = default,
        ILogger? log = null)
    {
        var normalized = (macs ?? [])
            .Select(NormalizeMac)
            .Where(m => m is not null)
            .Select(m => m!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (normalized.Count == 0) return (false, 0, "没有可用的 MAC 地址");

        var portList = (ports ?? DefaultPorts).Where(p => p is > 0 and <= 65535).Distinct().DefaultIfEmpty(9).ToArray();
        var binds = CollectLanBinds();
        var extras = ParseExtraTargets(extraTargets);
        var offSubnetExtras = extras
            .Where(extra => !binds.Any(b => SameSubnet(b.Local, b.Prefix, extra) || extra.Equals(b.Broadcast)))
            .Where(extra => !IsBroadcastLike(extra))
            .ToList();

        if (binds.Count == 0 && extras.Count == 0)
            return (false, 0, "服务端没有可用的物理 IPv4 网卡");

        var payloads = normalized.Select(BuildPacket).ToList();
        var sent = 0;
        string? error = null;
        var used = new List<string>();

        try
        {
            for (var round = 0; round < Math.Clamp(repeat, 1, 10); round++)
            {
                if (round > 0) await Task.Delay(Math.Clamp(gapMs, 0, 2000), ct).ConfigureAwait(false);

                if (binds.Count > 0)
                {
                    for (var i = 0; i < binds.Count; i++)
                    {
                        var bind = binds[i];
                        ct.ThrowIfCancellationRequested();
                        var n = await SendOnBindAsync(
                                bind, payloads, portList, extras,
                                offSubnetExtras: i == 0 ? offSubnetExtras : [],
                                ct)
                            .ConfigureAwait(false);
                        if (n.Sent > 0)
                        {
                            sent += n.Sent;
                            if (round == 0) used.Add($"{bind.Name}({bind.Local})");
                        }
                        else if (!string.IsNullOrWhiteSpace(n.Error))
                        {
                            error = n.Error;
                        }
                    }
                }
                else
                {
                    var n = await SendUnboundExtrasAsync(payloads, portList, extras, ct).ConfigureAwait(false);
                    sent += n.Sent;
                    if (!string.IsNullOrWhiteSpace(n.Error)) error = n.Error;
                }
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            error = ex.Message;
        }

        var via = used.Count > 0 ? string.Join("、", used) : "默认路由";
        log?.LogInformation(
            "WOL 代发 {Ok} {Sent} 包 MAC=[{Macs}] 出口=[{Via}] {Err}",
            sent > 0, sent, string.Join(",", normalized), via, error ?? "");

        return sent > 0
            ? (true, sent, $"已从 {via} 发出 {sent} 个魔术包")
            : (false, 0, error ?? "魔术包发送失败");
    }

    /// <summary>可代发魔术包的本机出口：物理/无线 IPv4，排除 overlay 与虚拟口。</summary>
    internal static List<WolLanBind> CollectLanBinds()
    {
        var list = new List<WolLanBind>();
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (!IsLanWakeNic(nic)) continue;
                IPInterfaceProperties props;
                try { props = nic.GetIPProperties(); } catch { continue; }
                foreach (var uni in props.UnicastAddresses)
                {
                    if (uni.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                    if (!IsUsableUnicast(uni.Address)) continue;
                    var prefix = PrefixOf(uni);
                    var broadcast = SubnetBroadcast(uni.Address, prefix);
                    if (broadcast is null) continue;
                    if (list.Any(b => b.Local.Equals(uni.Address))) continue;
                    list.Add(new WolLanBind(nic.Name, uni.Address, broadcast, prefix));
                }
            }
        }
        catch
        {
            // 枚举失败：上层按无出口处理
        }

        return list;
    }

    internal static bool IsLanWakeNic(NetworkInterface nic)
    {
        if (nic.OperationalStatus != OperationalStatus.Up) return false;
        if (nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
            return false;
        if (nic.NetworkInterfaceType is not (
                NetworkInterfaceType.Ethernet or
                NetworkInterfaceType.GigabitEthernet or
                NetworkInterfaceType.Wireless80211 or
                NetworkInterfaceType.FastEthernetT or
                NetworkInterfaceType.FastEthernetFx))
            return false;

        var text = nic.Name + " " + nic.Description;
        foreach (var key in SkipNicKeywords)
        {
            if (text.Contains(key, StringComparison.OrdinalIgnoreCase))
                return false;
        }

        return true;
    }

    private static readonly string[] SkipNicKeywords =
    [
        "VirtualBox", "VMware", "Hyper-V", "HyperV", "vEthernet", "Docker", "WSL",
        "Bluetooth", "Teredo", "ISATAP", "NPCAP", "Npcap", "Loopback", "Pseudo",
        "TAP-Windows", "TAP Adapter", "WAN Miniport", "Wi-Fi Direct", "WiFi Direct",
        "Kernel Debug", "Virtual Adapter", "Hosted Network",
        "Tailscale", "ZeroTier", "WireGuard", "OpenVPN", "Hamachi",
        "Oray", "OrayBox", "Pgyer", "PgyVisitor", "蒲公英",
        "Sangfor", "EasyConnect", "SSLVPN", "AnyConnect", "Fortinet", "SoftEther",
        "iNode", "VPN"
    ];

    private static async Task<(int Sent, string? Error)> SendOnBindAsync(
        WolLanBind bind,
        IReadOnlyList<byte[]> payloads,
        int[] ports,
        IReadOnlyList<IPAddress> extras,
        IReadOnlyList<IPAddress> offSubnetExtras,
        CancellationToken ct)
    {
        var sent = 0;
        string? error = null;
        try
        {
            using var udp = new UdpClient(AddressFamily.InterNetwork);
            udp.Client.Bind(new IPEndPoint(bind.Local, 0));
            udp.EnableBroadcast = true;
            try
            {
                udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.Broadcast, true);
            }
            catch
            {
                // EnableBroadcast 已足够
            }

            var targets = new List<IPAddress> { bind.Broadcast, IPAddress.Broadcast };
            foreach (var extra in extras)
            {
                if (SameSubnet(bind.Local, bind.Prefix, extra) || extra.Equals(bind.Broadcast))
                    AddUnique(targets, extra);
            }

            foreach (var payload in payloads)
            {
                foreach (var address in targets)
                {
                    foreach (var port in ports)
                    {
                        ct.ThrowIfCancellationRequested();
                        try
                        {
                            await udp.SendAsync(payload.AsMemory(), new IPEndPoint(address, port), ct)
                                .ConfigureAwait(false);
                            sent++;
                        }
                        catch (Exception ex) when (ex is SocketException or IOException)
                        {
                            error = ex.Message;
                        }
                    }
                }
            }

            // 额外目标不在任何物理口网段：只从第一口按系统选路单播，避免多网卡重复打
            foreach (var extra in offSubnetExtras)
            {
                foreach (var payload in payloads)
                {
                    foreach (var port in ports)
                    {
                        ct.ThrowIfCancellationRequested();
                        try
                        {
                            await udp.SendAsync(payload.AsMemory(), new IPEndPoint(extra, port), ct)
                                .ConfigureAwait(false);
                            sent++;
                        }
                        catch (Exception ex) when (ex is SocketException or IOException)
                        {
                            error = ex.Message;
                        }
                    }
                }
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            error = ex.Message;
        }

        return (sent, error);
    }

    private static async Task<(int Sent, string? Error)> SendUnboundExtrasAsync(
        IReadOnlyList<byte[]> payloads,
        int[] ports,
        IReadOnlyList<IPAddress> extras,
        CancellationToken ct)
    {
        var sent = 0;
        string? error = null;
        try
        {
            using var udp = new UdpClient(AddressFamily.InterNetwork) { EnableBroadcast = true };
            foreach (var payload in payloads)
            {
                foreach (var extra in extras)
                {
                    foreach (var port in ports)
                    {
                        ct.ThrowIfCancellationRequested();
                        try
                        {
                            await udp.SendAsync(payload.AsMemory(), new IPEndPoint(extra, port), ct)
                                .ConfigureAwait(false);
                            sent++;
                        }
                        catch (Exception ex) when (ex is SocketException or IOException)
                        {
                            error = ex.Message;
                        }
                    }
                }
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            error = ex.Message;
        }

        return (sent, error);
    }

    private static List<IPAddress> ParseExtraTargets(IEnumerable<string>? extraTargets)
    {
        var list = new List<IPAddress>();
        foreach (var text in extraTargets ?? [])
        {
            if (!IPAddress.TryParse((text ?? "").Trim(), out var ip)) continue;
            if (ip.AddressFamily != AddressFamily.InterNetwork) continue;
            if (IPAddress.IsLoopback(ip) || ip.Equals(IPAddress.Any)) continue;
            AddUnique(list, ip);
        }

        return list;
    }

    private static int PrefixOf(UnicastIPAddressInformation uni)
    {
        var prefix = 24;
        try
        {
            var mask = uni.IPv4Mask?.GetAddressBytes();
            if (mask is { Length: 4 })
            {
                var bits = 0;
                foreach (var b in mask)
                {
                    for (var i = 7; i >= 0; i--)
                        if ((b & (1 << i)) != 0) bits++;
                }

                if (bits is > 0 and <= 30) prefix = bits;
            }
        }
        catch
        {
            prefix = 24;
        }

        return prefix;
    }

    private static IPAddress? SubnetBroadcast(IPAddress address, int prefix)
    {
        var bytes = address.GetAddressBytes();
        if (bytes.Length != 4) return null;
        var addr = ((uint)bytes[0] << 24) | ((uint)bytes[1] << 16) | ((uint)bytes[2] << 8) | bytes[3];
        var maskBits = 0xFFFFFFFFu << (32 - prefix);
        var broadcast = addr | ~maskBits;
        return new IPAddress(
        [
            (byte)(broadcast >> 24), (byte)(broadcast >> 16), (byte)(broadcast >> 8), (byte)broadcast
        ]);
    }

    private static bool SameSubnet(IPAddress local, int prefix, IPAddress target)
    {
        var a = local.GetAddressBytes();
        var b = target.GetAddressBytes();
        if (a.Length != 4 || b.Length != 4) return false;
        var mask = 0xFFFFFFFFu << (32 - prefix);
        var left = ((uint)a[0] << 24) | ((uint)a[1] << 16) | ((uint)a[2] << 8) | a[3];
        var right = ((uint)b[0] << 24) | ((uint)b[1] << 16) | ((uint)b[2] << 8) | b[3];
        return (left & mask) == (right & mask);
    }

    private static bool IsUsableUnicast(IPAddress ip)
    {
        if (IPAddress.IsLoopback(ip)) return false;
        var b = ip.GetAddressBytes();
        if (b.Length != 4) return false;
        if (b[0] == 0 || b[0] >= 224) return false;
        if (b[0] == 169 && b[1] == 254) return false;
        return true;
    }

    private static bool IsBroadcastLike(IPAddress ip)
        => ip.Equals(IPAddress.Broadcast) || ip.GetAddressBytes() is [.., 255];

    private static void AddUnique(List<IPAddress> list, IPAddress ip)
    {
        if (!list.Any(a => a.Equals(ip))) list.Add(ip);
    }

    private static int HexValue(char ch)
        => ch switch
        {
            >= '0' and <= '9' => ch - '0',
            >= 'a' and <= 'f' => ch - 'a' + 10,
            >= 'A' and <= 'F' => ch - 'A' + 10,
            _ => -1
        };

    internal readonly record struct WolLanBind(string Name, IPAddress Local, IPAddress Broadcast, int Prefix);
}
