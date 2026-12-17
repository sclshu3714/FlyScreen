using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace FlyScreen.Relay.Services;

/// <summary>
/// 中继侧 WOL：服务端在本机所在二层广播域代客户端发魔术包。
/// 跨网段客户端只能走这条——它自己的广播到不了目标机所在网段。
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

    /// <summary>发魔术包：受限广播 + 各网卡子网广播 + 可选显式广播/单播地址。</summary>
    public static async Task<(bool Ok, int Sent, string Message)> SendAsync(
        IReadOnlyList<string> macs,
        IEnumerable<int>? ports = null,
        IEnumerable<string>? extraTargets = null,
        int repeat = 3,
        int gapMs = 150,
        CancellationToken ct = default)
    {
        var normalized = (macs ?? [])
            .Select(NormalizeMac)
            .Where(m => m is not null)
            .Select(m => m!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (normalized.Count == 0) return (false, 0, "没有可用的 MAC 地址");

        var portList = (ports ?? DefaultPorts).Where(p => p is > 0 and <= 65535).Distinct().DefaultIfEmpty(9).ToArray();
        var addresses = new List<IPAddress>();
        void Add(IPAddress? ip)
        {
            if (ip is null || ip.AddressFamily != AddressFamily.InterNetwork) return;
            if (IPAddress.IsLoopback(ip) || ip.Equals(IPAddress.Any)) return;
            if (!addresses.Any(a => a.Equals(ip))) addresses.Add(ip);
        }

        Add(IPAddress.Broadcast);
        foreach (var ip in LocalBroadcasts()) Add(ip);
        foreach (var text in extraTargets ?? [])
        {
            if (IPAddress.TryParse((text ?? "").Trim(), out var ip)) Add(ip);
        }

        if (addresses.Count == 0) return (false, 0, "服务端没有可用的 IPv4 网卡");

        var targets = (from address in addresses
                       from port in portList
                       select new IPEndPoint(address, port)).ToList();

        var sent = 0;
        string? error = null;
        try
        {
            using var udp = new UdpClient(AddressFamily.InterNetwork) { EnableBroadcast = true };
            var payloads = normalized.Select(BuildPacket).ToList();
            for (var round = 0; round < Math.Clamp(repeat, 1, 10); round++)
            {
                if (round > 0) await Task.Delay(Math.Clamp(gapMs, 0, 2000), ct).ConfigureAwait(false);
                foreach (var payload in payloads)
                {
                    foreach (var target in targets)
                    {
                        ct.ThrowIfCancellationRequested();
                        try
                        {
                            await udp.SendAsync(payload.AsMemory(), target, ct).ConfigureAwait(false);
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

        return sent > 0
            ? (true, sent, $"已发出 {sent} 个魔术包")
            : (false, 0, error ?? "魔术包发送失败");
    }

    private static IEnumerable<IPAddress> LocalBroadcasts()
    {
        var list = new List<IPAddress>();
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up) continue;
                if (nic.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                IPInterfaceProperties props;
                try { props = nic.GetIPProperties(); } catch { continue; }
                foreach (var uni in props.UnicastAddresses)
                {
                    if (uni.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                    var bytes = uni.Address.GetAddressBytes();
                    if (bytes[0] == 169 && bytes[1] == 254) continue;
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

                    var addr = ((uint)bytes[0] << 24) | ((uint)bytes[1] << 16) | ((uint)bytes[2] << 8) | bytes[3];
                    var maskBits = 0xFFFFFFFFu << (32 - prefix);
                    var broadcast = addr | ~maskBits;
                    list.Add(new IPAddress(
                    [
                        (byte)(broadcast >> 24), (byte)(broadcast >> 16), (byte)(broadcast >> 8), (byte)broadcast
                    ]));
                }
            }
        }
        catch
        {
            // 枚举失败：仅保留受限广播
        }

        return list;
    }

    private static int HexValue(char ch)
        => ch switch
        {
            >= '0' and <= '9' => ch - '0',
            >= 'a' and <= 'f' => ch - 'a' + 10,
            >= 'A' and <= 'F' => ch - 'A' + 10,
            _ => -1
        };
}
