using System.Diagnostics;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using FlyScreen.Models;

namespace FlyScreen.Services.Network.Relay;

/// <summary>
/// 中继节点为某一布局对端维持的独立信令 WebSocket（用对端身份 hello，不复用本机 RelayClient）。
/// </summary>
public sealed class RelayNodeProxiedSession : IAsyncDisposable
{
    private static readonly TimeSpan HandshakeTimeout = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan PingInterval = TimeSpan.FromSeconds(20);

    private readonly object _gate = new();
    private readonly SemaphoreSlim _sendLock = new(1, 1);
    private CancellationTokenSource? _runCts;
    private Task? _runTask;
    private ClientWebSocket? _socket;
    private volatile bool _registered;
    private volatile string _lastError = "";
    private int? _lastRttMs;
    private List<RelayDiscoveredDevice> _devices = [];

    public string PeerName { get; }
    public string ServiceAddress { get; }
    public string DeviceId { get; }
    /// <summary>请求方连接配置行 Id，用于推送房间设备列表回执。</summary>
    public string ClientEndpointId { get; set; } = "";
    public bool IsRegistered => _registered;

    public event Action<RelayNodeProxiedSession>? DevicesChanged;

    public RelayNodeProxiedSession(string peerName, string serviceAddress, string deviceId)
    {
        PeerName = peerName;
        ServiceAddress = serviceAddress;
        DeviceId = deviceId;
    }

    public async Task<RelayConnectResult> EnsureRegisteredAsync(
        string wsUrl,
        string roomKey,
        string machineName,
        string platform,
        int tcpPort,
        List<RelayAddressCandidate>? candidates,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(wsUrl))
            return RelayConnectResult.Fail("地址为空");

        await StopAsync().ConfigureAwait(false);
        _lastError = "";
        _registered = false;
        _devices = [];
        _runCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var token = _runCts.Token;
        _runTask = Task.Run(
            () => RunSessionAsync(wsUrl, roomKey, machineName, platform, tcpPort, candidates, token),
            token);

        var sw = Stopwatch.StartNew();
        while (sw.Elapsed < HandshakeTimeout)
        {
            ct.ThrowIfCancellationRequested();
            if (_registered)
                return Snapshot(true, "已注册");
            if (!string.IsNullOrWhiteSpace(_lastError))
                return Snapshot(false, _lastError);
            await Task.Delay(100, ct).ConfigureAwait(false);
        }

        return _registered
            ? Snapshot(true, "已注册")
            : Snapshot(false, string.IsNullOrWhiteSpace(_lastError) ? "注册超时" : _lastError);
    }

    public RelayConnectResult Snapshot(bool ok, string message)
    {
        List<RelayDiscoveredDevice> list;
        int? rtt;
        lock (_gate)
        {
            list = _devices.Select(d => new RelayDiscoveredDevice
            {
                Id = d.Id,
                Name = d.Name,
                Online = d.Online,
                RttMs = d.RttMs,
                TcpPort = d.TcpPort,
                RemoteAddress = d.RemoteAddress,
                CandidateAddresses = d.CandidateAddresses is { Count: > 0 }
                    ? d.CandidateAddresses.ToList()
                    : []
            }).ToList();
            rtt = _lastRttMs;
        }

        return new RelayConnectResult(ok, message, rtt, list);
    }

    public async Task StopAsync()
    {
        var cts = _runCts;
        _runCts = null;
        if (cts != null)
        {
            try { cts.Cancel(); } catch { /* ignore */ }
            cts.Dispose();
        }

        var task = _runTask;
        _runTask = null;
        if (task != null)
        {
            try { await task.ConfigureAwait(false); }
            catch { /* ignore */ }
        }

        _registered = false;
        _socket = null;
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync().ConfigureAwait(false);
        _sendLock.Dispose();
    }

    private async Task RunSessionAsync(
        string wsUrl,
        string roomKey,
        string machineName,
        string platform,
        int tcpPort,
        List<RelayAddressCandidate>? candidates,
        CancellationToken ct)
    {
        try
        {
            using var socket = new ClientWebSocket();
            socket.Options.KeepAliveInterval = TimeSpan.FromSeconds(30);
            await socket.ConnectAsync(new Uri(wsUrl), ct).ConfigureAwait(false);
            _socket = socket;
            _lastError = "";

            await ReceiveWelcomeAsync(socket, ct).ConfigureAwait(false);

            var hello = new RelayWireMessage
            {
                Type = RelayMessageTypes.Hello,
                DeviceId = DeviceId,
                Name = machineName,
                RoomKey = roomKey,
                Platform = platform,
                TcpPort = tcpPort > 0 ? tcpPort : null,
                Candidates = candidates is { Count: > 0 } ? candidates : null
            };
            await SendAsync(socket, hello, ct).ConfigureAwait(false);
            await WaitRegisteredAsync(socket, ct).ConfigureAwait(false);
            _registered = true;
            _lastError = "";

            if (candidates is { Count: > 0 })
            {
                await SendAsync(socket, new RelayWireMessage
                {
                    Type = RelayMessageTypes.Candidates,
                    Candidates = candidates
                }, ct).ConfigureAwait(false);
            }

            using var sessionCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            var pingTask = PingLoopAsync(socket, sessionCts.Token);
            try
            {
                await ReceiveLoopAsync(socket, sessionCts.Token).ConfigureAwait(false);
            }
            finally
            {
                sessionCts.Cancel();
                try { await pingTask.ConfigureAwait(false); } catch { /* ignore */ }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // stop
        }
        catch (Exception ex)
        {
            _lastError = ex.Message;
        }
        finally
        {
            _registered = false;
            _socket = null;
        }
    }

    private async Task WaitRegisteredAsync(ClientWebSocket socket, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(HandshakeTimeout);
        while (!timeout.IsCancellationRequested)
        {
            var msg = await ReceiveJsonAsync(socket, timeout.Token).ConfigureAwait(false);
            if (msg == null) throw new InvalidOperationException("连接已关闭");
            if (string.Equals(msg.Type, RelayMessageTypes.Error, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException(string.IsNullOrWhiteSpace(msg.Message) ? msg.Code ?? "error" : msg.Message);
            if (string.Equals(msg.Type, RelayMessageTypes.Registered, StringComparison.OrdinalIgnoreCase))
            {
                if (msg.Devices is { Count: > 0 })
                    ApplyDevices(msg.Devices);
                return;
            }

            if (string.Equals(msg.Type, RelayMessageTypes.Devices, StringComparison.OrdinalIgnoreCase))
                ApplyDevices(msg.Devices);
        }

        throw new OperationCanceledException();
    }

    private async Task ReceiveLoopAsync(ClientWebSocket socket, CancellationToken ct)
    {
        while (socket.State == WebSocketState.Open && !ct.IsCancellationRequested)
        {
            var msg = await ReceiveJsonAsync(socket, ct).ConfigureAwait(false);
            if (msg == null) break;
            if (string.IsNullOrWhiteSpace(msg.Type)) continue;
            switch (msg.Type.ToLowerInvariant())
            {
                case RelayMessageTypes.Devices:
                    ApplyDevices(msg.Devices);
                    break;
                case RelayMessageTypes.DeviceUpdated:
                    if (msg.Device != null)
                        ApplyDevicePatch(msg.Device);
                    break;
                case RelayMessageTypes.Pong:
                    if (msg.Ts is long sent)
                    {
                        var rtt = (int)Math.Clamp(
                            DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - sent, 0, 60_000);
                        _lastRttMs = rtt;
                    }
                    break;
                case RelayMessageTypes.Error:
                    _lastError = string.IsNullOrWhiteSpace(msg.Message) ? msg.Code ?? "error" : msg.Message;
                    return;
            }
        }
    }

    private async Task PingLoopAsync(ClientWebSocket socket, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested && socket.State == WebSocketState.Open)
        {
            try
            {
                await Task.Delay(PingInterval, ct).ConfigureAwait(false);
                if (socket.State != WebSocketState.Open) break;
                var ts = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                await SendAsync(socket, new RelayWireMessage { Type = RelayMessageTypes.Ping, Ts = ts }, ct)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException) { break; }
            catch (WebSocketException) { break; }
        }
    }

    private void ApplyDevices(List<RelayDeviceDto>? dtos)
    {
        if (dtos == null) return;
        // 代注册会话在中继节点上跑：禁止按节点本机网段过滤，否则会把请求方该看到的跨网设备滤光。
        // 「同局域网不进服务清单」只在请求方写入 DiscoveredDevices 时做。
        var filtered = dtos
            .Where(d => !string.IsNullOrWhiteSpace(d.Name))
            .Where(d => !string.Equals(d.Id, DeviceId, StringComparison.OrdinalIgnoreCase))
            .Select(RelayClient.ToDiscoveredDevice)
            .OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        lock (_gate)
            _devices = filtered;
        NotifyDevicesChanged();
    }

    private void ApplyDevicePatch(RelayDeviceDto dto)
    {
        if (string.Equals(dto.Id, DeviceId, StringComparison.OrdinalIgnoreCase)) return;
        lock (_gate)
        {
            var idx = _devices.FindIndex(d => string.Equals(d.Id, dto.Id, StringComparison.OrdinalIgnoreCase));
            if (!dto.Online)
            {
                if (idx >= 0) _devices.RemoveAt(idx);
            }
            else if (idx >= 0)
            {
                _devices[idx] = RelayClient.ToDiscoveredDevice(dto);
            }
            else if (!string.IsNullOrWhiteSpace(dto.Name))
            {
                _devices.Add(RelayClient.ToDiscoveredDevice(dto));
                _devices.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
            }
        }

        NotifyDevicesChanged();
    }

    private void NotifyDevicesChanged()
    {
        if (!_registered) return;
        try { DevicesChanged?.Invoke(this); }
        catch { /* ignore */ }
    }

    private static async Task ReceiveWelcomeAsync(ClientWebSocket socket, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(HandshakeTimeout);
        var msg = await ReceiveJsonAsync(socket, timeout.Token).ConfigureAwait(false);
        if (!string.Equals(msg?.Type, RelayMessageTypes.Welcome, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("未收到 welcome");
    }

    private async Task SendAsync(ClientWebSocket socket, RelayWireMessage msg, CancellationToken ct)
    {
        var json = JsonSerializer.Serialize(msg, RelayWire.JsonOptions);
        var bytes = Encoding.UTF8.GetBytes(json);
        await _sendLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (socket.State != WebSocketState.Open) return;
            await socket.SendAsync(bytes, WebSocketMessageType.Text, true, ct).ConfigureAwait(false);
        }
        finally
        {
            _sendLock.Release();
        }
    }

    private static async Task<RelayWireMessage?> ReceiveJsonAsync(ClientWebSocket socket, CancellationToken ct)
    {
        var buffer = new byte[64 * 1024];
        using var ms = new MemoryStream();
        while (true)
        {
            var result = await socket.ReceiveAsync(buffer, ct).ConfigureAwait(false);
            if (result.MessageType == WebSocketMessageType.Close)
                return null;
            if (result.MessageType != WebSocketMessageType.Text)
            {
                // 代注册会话暂不处理二进制中继帧
                if (result.EndOfMessage && ms.Length == 0)
                    continue;
                ms.SetLength(0);
                continue;
            }

            ms.Write(buffer, 0, result.Count);
            if (!result.EndOfMessage) continue;
            var json = Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length);
            ms.SetLength(0);
            try
            {
                return JsonSerializer.Deserialize<RelayWireMessage>(json, RelayWire.JsonOptions);
            }
            catch
            {
                return null;
            }
        }
    }
}
