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

    [GeneratedRegex(@"\b([0-9A-Fa-f]{2}[:-]){5}[0-9A-Fa-f]{2}\b")]
    private static partial Regex MacRegex();

    private const int NeighborCacheMs = 1200;
    private static readonly object NeighborGate = new();
    private static Dictionary<string, byte>? _resolvedPhysicalCache;
    private static long _resolvedPhysicalTicks;

    private const byte MediumWired = 1;
    private const byte MediumWireless = 2;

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

    /// <summary>
    /// 对端是否已在物理/无线网卡上解析出邻居（ARP 有真实 MAC）。
    /// 仅网段数字重合不够：本机 WLAN 仍是 192.168.31.0/24、手机已切走时，
    /// 蒲公英仍可能把 192.168.31.x 送到本机，但物理口 ARP 解析不到。
    /// </summary>
    public static bool IsResolvedPhysicalNeighbor(string? ip)
        => MediaOfResolvedNeighbor(ip).Count > 0;

    /// <summary>已解析邻居出现在哪些口。同网时有线、无线都可以有；未解析为空。</summary>
    public static IReadOnlyList<NicService.LocalMedium> MediaOfResolvedNeighbor(string? ip)
    {
        var host = (ip ?? "").Trim();
        if (host.Length == 0) return [];
        if (NeighborMediaProbeForTests != null)
            return NeighborMediaProbeForTests(host) ?? [];
        if (NeighborMediumProbeForTests != null)
        {
            var one = NeighborMediumProbeForTests(host);
            return one == NicService.LocalMedium.None ? [] : [one];
        }

        if (NeighborProbeForTests != null)
        {
            if (!NeighborProbeForTests(host)) return [];
            var guessed = NicService.MediumOfPeerOnLocalSubnet(host);
            if (guessed != NicService.LocalMedium.None) return [guessed];
            // 有线与无线同网段时不能靠网段数字二选一；测试探针只证明是邻居
            return [NicService.LocalMedium.Wired];
        }

        if (!ResolvedPhysicalNeighbors().TryGetValue(host, out var mask) || mask == 0)
            return [];

        var list = new List<NicService.LocalMedium>(2);
        if ((mask & MediumWired) != 0) list.Add(NicService.LocalMedium.Wired);
        if ((mask & MediumWireless) != 0) list.Add(NicService.LocalMedium.Wireless);
        return list;
    }

    /// <summary>已解析邻居的优先介质：有线优先于无线；未解析返回 None。</summary>
    public static NicService.LocalMedium MediumOfResolvedNeighbor(string? ip)
    {
        var media = MediaOfResolvedNeighbor(ip);
        if (media.Contains(NicService.LocalMedium.Wired)) return NicService.LocalMedium.Wired;
        if (media.Contains(NicService.LocalMedium.Wireless)) return NicService.LocalMedium.Wireless;
        return NicService.LocalMedium.None;
    }

    /// <summary>对端是否已在指定介质口上解析出邻居。</summary>
    public static bool HasResolvedNeighborOn(string? ip, NicService.LocalMedium medium)
        => medium != NicService.LocalMedium.None && MediaOfResolvedNeighbor(ip).Contains(medium);

    /// <summary>单测可注入；null 时读系统邻居表。</summary>
    internal static Func<string, bool>? NeighborProbeForTests { get; set; }

    /// <summary>单测可注入邻居介质；优先于 <see cref="NeighborProbeForTests"/>。</summary>
    internal static Func<string, NicService.LocalMedium>? NeighborMediumProbeForTests { get; set; }

    /// <summary>单测可注入同一邻居的多个介质（有线与无线同网）。</summary>
    internal static Func<string, NicService.LocalMedium[]>? NeighborMediaProbeForTests { get; set; }

    private static Dictionary<string, byte> ResolvedPhysicalNeighbors()
    {
        lock (NeighborGate)
        {
            var now = Environment.TickCount64;
            if (_resolvedPhysicalCache != null && now - _resolvedPhysicalTicks < NeighborCacheMs)
                return _resolvedPhysicalCache;
        }

        var set = ReadResolvedPhysicalNeighbors();
        lock (NeighborGate)
        {
            _resolvedPhysicalCache = set;
            _resolvedPhysicalTicks = Environment.TickCount64;
            return set;
        }
    }

    private static Dictionary<string, byte> ReadResolvedPhysicalNeighbors()
    {
        var set = new Dictionary<string, byte>(StringComparer.OrdinalIgnoreCase);
        var physicalLocals = new Dictionary<string, NicService.LocalMedium>(StringComparer.OrdinalIgnoreCase);
        foreach (var nic in NicService.ListPathIpv4Nics())
        {
            if (string.IsNullOrWhiteSpace(nic.IPv4) || !NicService.IsLanIdentityNic(nic)) continue;
            var medium = NicService.MediumOfLocalIp(nic.IPv4);
            if (medium == NicService.LocalMedium.None) continue;
            physicalLocals[nic.IPv4] = medium;
        }

        if (OperatingSystem.IsWindows())
        {
            var current = NicService.LocalMedium.None;
            foreach (var rawLine in RunCapture("arp", "-a").Split('\n'))
            {
                var line = rawLine.Trim();
                if (line.Length == 0) continue;
                var ips = Ipv4Regex().Matches(line);
                if (line.Contains("---", StringComparison.Ordinal) && ips.Count > 0)
                {
                    current = physicalLocals.TryGetValue(ips[0].Groups[1].Value, out var medium)
                        ? medium
                        : NicService.LocalMedium.None;
                    continue;
                }

                if (current == NicService.LocalMedium.None || ips.Count == 0) continue;
                var host = ips[0].Groups[1].Value;
                if (!HasResolvedMac(line)) continue;
                RememberNeighborMedium(set, host, current);
            }

            return set;
        }

        var text = OperatingSystem.IsMacOS()
            ? RunCapture("arp", "-an")
            : RunCapture("ip", "neigh");
        if (string.IsNullOrWhiteSpace(text)) return set;

        foreach (var rawLine in text.Split('\n'))
        {
            var line = rawLine.Trim();
            if (line.Length == 0) continue;
            if (line.Contains("incomplete", StringComparison.OrdinalIgnoreCase)
                || line.Contains("FAILED", StringComparison.OrdinalIgnoreCase)
                || line.Contains("INCOMPLETE", StringComparison.OrdinalIgnoreCase))
                continue;
            if (!HasResolvedMac(line)) continue;
            var m = Ipv4Regex().Match(line);
            if (!m.Success) continue;
            var host = m.Groups[1].Value;
            var medium = MediumFromNeighborLine(line, host);
            if (medium == NicService.LocalMedium.None) continue;
            RememberNeighborMedium(set, host, medium);
        }

        return set;
    }

    private static void RememberNeighborMedium(
        Dictionary<string, byte> set,
        string host,
        NicService.LocalMedium medium)
    {
        byte bit = medium == NicService.LocalMedium.Wireless ? MediumWireless
            : medium == NicService.LocalMedium.Wired ? MediumWired
            : (byte)0;
        if (bit == 0) return;
        set[host] = set.TryGetValue(host, out var prev) ? (byte)(prev | bit) : bit;
    }

    private static NicService.LocalMedium MediumFromNeighborLine(string line, string host)
    {
        foreach (var nic in NicService.ListUsableIpv4Nics())
        {
            if (string.IsNullOrWhiteSpace(nic.Name)) continue;
            if (line.Contains(" " + nic.Name + " ", StringComparison.OrdinalIgnoreCase)
                || line.Contains("dev " + nic.Name, StringComparison.OrdinalIgnoreCase)
                || line.Contains("on " + nic.Name, StringComparison.OrdinalIgnoreCase)
                || line.EndsWith(nic.Name, StringComparison.OrdinalIgnoreCase))
                return NicService.MediumOfNic(nic);
        }

        return NicService.MediumOfPeerOnLocalSubnet(host);
    }

    private static bool HasResolvedMac(string line)
    {
        var m = MacRegex().Match(line);
        if (!m.Success) return false;
        var mac = m.Value.Replace(":", "").Replace("-", "");
        if (mac.Length != 12) return false;
        if (mac.Equals("000000000000", StringComparison.OrdinalIgnoreCase)) return false;
        if (mac.Equals("FFFFFFFFFFFF", StringComparison.OrdinalIgnoreCase)) return false;
        return true;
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
