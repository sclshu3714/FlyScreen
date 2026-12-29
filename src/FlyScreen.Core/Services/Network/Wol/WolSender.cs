using System.Net;
using System.Net.Sockets;
using FlyScreen.Services.Network.Relay;
using FlyScreen.Services.Network.Topology;

namespace FlyScreen.Services.Network.Wol;

/// <summary>一次本机唤醒的发送结果。</summary>
public sealed record WolSendResult(bool Ok, int Sent, IReadOnlyList<string> Targets, string? Error)
{
    public static WolSendResult Fail(string error) => new(false, 0, [], error);
}

/// <summary>
/// 本机（或中继机）在同一二层广播域内发送 WOL 魔术包。
/// 每块物理/无线网卡单独绑定后再向该口子网广播，避免虚拟局域网抢走出口。
/// </summary>
public static class WolSender
{
    /// <summary>WOL 常用端口：9（discard）与 7（echo）。</summary>
    public static readonly int[] DefaultPorts = [9, 7];

    public const int DefaultRepeat = 3;
    public const int DefaultGapMs = 150;

    /// <summary>
    /// 发送魔术包。<paramref name="macs"/> 为任意写法的 MAC 文本（不合法项自动跳过）。
    /// <paramref name="unicastHost"/> 可传缓存的 IP/host:port，作为广播不可达时的兜底。
    /// </summary>
    public static async Task<WolSendResult> SendAsync(
        IReadOnlyList<string>? macs,
        string? unicastHost = null,
        IEnumerable<int>? ports = null,
        int repeat = DefaultRepeat,
        int gapMs = DefaultGapMs,
        IReadOnlyList<RelayNicDescriptor>? nics = null,
        CancellationToken ct = default)
    {
        var packets = new List<byte[]>();
        foreach (var text in macs ?? [])
        {
            if (MagicPacket.TryBuild(text, out var packet))
                packets.Add(packet);
        }

        if (packets.Count == 0)
            return WolSendResult.Fail("没有可用的 MAC 地址");

        var allNics = nics ?? SafeCollectNics();
        var lanNics = SelectLanNics(allNics);
        var targets = BuildTargets(lanNics.Count > 0 ? lanNics : allNics, unicastHost, ports);
        if (targets.Count == 0)
            return WolSendResult.Fail("没有可用的广播地址（请检查本机网卡）");

        var rounds = Math.Clamp(repeat, 1, 10);
        var sent = 0;
        string? error = null;
        try
        {
            if (lanNics.Count > 0)
            {
                for (var round = 0; round < rounds; round++)
                {
                    if (round > 0) await Task.Delay(Math.Clamp(gapMs, 0, 2000), ct).ConfigureAwait(false);
                    foreach (var nic in lanNics)
                    {
                        ct.ThrowIfCancellationRequested();
                        var n = await SendOnNicAsync(nic, packets, unicastHost, ports, ct).ConfigureAwait(false);
                        sent += n.Sent;
                        if (!string.IsNullOrWhiteSpace(n.Error)) error = n.Error;
                    }
                }
            }
            else
            {
                using var udp = CreateBroadcastClient();
                TryBindLocal(udp, allNics, unicastHost);
                for (var round = 0; round < rounds; round++)
                {
                    if (round > 0) await Task.Delay(Math.Clamp(gapMs, 0, 2000), ct).ConfigureAwait(false);
                    foreach (var packet in packets)
                    {
                        foreach (var target in targets)
                        {
                            ct.ThrowIfCancellationRequested();
                            try
                            {
                                await udp.SendAsync(packet.AsMemory(), target, ct).ConfigureAwait(false);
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
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            error = ex.Message;
        }

        var labels = targets.Select(t => t.ToString()).ToArray();
        return sent > 0
            ? new WolSendResult(true, sent, labels, null)
            : WolSendResult.Fail(error ?? "魔术包发送失败");
    }

    /// <summary>计算投递目标：受限广播 + 各网卡子网广播 + 目标单播（去重）。虚拟口不计入。</summary>
    public static IReadOnlyList<IPEndPoint> BuildTargets(
        IReadOnlyList<RelayNicDescriptor> nics,
        string? unicastHost,
        IEnumerable<int>? ports)
    {
        var portList = (ports ?? DefaultPorts)
            .Where(p => p is > 0 and <= 65535)
            .Distinct()
            .DefaultIfEmpty(9)
            .ToArray();

        var addresses = new List<IPAddress>();
        void Add(IPAddress? ip)
        {
            if (ip is null) return;
            if (ip.AddressFamily != AddressFamily.InterNetwork) return;
            if (IPAddress.IsLoopback(ip)) return;
            if (ip.Equals(IPAddress.Any)) return;
            if (!addresses.Any(a => a.Equals(ip))) addresses.Add(ip);
        }

        Add(IPAddress.Broadcast);
        foreach (var nic in nics)
        {
            if (!IsLanWakeNic(nic)) continue;
            Add(SubnetBroadcast(nic.Ipv4, nic.Prefix));
        }

        Add(ResolveUnicast(unicastHost));

        var list = new List<IPEndPoint>(addresses.Count * portList.Length);
        foreach (var address in addresses)
        {
            foreach (var port in portList)
                list.Add(new IPEndPoint(address, port));
        }

        return list;
    }

    /// <summary>物理/无线网卡可发二层魔术包；overlay / VPN 不行。</summary>
    public static bool IsLanWakeNic(RelayNicDescriptor nic)
    {
        if (nic is null) return false;
        if (nic.Overlay == true) return false;
        var kind = (nic.Kind ?? "").Trim();
        if (kind.Equals("overlay", StringComparison.OrdinalIgnoreCase)
            || kind.Equals("vpn", StringComparison.OrdinalIgnoreCase)
            || kind.Equals("virtual", StringComparison.OrdinalIgnoreCase))
            return false;
        return true;
    }

    /// <summary>筛出可代发魔术包的本机网卡；没有物理口时返回空，由调用方走提示地址兜底。</summary>
    public static List<RelayNicDescriptor> SelectLanNics(IReadOnlyList<RelayNicDescriptor> nics)
        => (nics ?? []).Where(n => IsLanWakeNic(n) && !string.IsNullOrWhiteSpace(n.Ipv4)).ToList();

    /// <summary>把 192.168.31.0/24 这类网卡折算成 192.168.31.255；前缀缺失按 /24 处理。</summary>
    public static IPAddress? SubnetBroadcast(string? ipv4, int? prefix)
    {
        if (string.IsNullOrWhiteSpace(ipv4)) return null;
        if (!IPAddress.TryParse(ipv4.Trim(), out var ip)) return null;
        if (ip.AddressFamily != AddressFamily.InterNetwork) return null;

        var bits = prefix is >= 1 and <= 30 ? prefix.Value : 24;
        var bytes = ip.GetAddressBytes();
        var addr = ((uint)bytes[0] << 24) | ((uint)bytes[1] << 16) | ((uint)bytes[2] << 8) | bytes[3];
        var mask = 0xFFFFFFFFu << (32 - bits);
        var broadcast = addr | ~mask;
        return new IPAddress(
        [
            (byte)(broadcast >> 24), (byte)(broadcast >> 16), (byte)(broadcast >> 8), (byte)broadcast
        ]);
    }

    /// <summary>从 host / host:port / ws://host:port 里取出可单播的主机地址。</summary>
    public static IPAddress? ResolveUnicast(string? address)
    {
        var raw = (address ?? "").Trim();
        if (raw.Length == 0) return null;

        if (raw.Contains("://", StringComparison.Ordinal))
        {
            if (Uri.TryCreate(raw, UriKind.Absolute, out var uri) && !string.IsNullOrWhiteSpace(uri.Host)
                && IPAddress.TryParse(uri.Host, out var uriIp))
                return uriIp;
            return null;
        }

        // 先试裸 IP/bracketed+port：.NET 会把 "[::1]:80" 也解析成 IPv6，需按地址族过滤
        if (IPAddress.TryParse(raw, out var direct) && direct.AddressFamily == AddressFamily.InterNetwork)
            return direct;

        var colon = raw.LastIndexOf(':');
        if (colon > 0)
        {
            var host = raw[..colon];
            // IPv6 字面量（[::1]:15155）不做 IPv4 单播
            if (host.Length > 0 && !host.Contains(':') && IPAddress.TryParse(host, out var hostIp))
                return hostIp;
        }

        return null;
    }

    /// <summary>把任意写法 MAC 归一后去重（中继请求里既可能带冒号也可能带横线）。</summary>
    public static List<string> NormalizeMacs(IEnumerable<string>? macs)
    {
        var list = new List<string>();
        foreach (var text in macs ?? [])
        {
            var mac = MagicPacket.Normalize(text);
            if (mac is null) continue;
            if (!list.Contains(mac, StringComparer.OrdinalIgnoreCase)) list.Add(mac);
        }

        return list;
    }

    private static IReadOnlyList<RelayNicDescriptor> SafeCollectNics()
    {
        try { return NetworkTopologyCollector.CollectNics(); }
        catch { return []; }
    }

    private static async Task<(int Sent, string? Error)> SendOnNicAsync(
        RelayNicDescriptor nic,
        IReadOnlyList<byte[]> packets,
        string? unicastHost,
        IEnumerable<int>? ports,
        CancellationToken ct)
    {
        var sent = 0;
        string? error = null;
        if (!IPAddress.TryParse(nic.Ipv4, out var local) || local.AddressFamily != AddressFamily.InterNetwork)
            return (0, "网卡地址无效");

        var nicTargets = BuildTargets([nic], SameSubnetHost(nic, unicastHost) ? unicastHost : null, ports);
        try
        {
            using var udp = CreateBroadcastClient();
            try { udp.Client.Bind(new IPEndPoint(local, 0)); }
            catch
            {
                // 绑定失败仍从该套接字发，系统可能选错口，但其它网卡继续
            }

            foreach (var packet in packets)
            {
                foreach (var target in nicTargets)
                {
                    ct.ThrowIfCancellationRequested();
                    try
                    {
                        await udp.SendAsync(packet.AsMemory(), target, ct).ConfigureAwait(false);
                        sent++;
                    }
                    catch (Exception ex) when (ex is SocketException or IOException)
                    {
                        error = ex.Message;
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

    private static bool SameSubnetHost(RelayNicDescriptor nic, string? unicastHost)
    {
        var target = ResolveUnicast(unicastHost);
        return target is not null && SameSubnet(nic.Ipv4, nic.Prefix, target);
    }

    private static UdpClient CreateBroadcastClient()
    {
        var udp = new UdpClient(AddressFamily.InterNetwork) { EnableBroadcast = true };
        try
        {
            udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.Broadcast, true);
        }
        catch
        {
            // 部分平台 EnableBroadcast 已足够
        }

        return udp;
    }

    /// <summary>
    /// 绑到本机局域网 IPv4 再发广播。Android 不绑定时，广播可能走错接口或被系统丢掉。
    /// </summary>
    private static void TryBindLocal(
        UdpClient udp,
        IReadOnlyList<RelayNicDescriptor> nics,
        string? unicastHost)
    {
        try
        {
            var local = PickBindAddress(nics, unicastHost);
            if (local is null) return;
            udp.Client.Bind(new IPEndPoint(local, 0));
        }
        catch
        {
            // 绑定失败仍按默认路由发送
        }
    }

    private static IPAddress? PickBindAddress(IReadOnlyList<RelayNicDescriptor> nics, string? unicastHost)
    {
        var target = ResolveUnicast(unicastHost);
        RelayNicDescriptor? sameSubnetLan = null;
        RelayNicDescriptor? firstLan = null;
        RelayNicDescriptor? first = null;
        foreach (var nic in nics)
        {
            if (string.IsNullOrWhiteSpace(nic.Ipv4)) continue;
            if (!IPAddress.TryParse(nic.Ipv4, out var ip) || ip.AddressFamily != AddressFamily.InterNetwork)
                continue;
            first ??= nic;
            if (!IsLanWakeNic(nic)) continue;
            firstLan ??= nic;
            if (target is not null && SameSubnet(nic.Ipv4, nic.Prefix, target))
            {
                sameSubnetLan = nic;
                break;
            }
        }

        var pick = sameSubnetLan ?? firstLan ?? first;
        if (pick is not null && IPAddress.TryParse(pick.Ipv4, out var local))
            return local;

        // Android 枚举网卡失败时，仍用 Wifi 提示地址绑定，否则广播包发不出去
        try
        {
            var hint = NicService.PreferredIpv4Hint?.Invoke();
            if (!string.IsNullOrWhiteSpace(hint)
                && IPAddress.TryParse(hint, out var hintIp)
                && hintIp.AddressFamily == AddressFamily.InterNetwork
                && !IPAddress.IsLoopback(hintIp))
                return hintIp;
        }
        catch
        {
            // ignore
        }

        return null;
    }

    private static bool SameSubnet(string? localIpv4, int? prefix, IPAddress target)
    {
        if (string.IsNullOrWhiteSpace(localIpv4) || !IPAddress.TryParse(localIpv4, out var local))
            return false;
        var bits = prefix is >= 1 and <= 30 ? prefix.Value : 24;
        var a = local.GetAddressBytes();
        var b = target.GetAddressBytes();
        if (a.Length != 4 || b.Length != 4) return false;
        var mask = 0xFFFFFFFFu << (32 - bits);
        var left = ((uint)a[0] << 24) | ((uint)a[1] << 16) | ((uint)a[2] << 8) | a[3];
        var right = ((uint)b[0] << 24) | ((uint)b[1] << 16) | ((uint)b[2] << 8) | b[3];
        return (left & mask) == (right & mask);
    }
}
