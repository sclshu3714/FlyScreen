using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;

namespace FlyScreen.Services.Network.Wol;

/// <summary>
/// 同网段按 IP 反查 MAC：目标是睡眠/关机时 ARP 表可能已过期，
/// 这里主动发一次 SendARP 让网卡在待机供电下也能应答（很多 WOL 网卡仍响应 ARP）。
/// 非 Windows 或对端不响应时返回 null，由调用方回退到「上次上报的 MAC / 手填 MAC」。
/// </summary>
public static class WolArp
{
    public static string? ResolveMac(string? host)
    {
        if (!OperatingSystem.IsWindows()) return null;
        var raw = (host ?? "").Trim();
        if (raw.Length == 0) return null;

        if (!IPAddress.TryParse(raw, out var ip))
        {
            var colon = raw.LastIndexOf(':');
            if (colon <= 0 || !IPAddress.TryParse(raw[..colon], out ip)) return null;
        }

        if (ip.AddressFamily != AddressFamily.InterNetwork) return null;

        try
        {
            var dest = BitConverter.ToUInt32(ip.GetAddressBytes(), 0);
            var mac = new byte[6];
            var length = mac.Length;
            var result = SendARP(dest, 0, mac, ref length);
            if (result != 0 || length != 6) return null;
            if (mac.All(b => b == 0)) return null;
            return MagicPacket.FormatMac(mac);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or SocketException)
        {
            return null;
        }
    }

    public static Task<string?> ResolveMacAsync(string? host, CancellationToken ct = default)
        => Task.Run(() => ResolveMac(host), ct);

    [DllImport("iphlpapi.dll", ExactSpelling = true)]
    private static extern int SendARP(uint destIp, uint srcIp, byte[] macAddr, ref int phyAddrLen);
}
