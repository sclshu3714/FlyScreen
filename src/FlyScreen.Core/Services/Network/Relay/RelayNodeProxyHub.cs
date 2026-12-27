using System.Collections.Concurrent;
using System.Diagnostics;
using FlyScreen.Models;
using FlyScreen.Services.Network.Wol;

namespace FlyScreen.Services.Network.Relay;

/// <summary>中继节点侧：按对端机名维持代注册会话。</summary>
public sealed class RelayNodeProxyHub : IAsyncDisposable
{
    private readonly ConcurrentDictionary<string, RelayNodeProxiedSession> _sessions =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>代注册会话房间设备列表变化（peerName, clientEndpointId, snapshot）。</summary>
    public event Action<string, string, RelayConnectResult>? PeerDevicesChanged;

    public async Task<RelayConnectResult> EnsureForPeerAsync(
        string peerName,
        string serviceAddress,
        string deviceId,
        string roomKey,
        string machineName,
        string? platform,
        int tcpPort,
        List<RelayAddressCandidate>? candidates,
        string clientEndpointId,
        string proxyNodeId,
        string proxyNodeName,
        Func<CancellationToken, Task<System.Net.Sockets.TcpClient?>>? peerDial,
        CancellationToken ct,
        IReadOnlyList<string>? wakeMacs = null)
    {
        peerName = (peerName ?? "").Trim();
        serviceAddress = (serviceAddress ?? "").Trim();
        deviceId = (deviceId ?? "").Trim();
        if (peerName.Length == 0 || serviceAddress.Length == 0 || deviceId.Length == 0)
            return RelayConnectResult.Fail("代注册参数不完整");

        var wsUrl = RelayClient.NormalizeWebSocketUrl(serviceAddress, RelayClient.DefaultEdgePort);
        if (string.IsNullOrWhiteSpace(wsUrl))
            return RelayConnectResult.Fail("无法解析中转 WebSocket 地址");

        var key = SessionKey(peerName, serviceAddress);
        // 同对端同服务已在线：复用会话，避免反复拆 WS 导致入站中继隧道超时
        if (_sessions.TryGetValue(key, out var existing)
            && existing.IsRegistered
            && string.Equals(existing.DeviceId, deviceId, StringComparison.OrdinalIgnoreCase))
        {
            existing.ClientEndpointId = (clientEndpointId ?? "").Trim();
            existing.SetPeerDial(peerDial);
            return existing.Snapshot(true, "已注册");
        }

        if (_sessions.TryRemove(key, out var old))
        {
            old.DevicesChanged -= OnSessionDevicesChanged;
            try { await old.DisposeAsync().ConfigureAwait(false); }
            catch { /* ignore */ }
        }

        var session = new RelayNodeProxiedSession(peerName, serviceAddress, deviceId)
        {
            ClientEndpointId = (clientEndpointId ?? "").Trim()
        };
        session.SetPeerDial(peerDial);
        session.DevicesChanged += OnSessionDevicesChanged;
        _sessions[key] = session;

        var sw = Stopwatch.StartNew();
        var proxyNode = proxyNodeId.Trim().Length == 0
            ? null
            : new ProxyNodeRefInfo
            {
                DeviceId = proxyNodeId.Trim(),
                Name = string.IsNullOrWhiteSpace(proxyNodeName) ? null : proxyNodeName.Trim(),
                ServiceAddress = serviceAddress
            };
        var result = await session.EnsureRegisteredAsync(
            wsUrl, roomKey, machineName, platform, tcpPort, candidates, proxyNode, ct, wakeMacs).ConfigureAwait(false);
        if (!result.Ok)
        {
            if (_sessions.TryRemove(key, out var failed) && ReferenceEquals(failed, session))
            {
                session.DevicesChanged -= OnSessionDevicesChanged;
                try { await session.DisposeAsync().ConfigureAwait(false); }
                catch { /* ignore */ }
            }

            return result;
        }

        var rtt = result.RttMs ?? (int)Math.Clamp(sw.ElapsedMilliseconds, 0, 60_000);
        return new RelayConnectResult(true, result.Message, rtt, result.Devices);
    }

    public async Task ReleasePeerAsync(string peerName)
    {
        peerName = (peerName ?? "").Trim();
        if (peerName.Length == 0) return;

        foreach (var kv in _sessions.ToArray())
        {
            if (!string.Equals(kv.Value.PeerName, peerName, StringComparison.OrdinalIgnoreCase))
                continue;
            if (!_sessions.TryRemove(kv.Key, out var session)) continue;
            session.DevicesChanged -= OnSessionDevicesChanged;
            try { await session.DisposeAsync().ConfigureAwait(false); }
            catch { /* ignore */ }
        }
    }

    /// <summary>释放某信令服务上的全部代注册，并返回需通知的对端（PeerName, ClientEndpointId）。</summary>
    public async Task<IReadOnlyList<(string PeerName, string ClientEndpointId)>> ReleaseForServiceAsync(
        string serviceAddress)
    {
        var notified = new List<(string, string)>();
        foreach (var kv in _sessions.ToArray())
        {
            if (!SameServiceAddress(kv.Value.ServiceAddress, serviceAddress))
                continue;
            if (!_sessions.TryRemove(kv.Key, out var session)) continue;
            session.DevicesChanged -= OnSessionDevicesChanged;
            var peer = session.PeerName;
            var endpointId = session.ClientEndpointId;
            try { await session.DisposeAsync().ConfigureAwait(false); }
            catch { /* ignore */ }
            if (!string.IsNullOrWhiteSpace(peer) && !string.IsNullOrWhiteSpace(endpointId))
                notified.Add((peer, endpointId));
        }

        return notified;
    }

    public async Task ReleaseAllAsync()
    {
        foreach (var kv in _sessions.ToArray())
        {
            if (!_sessions.TryRemove(kv.Key, out var session)) continue;
            session.DevicesChanged -= OnSessionDevicesChanged;
            try { await session.DisposeAsync().ConfigureAwait(false); }
            catch { /* ignore */ }
        }
    }

    public ValueTask DisposeAsync() => new(ReleaseAllAsync());

    private void OnSessionDevicesChanged(RelayNodeProxiedSession session)
    {
        if (string.IsNullOrWhiteSpace(session.PeerName)
            || string.IsNullOrWhiteSpace(session.ClientEndpointId))
            return;
        try
        {
            PeerDevicesChanged?.Invoke(
                session.PeerName,
                session.ClientEndpointId,
                session.Snapshot(true, "已注册"));
        }
        catch
        {
            // ignore
        }
    }

    private static string SessionKey(string peerName, string serviceAddress)
    {
        var url = RelayClient.NormalizeWebSocketUrl(serviceAddress, RelayClient.DefaultEdgePort);
        return peerName.Trim() + "|" + (url.Length > 0 ? url : serviceAddress.Trim());
    }

    public static bool SameServiceAddress(string? a, string? b)
    {
        var ua = RelayClient.NormalizeWebSocketUrl(a ?? "", RelayClient.DefaultEdgePort);
        var ub = RelayClient.NormalizeWebSocketUrl(b ?? "", RelayClient.DefaultEdgePort);
        if (ua.Length == 0 || ub.Length == 0)
            return string.Equals((a ?? "").Trim(), (b ?? "").Trim(), StringComparison.OrdinalIgnoreCase);
        return string.Equals(ua, ub, StringComparison.OrdinalIgnoreCase);
    }

    public static List<RelayDeviceDto> ToWireDevices(IReadOnlyList<RelayDiscoveredDevice> devices)
        => devices.Select(d => new RelayDeviceDto
        {
            Id = d.Id,
            Name = d.Name,
            Online = d.Online,
            TcpPort = d.TcpPort,
            RemoteAddress = d.RemoteAddress,
            Candidates = d.CandidateAddresses
                .Select(a => new RelayAddressCandidate { Kind = "host", Address = a })
                .ToList(),
            // MAC 必须一起回传：请求方没有直连 WS，唤醒包的目标地址只能从这里拿
            Macs = d.Macs is { Count: > 0 } ? d.Macs.ToList() : null
        }).ToList();

    /// <summary>
    /// 节点代发 WOL：请求方经此会话（被代注册身份）请信令服务在本机广播域发魔术包。
    /// </summary>
    public async Task<WolWakeResult> WakeForPeerAsync(
        string peerName,
        string serviceAddress,
        string deviceId,
        IReadOnlyList<string>? macs,
        TimeSpan timeout,
        CancellationToken ct = default)
    {
        peerName = (peerName ?? "").Trim();
        serviceAddress = (serviceAddress ?? "").Trim();
        if (peerName.Length == 0 || serviceAddress.Length == 0)
            return WolWakeResult.Fail("缺少代注册对端或服务地址");

        var key = SessionKey(peerName, serviceAddress);
        if (!_sessions.TryGetValue(key, out var session) || !session.IsRegistered)
            return WolWakeResult.Fail($"中继节点上没有「{peerName}」的代注册会话");

        return await session.SendWakeAsync(deviceId, macs, timeout, ct).ConfigureAwait(false);
    }
}
