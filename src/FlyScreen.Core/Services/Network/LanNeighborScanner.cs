using System.Diagnostics;
using System.Net;
using System.Text.RegularExpressions;

namespace FlyScreen.Services.Network;

/// <summary>
/// 读取本机 ARP / 邻居表，给出「本机各网段内近期有通信的邻居 IPv4」。
/// 用于 UDP 广播单边可达（对端能听到我们、我们收不到对端宣告）时，
/// 由「刷新发现」对这些邻居做 TCP 短握手兜底发现。
/// 只读系统表，不主动扫段，开销恒定且可离线工作。
/// </summary>
public static partial class LanNeighborScanner
{
    [GeneratedRegex(@"\b(\d{1,3}\.\d{1,3}\.\d{1,3}\.\d{1,3})\b")]
    private static partial Regex Ipv4Regex();

    /// <summary>本机可通信网段内的邻居 IPv4（去重、去自身、最多 <paramref name="limit"/> 条）。</summary>
    public static IReadOnlyList<string> Collect(int limit = 384)
    {
        var nics = NicService.ListUsableIpv4Nics();
        if (nics.Count == 0) return [];

        var self = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var nic in nics)
            if (!string.IsNullOrWhiteSpace(nic.IPv4)) self.Add(nic.IPv4);

        HashSet<string> result = new(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in ReadNeighborTable())
        {
            if (result.Count >= limit) break;
            if (self.Contains(raw)) continue;
            if (!IPAddress.TryParse(raw, out var addr)) continue;
            var bytes = addr.GetAddressBytes();
            if (bytes[0] == 127 || bytes[0] == 0 || bytes[0] >= 224) continue;
            if (bytes[3] == 0 || bytes[3] == 255) continue;

            foreach (var nic in nics)
            {
                if (string.IsNullOrWhiteSpace(nic.IPv4) || string.IsNullOrWhiteSpace(nic.SubnetMask))
                    continue;
                if (string.Equals(nic.SubnetMask, "0.0.0.0", StringComparison.Ordinal)) continue;
                if (NicService.SameSubnet(nic.IPv4, nic.SubnetMask, raw))
                {
                    result.Add(raw);
                    break;
                }
            }
        }

        return result.ToList();
    }

    /// <summary>从系统邻居表读取所有 IPv4（Windows: arp -a；Linux: ip neigh；macOS: arp -an）。</summary>
    private static List<string> ReadNeighborTable()
    {
        var text = OperatingSystem.IsWindows()
            ? RunCapture("arp", "-a")
            : OperatingSystem.IsMacOS()
                ? RunCapture("arp", "-an")
                : RunCapture("ip", "neigh");

        var list = new List<string>();
        if (string.IsNullOrWhiteSpace(text)) return list;

        foreach (Match m in Ipv4Regex().Matches(text))
            list.Add(m.Groups[1].Value);
        return list;
    }

    private static string RunCapture(string fileName, string args)
    {
        try
        {
            using var p = new Process
            {
                StartInfo = new ProcessStartInfo(fileName, args)
                {
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                }
            };
            p.Start();
            var output = p.StandardOutput.ReadToEnd();
            if (!p.WaitForExit(1500))
            {
                try { p.Kill(true); } catch { /* ignore */ }
            }
            return output;
        }
        catch
        {
            return "";
        }
    }
}
