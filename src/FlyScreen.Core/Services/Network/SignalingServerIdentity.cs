using FlyScreen.Models;

namespace FlyScreen.Services.Network;

/// <summary>
/// 信令服务是服务端，不是可布局/可投影的客户端。
/// 即使它落在虚拟局域网、被 UDP/TCP 探测扫到，也不得进入设备管理或历史设备。
/// 经该服务发现的真实电脑仍按原规则列出。
/// </summary>
public static class SignalingServerIdentity
{
    public const string DefaultServerName = "flyscreen-relay";
    public const string HandshakePlatform = "relay";
    public const string HandshakeDeviceClass = "Relay";

    private static readonly object Gate = new();
    private static HashSet<string> _serverNames = new(StringComparer.OrdinalIgnoreCase) { DefaultServerName };
    private static HashSet<string> _serverHosts = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>运行中从信令包/握手学到的服务地址。连接配置被清空后仍能识别转发源。</summary>
    private static HashSet<string> _rememberedHosts = new(StringComparer.OrdinalIgnoreCase);
    private static HashSet<string> _clientNames = new(StringComparer.OrdinalIgnoreCase);
    private static HashSet<string> _clientIds = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>握手身份是中继/信令进程本身。</summary>
    public static bool IsHandshakeServer(string? platform, string? deviceClass)
        => string.Equals((platform ?? "").Trim(), HandshakePlatform, StringComparison.OrdinalIgnoreCase)
           || string.Equals((deviceClass ?? "").Trim(), HandshakeDeviceClass, StringComparison.OrdinalIgnoreCase);

    /// <summary>从连接配置同步服务端点名与该服务上的真实客户端名单。</summary>
    public static void SyncEndpoints(IEnumerable<ConnectionEndpoint>? endpoints)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { DefaultServerName };
        var hosts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var clients = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var ep in endpoints ?? [])
        {
            if (ep.Kind != ConnectionEndpoint.KindRelay) continue;

            var verified = (ep.VerifiedPeerName ?? "").Trim();
            if (verified.Length > 0) names.Add(verified);

            var host = HostOf(ep.Address);
            if (host.Length > 0) hosts.Add(host);

            CollectClients(ep.DiscoveredDevices, clients, ids);
            CollectClients(ep.KnownDevices, clients, ids);
        }

        lock (Gate)
        {
            foreach (var n in _serverNames)
                names.Add(n);
            _serverNames = names;
            _serverHosts = hosts;
            _clientNames = clients;
            _clientIds = ids;
        }
    }

    /// <summary>该地址是信令服务端点，不能当作某台客户端的发现地址。</summary>
    public static bool IsServerHost(string? address)
    {
        var host = HostOf(address);
        if (host.Length == 0) return false;
        lock (Gate)
            return _serverHosts.Contains(host) || _rememberedHosts.Contains(host);
    }

    /// <summary>记住信令服务地址。发现包 Origin=service、welcome、ProbeOnly 都可以调用。</summary>
    public static void RememberServerHost(string? address)
    {
        var host = HostOf(address);
        if (host.Length == 0) return;
        lock (Gate)
            _rememberedHosts.Add(host);
    }

    /// <summary>welcome / ProbeOnly 回报的服务名。</summary>
    public static void RememberServerName(string? serverName)
    {
        var name = (serverName ?? "").Trim();
        if (name.Length == 0) return;
        lock (Gate)
            _serverNames.Add(name);
    }

    /// <summary>该名字是信令服务端，且当前服务名单里没有同名真实客户端。</summary>
    public static bool IsServerName(string? name)
    {
        var n = NormalizeName(name);
        if (n.Length == 0) return false;
        lock (Gate)
        {
            if (_clientNames.Contains(n)) return false;
            return _serverNames.Contains(n);
        }
    }

    public static bool IsServerPeer(string? name, string? deviceId = null)
    {
        var id = (deviceId ?? "").Trim().ToLowerInvariant();
        if (id.Length > 0)
        {
            lock (Gate)
            {
                if (_clientIds.Contains(id)) return false;
            }
        }

        return IsServerName(name);
    }

    public static bool IsServerInventoryItem(DeviceInventoryItem? item)
    {
        if (item is null || item.IsLocalMachine) return false;
        return IsServerPeer(item.Name, item.DeviceId);
    }

    public static bool IsServerLedgerEntry(string? name, string? deviceId)
        => IsServerPeer(name, deviceId);

    internal static void ResetForTests()
    {
        lock (Gate)
        {
            _serverNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { DefaultServerName };
            _serverHosts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            _rememberedHosts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            _clientNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            _clientIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }
    }

    private static void CollectClients(
        IEnumerable<RelayDiscoveredDevice>? devices,
        HashSet<string> names,
        HashSet<string> ids)
    {
        foreach (var d in devices ?? [])
        {
            var name = (d.Name ?? "").Trim();
            if (name.Length > 0) names.Add(name);
            var id = (d.Id ?? "").Trim().ToLowerInvariant();
            if (id.Length > 0) ids.Add(id);
        }
    }

    private static string HostOf(string? address)
    {
        var raw = (address ?? "").Trim();
        if (raw.Length == 0) return "";
        if (raw.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
            raw = raw[7..];
        else if (raw.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            raw = raw[8..];
        else if (raw.StartsWith("ws://", StringComparison.OrdinalIgnoreCase))
            raw = raw[5..];
        else if (raw.StartsWith("wss://", StringComparison.OrdinalIgnoreCase))
            raw = raw[6..];
        var slash = raw.IndexOf('/');
        if (slash >= 0) raw = raw[..slash];
        var colon = raw.LastIndexOf(':');
        if (colon > 0 && raw.IndexOf(':') == colon)
            raw = raw[..colon];
        return raw.Trim();
    }

    private static string NormalizeName(string? name)
    {
        var n = (name ?? "").Trim();
        const string localSuffix = "（本机）";
        if (n.EndsWith(localSuffix, StringComparison.Ordinal))
            n = n[..^localSuffix.Length].Trim();
        return n;
    }
}
