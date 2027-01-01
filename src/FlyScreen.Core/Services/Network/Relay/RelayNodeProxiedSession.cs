using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using FlyScreen.Models;
using FlyScreen.Services.Network.Wol;

namespace FlyScreen.Services.Network.Relay;

/// <summary>
/// 中继节点为某一布局对端维持的独立信令 WebSocket（用对端身份 hello，不复用本机 RelayClient）。
/// 入站 relay.open：拨该对端局域网 TCP，透明拼接字节管道。
/// </summary>
public sealed class RelayNodeProxiedSession : IAsyncDisposable
{
    private static readonly TimeSpan HandshakeTimeout = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan PingInterval = TimeSpan.FromSeconds(20);

    private readonly object _gate = new();
    private readonly SemaphoreSlim _sendLock = new(1, 1);
    private int _textSendWaiters;
    private int _audioBinaryWaiters;
    private int _mediaBinaryWaiters;
    private readonly ConcurrentDictionary<string, TaskCompletionSource<bool>> _readyWaits =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, byte> _accepting = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, ProxyPipe> _pipes = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, ConcurrentQueue<byte[]>> _earlyBinary =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, TaskCompletionSource<WolWakeResult>> _wakeWaits =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _serverCapabilities = new(StringComparer.OrdinalIgnoreCase);

    private CancellationTokenSource? _runCts;
    private Task? _runTask;
    private ClientWebSocket? _socket;
    private Func<CancellationToken, Task<TcpClient?>>? _peerDial;
    private volatile bool _registered;
    private volatile string _lastError = "";
    private int? _lastRttMs;
    private List<RelayDiscoveredDevice> _devices = [];
    /// <summary>被代注册对端的有线 MAC：写入 hello，目标睡眠后服务端仍能代发唤醒。</summary>
    private List<string> _wakeMacs = [];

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

    /// <summary>入站中继时拨被代注册对端的 TCP（局域网），勿拨本机监听。</summary>
    public void SetPeerDial(Func<CancellationToken, Task<TcpClient?>>? dial) => _peerDial = dial;

    /// <summary>该会话所在信令服务是否支持代发 WOL（welcome 宣告 wol.v1）。</summary>
    public bool SupportsWake
    {
        get
        {
            lock (_gate) return _serverCapabilities.Contains(RelayCapabilities.WolV1);
        }
    }

    /// <summary>
    /// 用被代注册身份请信令服务代发 WOL：请求方没有直连 WS，只能由节点转这一手。
    /// </summary>
    public async Task<WolWakeResult> SendWakeAsync(
        string deviceId,
        IReadOnlyList<string>? macs,
        TimeSpan timeout,
        CancellationToken ct = default)
    {
        var socket = _socket;
        if (!_registered || socket is null || socket.State != WebSocketState.Open)
            return WolWakeResult.Fail("代注册会话未连接");
        if (!SupportsWake)
            return WolWakeResult.Fail("中继服务不支持远程唤醒（请升级中继到 wol.v1）");

        var requestId = Guid.NewGuid().ToString("N");
        var wait = new TaskCompletionSource<WolWakeResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        _wakeWaits[requestId] = wait;
        try
        {
            await SendAsync(socket, new RelayWireMessage
            {
                Type = RelayMessageTypes.WolRequest,
                RequestId = requestId,
                DeviceId = string.IsNullOrWhiteSpace(deviceId) ? null : deviceId.Trim(),
                Macs = macs is { Count: > 0 } ? macs.ToList() : null
            }, ct).ConfigureAwait(false);

            using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
            linked.CancelAfter(timeout <= TimeSpan.Zero ? TimeSpan.FromSeconds(10) : timeout);
            await using var reg = linked.Token.Register(() => wait.TrySetCanceled(linked.Token)).ConfigureAwait(false);
            try
            {
                return await wait.Task.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return WolWakeResult.Fail("中继唤醒回执超时");
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return WolWakeResult.Fail(ex.Message);
        }
        finally
        {
            _wakeWaits.TryRemove(requestId, out _);
        }
    }

    public async Task<RelayConnectResult> EnsureRegisteredAsync(
        string wsUrl,
        string roomKey,
        string machineName,
        string? platform,
        int tcpPort,
        List<RelayAddressCandidate>? candidates,
        ProxyNodeRefInfo? proxyNode,
        CancellationToken ct,
        IReadOnlyList<string>? wakeMacs = null)
    {
        if (string.IsNullOrWhiteSpace(wsUrl))
            return RelayConnectResult.Fail("地址为空");

        await StopAsync().ConfigureAwait(false);
        _lastError = "";
        _registered = false;
        _devices = [];
        _wakeMacs = Wol.WolSender.NormalizeMacs(wakeMacs);
        _runCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var token = _runCts.Token;
        _runTask = Task.Run(
            () => RunSessionAsync(wsUrl, roomKey, machineName, platform, tcpPort, candidates, proxyNode, token),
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
                    : [],
                Macs = d.Macs is { Count: > 0 } ? d.Macs.ToList() : []
            }).ToList();
            rtt = _lastRttMs;
        }

        return new RelayConnectResult(ok, message, rtt, list);
    }

    public async Task StopAsync()
    {
        FailPipes();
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
        string? platform,
        int tcpPort,
        List<RelayAddressCandidate>? candidates,
        ProxyNodeRefInfo? proxyNode,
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
                Platform = string.IsNullOrWhiteSpace(platform) ? null : platform,
                TcpPort = tcpPort > 0 ? tcpPort : null,
                Candidates = candidates is { Count: > 0 } ? candidates : null,
                WakeMacs = _wakeMacs.Count > 0 ? [.. _wakeMacs] : null,
                // 代注册标记：服务端据此允许「直连 + 代持」两条连接并存，并画出经节点访问的边
                ProxyNode = proxyNode,
                Roles = proxyNode is null
                    ? null
                    : new RelayRolesInfo
                    {
                        ServiceAddress = proxyNode.ServiceAddress,
                        ProxiedBy = proxyNode
                    }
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
            if (ReferenceEquals(_socket, null) == false)
                _socket = null;
            FailPipes();
        }
    }

    private async Task WaitRegisteredAsync(ClientWebSocket socket, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(HandshakeTimeout);
        while (!timeout.IsCancellationRequested)
        {
            var raw = await ReceiveRawAsync(socket, timeout.Token).ConfigureAwait(false);
            if (raw == null) throw new InvalidOperationException("连接已关闭");
            if (raw.Value.Type != WebSocketMessageType.Text) continue;
            var msg = DecodeJson(raw.Value.Data);
            if (msg == null) continue;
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
            var raw = await ReceiveRawAsync(socket, ct).ConfigureAwait(false);
            if (raw == null) break;
            if (raw.Value.Type == WebSocketMessageType.Binary)
            {
                DispatchBinary(raw.Value.Data);
                continue;
            }

            if (raw.Value.Type != WebSocketMessageType.Text || raw.Value.Data.Length == 0)
                continue;

            var msg = DecodeJson(raw.Value.Data);
            if (msg == null || string.IsNullOrWhiteSpace(msg.Type)) continue;

            switch (msg.Type.ToLowerInvariant())
            {
                case RelayMessageTypes.Devices:
                    ApplyDevices(msg.Devices);
                    break;
                case RelayMessageTypes.DeviceUpdated:
                    if (msg.Device != null)
                        ApplyDevicePatch(msg.Device);
                    break;
                case RelayMessageTypes.Signal:
                    if (string.Equals(msg.MsgType, "relay-request", StringComparison.OrdinalIgnoreCase)
                        && !string.IsNullOrWhiteSpace(msg.From)
                        && !string.IsNullOrWhiteSpace(msg.SessionId))
                    {
                        var from = msg.From!;
                        var sid = msg.SessionId!;
                        _ = Task.Run(() => AcceptIncomingRelayAsync(from, sid, ct), ct);
                    }

                    break;
                case RelayMessageTypes.RelayReady:
                    if (!string.IsNullOrWhiteSpace(msg.SessionId)
                        && _readyWaits.TryRemove(msg.SessionId, out var ready))
                        ready.TrySetResult(true);
                    break;
                case RelayMessageTypes.RelayPeerLeft:
                    if (!string.IsNullOrWhiteSpace(msg.SessionId)
                        && _pipes.TryGetValue(msg.SessionId, out var left))
                        ClosePipe(left, notify: false);
                    break;
                case RelayMessageTypes.WolResult:
                    if (!string.IsNullOrWhiteSpace(msg.RequestId)
                        && _wakeWaits.TryRemove(msg.RequestId, out var wake))
                    {
                        var wolSent = msg.Sent ?? 0;
                        wake.TrySetResult(msg.Ok == true && wolSent > 0
                            ? WolWakeResult.Success(
                                string.IsNullOrWhiteSpace(msg.Message) ? $"已由中继代发 {wolSent} 个魔术包" : msg.Message, wolSent)
                            : WolWakeResult.Fail(string.IsNullOrWhiteSpace(msg.Message)
                                ? "中继未能发出唤醒包"
                                : msg.Message));
                    }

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
                    if (!string.IsNullOrWhiteSpace(msg.SessionId)
                        && _readyWaits.TryRemove(msg.SessionId, out var failed))
                        failed.TrySetResult(false);
                    else
                        _lastError = string.IsNullOrWhiteSpace(msg.Message) ? msg.Code ?? "error" : msg.Message;
                    break;
            }
        }
    }

    private async Task AcceptIncomingRelayAsync(string fromDeviceId, string sessionId, CancellationToken ct)
    {
        if (!_accepting.TryAdd(sessionId, 0)) return;
        var wait = ArmReady(sessionId);
        TcpClient? peerTcp = null;
        try
        {
            var socket = _socket;
            if (socket == null || !_registered) return;

            var dial = _peerDial;
            var dialTask = dial != null
                ? DialPeerSafeAsync(dial, ct)
                : Task.FromResult<TcpClient?>(null);

            await SendAsync(socket, new RelayWireMessage
            {
                Type = RelayMessageTypes.RelayOpen,
                PeerId = fromDeviceId,
                SessionId = sessionId
            }, ct).ConfigureAwait(false);

            var ready = await WaitReadyAsync(wait, sessionId, TimeSpan.FromSeconds(12), ct).ConfigureAwait(false);
            peerTcp = await dialTask.ConfigureAwait(false);

            if (!ready)
            {
                try { peerTcp?.Dispose(); } catch { /* ignore */ }
                peerTcp = null;
                return;
            }

            if (peerTcp == null || !peerTcp.Connected)
            {
                try { peerTcp?.Dispose(); } catch { /* ignore */ }
                peerTcp = null;
                await SendCloseAsync(sessionId, ct).ConfigureAwait(false);
                return;
            }

            StartPipe(sessionId, peerTcp, ct);
            peerTcp = null;
        }
        catch (OperationCanceledException)
        {
            _readyWaits.TryRemove(sessionId, out _);
        }
        catch
        {
            _readyWaits.TryRemove(sessionId, out _);
        }
        finally
        {
            try { peerTcp?.Dispose(); } catch { /* ignore */ }
            _accepting.TryRemove(sessionId, out _);
        }
    }

    private static async Task<TcpClient?> DialPeerSafeAsync(
        Func<CancellationToken, Task<TcpClient?>> dial, CancellationToken ct)
    {
        try { return await dial(ct).ConfigureAwait(false); }
        catch { return null; }
    }

    private TaskCompletionSource<bool> ArmReady(string sessionId)
    {
        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _readyWaits[sessionId] = tcs;
        return tcs;
    }

    private async Task<bool> WaitReadyAsync(
        TaskCompletionSource<bool> wait, string sessionId, TimeSpan timeout, CancellationToken ct)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(timeout);
        try
        {
            var completed = await Task.WhenAny(wait.Task, Task.Delay(Timeout.Infinite, timeoutCts.Token))
                .ConfigureAwait(false);
            if (completed != wait.Task)
            {
                _readyWaits.TryRemove(sessionId, out _);
                return false;
            }

            return await wait.Task.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            _readyWaits.TryRemove(sessionId, out _);
            return false;
        }
    }

    private void StartPipe(string sessionId, TcpClient tcp, CancellationToken sessionCt)
    {
        if (!Guid.TryParseExact(sessionId, "N", out var guid))
        {
            try { tcp.Dispose(); } catch { /* ignore */ }
            return;
        }

        var pipeCts = CancellationTokenSource.CreateLinkedTokenSource(sessionCt);
        var pipe = new ProxyPipe(sessionId, guid, tcp, pipeCts);
        if (!_pipes.TryAdd(sessionId, pipe))
        {
            pipeCts.Dispose();
            try { tcp.Dispose(); } catch { /* ignore */ }
            return;
        }

        if (_earlyBinary.TryRemove(sessionId, out var early))
        {
            while (early.TryDequeue(out var chunk))
                pipe.Incoming.Writer.TryWrite(chunk);
        }

        _ = Task.Run(() => PumpPipeAsync(pipe));
    }

    private async Task PumpPipeAsync(ProxyPipe pipe)
    {
        var ct = pipe.Cts.Token;
        Task? readTask = null;
        Task? writeTask = null;
        try
        {
            var stream = pipe.Tcp.GetStream();
            readTask = Task.Run(async () =>
            {
                var buf = new byte[64 * 1024];
                while (!ct.IsCancellationRequested)
                {
                    var n = await stream.ReadAsync(buf, ct).ConfigureAwait(false);
                    if (n <= 0) break;
                    await SendBinaryAsync(pipe.SessionGuid, buf.AsMemory(0, n), ct).ConfigureAwait(false);
                }
            }, ct);

            writeTask = Task.Run(async () =>
            {
                await foreach (var chunk in pipe.Incoming.Reader.ReadAllAsync(ct).ConfigureAwait(false))
                    await stream.WriteAsync(chunk, ct).ConfigureAwait(false);
            }, ct);

            await Task.WhenAny(readTask, writeTask).ConfigureAwait(false);
            try { pipe.Cts.Cancel(); } catch { /* ignore */ }
            try { pipe.Incoming.Writer.TryComplete(); } catch { /* ignore */ }
            try { pipe.Tcp.Close(); } catch { /* ignore */ }
            await Task.WhenAll(ObservePipeSideAsync(readTask), ObservePipeSideAsync(writeTask))
                .ConfigureAwait(false);
        }
        catch
        {
            // closed
        }
        finally
        {
            ClosePipe(pipe, notify: true);
        }
    }

    private static async Task ObservePipeSideAsync(Task task)
    {
        try
        {
            await task.ConfigureAwait(false);
        }
        catch (OperationCanceledException) { }
        catch (IOException) { }
        catch (ObjectDisposedException) { }
        catch (SocketException) { }
        catch (AggregateException ae)
        {
            ae.Handle(static ex =>
                ex is OperationCanceledException
                    or IOException
                    or ObjectDisposedException
                    or SocketException);
        }
        catch
        {
            // 灌管结束噪声
        }
    }

    private void DispatchBinary(byte[] data)
    {
        if (data.Length < 17 || data[0] != 0x01) return;
        Guid guid;
        try { guid = new Guid(data.AsSpan(1, 16)); }
        catch { return; }

        var sid = guid.ToString("N");
        var payload = new byte[data.Length - 17];
        Buffer.BlockCopy(data, 17, payload, 0, payload.Length);

        if (_pipes.TryGetValue(sid, out var pipe))
        {
            pipe.Incoming.Writer.TryWrite(payload);
            return;
        }

        var q = _earlyBinary.GetOrAdd(sid, _ => new ConcurrentQueue<byte[]>());
        if (q.Count < 64)
            q.Enqueue(payload);
    }

    private async Task SendBinaryAsync(Guid session, ReadOnlyMemory<byte> payload, CancellationToken ct)
    {
        var socket = _socket;
        if (socket == null || socket.State != WebSocketState.Open) return;
        var frame = new byte[17 + payload.Length];
        frame[0] = 0x01;
        session.TryWriteBytes(frame.AsSpan(1, 16));
        payload.Span.CopyTo(frame.AsSpan(17));
        var audio = payload.Length > 0 && AudioMessageTypes.IsAudio((MessageType)payload.Span[0]);
        var video = payload.Length > 0 && MediaMessageTypes.IsMedia((MessageType)payload.Span[0]);
        if (audio)
            Interlocked.Increment(ref _audioBinaryWaiters);
        else if (video)
            Interlocked.Increment(ref _mediaBinaryWaiters);
        try
        {
            while (true)
            {
                while (ShouldYieldRelaySend(audio, video))
                    await Task.Delay(1, ct).ConfigureAwait(false);

                await _sendLock.WaitAsync(ct).ConfigureAwait(false);
                if (ShouldYieldRelaySend(audio, video))
                {
                    _sendLock.Release();
                    continue;
                }

                try
                {
                    if (socket.State != WebSocketState.Open) return;
                    await socket.SendAsync(frame, WebSocketMessageType.Binary, true, ct).ConfigureAwait(false);
                    return;
                }
                finally
                {
                    _sendLock.Release();
                }
            }
        }
        finally
        {
            if (audio)
                Interlocked.Decrement(ref _audioBinaryWaiters);
            else if (video)
                Interlocked.Decrement(ref _mediaBinaryWaiters);
        }
    }

    /// <summary>信令优先，其次声音，再画面，最后其余二进制。</summary>
    private bool ShouldYieldRelaySend(bool audio, bool video)
    {
        if (Volatile.Read(ref _textSendWaiters) > 0) return true;
        if (!audio && Volatile.Read(ref _audioBinaryWaiters) > 0) return true;
        if (!audio && !video && Volatile.Read(ref _mediaBinaryWaiters) > 0) return true;
        return false;
    }

    private async Task SendCloseAsync(string sessionId, CancellationToken ct)
    {
        var socket = _socket;
        if (socket == null) return;
        try
        {
            await SendAsync(socket, new RelayWireMessage
            {
                Type = RelayMessageTypes.RelayClose,
                SessionId = sessionId
            }, ct).ConfigureAwait(false);
        }
        catch
        {
            // closed
        }
    }

    private void ClosePipe(ProxyPipe pipe, bool notify)
    {
        if (!_pipes.TryRemove(pipe.SessionId, out _)) return;
        _earlyBinary.TryRemove(pipe.SessionId, out _);
        try { pipe.Incoming.Writer.TryComplete(); } catch { /* ignore */ }
        try { pipe.Tcp.Close(); } catch { /* ignore */ }
        try { pipe.Cts.Cancel(); } catch { /* ignore */ }
        if (notify)
            _ = SendCloseAsync(pipe.SessionId, CancellationToken.None);
    }

    private void FailPipes()
    {
        foreach (var kv in _readyWaits.ToArray())
        {
            if (_readyWaits.TryRemove(kv.Key, out var wait))
                wait.TrySetResult(false);
        }

        foreach (var pipe in _pipes.Values.ToArray())
            ClosePipe(pipe, notify: false);

        foreach (var key in _earlyBinary.Keys.ToArray())
            _earlyBinary.TryRemove(key, out _);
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

    private async Task ReceiveWelcomeAsync(ClientWebSocket socket, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(HandshakeTimeout);
        var raw = await ReceiveRawAsync(socket, timeout.Token).ConfigureAwait(false);
        var msg = raw is { Type: WebSocketMessageType.Text } ? DecodeJson(raw.Value.Data) : null;
        if (!string.Equals(msg?.Type, RelayMessageTypes.Welcome, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("未收到 welcome");

        lock (_gate)
        {
            _serverCapabilities.Clear();
            foreach (var cap in msg!.Capabilities ?? [])
            {
                if (!string.IsNullOrWhiteSpace(cap)) _serverCapabilities.Add(cap.Trim());
            }
        }
    }

    private async Task SendAsync(ClientWebSocket socket, RelayWireMessage msg, CancellationToken ct)
    {
        var json = JsonSerializer.Serialize(msg, RelayWire.JsonOptions);
        var bytes = Encoding.UTF8.GetBytes(json);
        Interlocked.Increment(ref _textSendWaiters);
        try
        {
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
        finally
        {
            Interlocked.Decrement(ref _textSendWaiters);
        }
    }

    private static async Task<(WebSocketMessageType Type, byte[] Data)?> ReceiveRawAsync(
        ClientWebSocket socket, CancellationToken ct)
    {
        using var ms = new MemoryStream();
        var buffer = new byte[64 * 1024];
        var type = WebSocketMessageType.Text;
        while (true)
        {
            var result = await socket.ReceiveAsync(buffer, ct).ConfigureAwait(false);
            if (result.MessageType == WebSocketMessageType.Close)
                return null;
            type = result.MessageType;
            if (result.Count > 0)
                ms.Write(buffer, 0, result.Count);
            if (result.EndOfMessage)
                break;
            if (ms.Length > 2_000_000)
                throw new InvalidOperationException("消息过大");
        }

        return (type, ms.ToArray());
    }

    private static RelayWireMessage? DecodeJson(byte[] data)
    {
        try
        {
            return JsonSerializer.Deserialize<RelayWireMessage>(
                Encoding.UTF8.GetString(data), RelayWire.JsonOptions);
        }
        catch
        {
            return null;
        }
    }

    private sealed class ProxyPipe
    {
        public ProxyPipe(string sessionId, Guid sessionGuid, TcpClient tcp, CancellationTokenSource cts)
        {
            SessionId = sessionId;
            SessionGuid = sessionGuid;
            Tcp = tcp;
            Cts = cts;
        }

        public string SessionId { get; }
        public Guid SessionGuid { get; }
        public TcpClient Tcp { get; }
        public CancellationTokenSource Cts { get; }
        public Channel<byte[]> Incoming { get; } = Channel.CreateUnbounded<byte[]>(new UnboundedChannelOptions
        {
            SingleReader = true,
            SingleWriter = true
        });
    }
}
