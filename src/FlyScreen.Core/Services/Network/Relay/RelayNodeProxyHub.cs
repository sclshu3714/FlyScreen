using System.Collections.Concurrent;
using System.Diagnostics;
using FlyScreen.Models;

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
        string platform,
        int tcpPort,
        List<RelayAddressCandidate>? candidates,
        string clientEndpointId,
        Func<CancellationToken, Task<System.Net.Sockets.TcpClient?>>? peerDial,
        CancellationToken ct)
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
        var result = await session.EnsureRegisteredAsync(
            wsUrl, roomKey, machineName, platform, tcpPort, candidates, ct).ConfigureAwait(false);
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
                .ToList()
        }).ToList();
}
