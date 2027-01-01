using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using FlyScreen.Models;
using FlyScreen.Services.Network.Topology;
using FlyScreen.Services.Network.Wol;

namespace FlyScreen.Services.Network.Relay;

/// <summary>单个中转入口的长连接：hello 注册、保活、设备列表推送。</summary>
public sealed class RelayClient : IAsyncDisposable
{
    private static readonly TimeSpan HandshakeTimeout = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan PingInterval = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan BaseReconnectDelay = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan MaxReconnectDelay = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan TopologyInterval = TimeSpan.FromSeconds(30);

    private readonly string _endpointId;
    private readonly SemaphoreSlim _ensureLock = new(1, 1);
    private readonly object _stateGate = new();

    private CancellationTokenSource? _runCts;
    private Task? _runTask;
    private string _wsUrl = "";
    private string _roomKey = "default";
    private string _deviceId = "";
    private int _tcpPort = 15155;
    private string _localDeviceId = "";
    /// <summary>本次 WebSocket 建连实际使用的本机 IPv4；注册候选以它为首。</summary>
    private string _registerLocalIp = "";
    /// <summary>服务端 welcome 宣告的能力；旧服务为空。</summary>
    private readonly HashSet<string> _serverCapabilities = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>拓扑上报唤醒（网络变化时立即补一帧，避免等满 30s）。</summary>
    private readonly SemaphoreSlim _topologyKick = new(0, 1);
    private int _topologySeq;
    private List<RelayAddressCandidate> _sentCandidates = [];
    /// <summary>welcome 下发的 STUN 提示；旧服务为 null。</summary>
    private RelayStunHint? _stunHint;
    /// <summary>STUN 探测到的反射地址缓存（地址 + 当时的发布端口 + 探测时间）。</summary>
    private (string Address, int TcpPort, DateTime At)? _stunMapped;

    private volatile bool _registered;
    private volatile string _lastError = "";
    private int? _lastRttMs;
    private List<RelayDiscoveredDevice> _devices = [];
    private Func<CancellationToken, Task<TcpClient?>>? _localAcceptDial;
    private readonly SemaphoreSlim _sendLock = new(1, 1);
    private int _textSendWaiters;
    private int _audioBinaryWaiters;
    private int _mediaBinaryWaiters;
    private ClientWebSocket? _socket;
    private readonly ConcurrentDictionary<string, List<RelayAddressCandidate>> _candidates = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, RelayPipe> _pipes = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, TaskCompletionSource<WolWakeResult>> _wakeWaits =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, TaskCompletionSource<bool>> _readyWaits = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, byte> _accepting = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>对端 StartPipe 前已到达的中继帧（局域网中继 RTT 常短于本机 Accept）。</summary>
    private readonly ConcurrentDictionary<string, ConcurrentQueue<byte[]>> _earlyBinary =
        new(StringComparer.OrdinalIgnoreCase);

    public string EndpointId => _endpointId;

    public event Action<string, IReadOnlyList<RelayDiscoveredDevice>, int?>? DevicesChanged;

    public RelayClient(string endpointId) => _endpointId = endpointId;

    public bool IsConnected => _registered;

    /// <summary>信令服务是否支持代发 WOL（welcome 宣告 wol.v1）。</summary>
    public bool SupportsWake
    {
        get
        {
            lock (_stateGate) return _serverCapabilities.Contains(RelayCapabilities.WolV1);
        }
    }

    public void SetLocalAcceptDial(Func<CancellationToken, Task<TcpClient?>>? dial) => _localAcceptDial = dial;

    public bool TryGetDeviceByName(string name, out RelayDiscoveredDevice? device)
    {
        device = null;
        var key = (name ?? "").Trim();
        if (key.Length == 0) return false;
        List<RelayDiscoveredDevice> list;
        lock (_stateGate)
            list = _devices.ToList();
        device = list.FirstOrDefault(d => string.Equals(d.Name, key, StringComparison.OrdinalIgnoreCase));
        return device != null;
    }

    /// <summary>信令登记的 P2P 候选（host / ipv6 / srflx），不含中继入口本身。</summary>
    public IReadOnlyList<(string Ip, int Port)> ListP2PTargets(string deviceId)
    {
        var list = new List<(string Ip, int Port)>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        RelayDiscoveredDevice? device;
        RelayAddressCandidate[] candidateSnap;
        lock (_stateGate)
        {
            device = _devices.FirstOrDefault(d => string.Equals(d.Id, deviceId, StringComparison.OrdinalIgnoreCase));
            // 与 MapDevice 写 _candidates 同锁，避免 ToArray 时列表被替换/改写
            candidateSnap = _candidates.TryGetValue(deviceId, out var candidates) && candidates is { Count: > 0 }
                ? candidates.ToArray()
                : [];
        }
        var fallbackPort = device?.TcpPort is int tcp && tcp is > 0 and <= 65535 ? tcp : 0;

        void Add(IPAddress ip, int port)
        {
            if (port is <= 0 or > 65535) return;
            if (IPAddress.IsLoopback(ip)) return;
            if (port == DefaultEdgePort) return;
            var key = $"{ip}:{port}";
            if (!seen.Add(key)) return;
            list.Add((ip.ToString(), port));
        }

        var ranked = new List<(int Rank, IPAddress Ip, int Port)>();
        foreach (var c in candidateSnap)
        {
            if (string.Equals(c.Kind, "relay", StringComparison.OrdinalIgnoreCase)) continue;
            if (!TryParseEndpoint(c.Address, fallbackPort, out var ip, out var port)) continue;
            ranked.Add((RankKind(c.Kind, ip), ip, port));
        }

        if (fallbackPort > 0
            && !string.IsNullOrWhiteSpace(device?.RemoteAddress)
            && TryParseEndpoint(device.RemoteAddress, fallbackPort, out var remoteIp, out _)
            && !IsUnusableDisplayIp(remoteIp))
        {
            ranked.Add((RankKind("srflx", remoteIp), remoteIp, fallbackPort));
        }

        foreach (var item in ranked.OrderBy(x => x.Rank).ThenBy(x => x.Ip.ToString(), StringComparer.Ordinal))
            Add(item.Ip, item.Port);
        return list;
    }

    /// <summary>P2P 失败后打开中继，返回已接到字节管道上的本机 TcpClient（交给 PeerSession）。</summary>
    public async Task<TcpClient?> OpenOutboundTunnelAsync(string peerDeviceId, CancellationToken ct)
    {
        if (!_registered || _socket == null || string.IsNullOrWhiteSpace(peerDeviceId))
            return null;

        var sid = Guid.NewGuid().ToString("N");
        var wait = ArmReady(sid);
        try
        {
            await SendAsync(_socket, new RelayWireMessage
            {
                Type = RelayMessageTypes.RelayOpen,
                PeerId = peerDeviceId,
                SessionId = sid
            }, ct).ConfigureAwait(false);

            var ready = await WaitReadyAsync(wait, sid, TimeSpan.FromSeconds(12), ct).ConfigureAwait(false);
            if (!ready) return null;
            return await SpliceLoopbackAsync(sid, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            _readyWaits.TryRemove(sid, out _);
            return null;
        }
        catch
        {
            _readyWaits.TryRemove(sid, out _);
            return null;
        }
    }

    /// <summary>
    /// 请信令服务在其所在广播域代发 WOL：本机与目标跨网段、或目标已睡眠无法点对点时都走这条。
    /// 服务端缺 <c>wol.v1</c> 能力或未连上时直接返回失败文案，由调用方回退到本机广播。
    /// </summary>
    public async Task<WolWakeResult> SendWakeAsync(
        string deviceId,
        IReadOnlyList<string>? macs,
        TimeSpan timeout,
        CancellationToken ct = default)
    {
        var socket = _socket;
        if (!_registered || socket is null || socket.State != WebSocketState.Open)
            return WolWakeResult.Fail("中继未连接");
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

    public void Configure(string wsUrl, string roomKey, string deviceId, int tcpPort, string localRelayDeviceId)
    {
        lock (_stateGate)
        {
            _wsUrl = wsUrl;
            _roomKey = roomKey;
            _deviceId = deviceId;
            _tcpPort = tcpPort;
            _localDeviceId = localRelayDeviceId;
        }
    }

    public async Task<RelayConnectResult> EnsureAsync(CancellationToken ct)
    {
        string wsUrl;
        lock (_stateGate)
        {
            wsUrl = _wsUrl;
        }

        if (string.IsNullOrWhiteSpace(wsUrl))
            return RelayConnectResult.Fail("地址为空");

        await _ensureLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_registered)
                return SnapshotResult(true, RegisteredSummary());

            // 用户点 ⚡ / 改地址后必须清掉上次失败，并重启会话；否则 WaitForReady 会立刻返回陈旧错误。
            _lastError = "";
            await RestartRunnerAsync().ConfigureAwait(false);
            return await WaitForReadyAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            _ensureLock.Release();
        }
    }

    public async Task RebindRoomKeyAsync(string roomKey, string deviceId, int tcpPort, CancellationToken ct)
    {
        string wsUrl;
        lock (_stateGate) { wsUrl = _wsUrl; }
        Configure(wsUrl, roomKey, deviceId, tcpPort, deviceId);
        await StopSessionAsync().ConfigureAwait(false);
        _registered = false;
        _devices = [];
        StartRunnerIfNeeded();
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
        linked.CancelAfter(HandshakeTimeout);
        try { await WaitForReadyAsync(linked.Token).ConfigureAwait(false); }
        catch (OperationCanceledException) { /* best effort */ }
    }

    public void Stop()
    {
        _ = StopSessionAsync();
    }

    public RelayConnectResult SnapshotResult(bool ok, string message)
    {
        List<RelayDiscoveredDevice> list;
        int? rtt;
        lock (_stateGate)
        {
            list = _devices.Select(CloneDevice).ToList();
            rtt = _lastRttMs;
            if (!ok && string.IsNullOrWhiteSpace(message) && !string.IsNullOrWhiteSpace(_lastError))
                message = _lastError;
        }

        return new RelayConnectResult(ok, message, rtt, list);
    }

    public async ValueTask DisposeAsync()
    {
        await StopSessionAsync().ConfigureAwait(false);
        _ensureLock.Dispose();
    }

    private void StartRunnerIfNeeded()
    {
        if (_runTask is { IsCompleted: false }) return;
        StartRunner();
    }

    private void StartRunner()
    {
        _runCts?.Cancel();
        _runCts?.Dispose();
        _runCts = new CancellationTokenSource();
        var token = _runCts.Token;
        _runTask = Task.Run(() => RunLoopAsync(token), token);
    }

    private async Task RestartRunnerAsync()
    {
        await StopSessionAsync().ConfigureAwait(false);
        _lastError = "";
        StartRunner();
    }

    private async Task StopSessionAsync()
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
    }

    private async Task<RelayConnectResult> WaitForReadyAsync(CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        while (sw.Elapsed < HandshakeTimeout)
        {
            ct.ThrowIfCancellationRequested();
            if (_registered)
                return SnapshotResult(true, RegisteredSummary());
            // 仅在 Runner 已跑过一轮并留下错误时返回；启动瞬间的空窗继续等
            if (!string.IsNullOrWhiteSpace(_lastError) && _runTask != null)
                return SnapshotResult(false, _lastError);
            await Task.Delay(100, ct).ConfigureAwait(false);
        }

        if (_registered)
            return SnapshotResult(true, RegisteredSummary());

        return SnapshotResult(false, string.IsNullOrWhiteSpace(_lastError) ? "注册超时" : _lastError);
    }

    /// <summary>注册成功文案带房间号/设备号，便于对照中继看板确认这次注册真的落地了。</summary>
    private string RegisteredSummary()
    {
        lock (_stateGate)
            return $"已注册 · 房间 {_roomKey} · 设备 {_deviceId}";
    }

    private async Task RunLoopAsync(CancellationToken ct)
    {
        var attempt = 0;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await RunSessionAsync(ct).ConfigureAwait(false);
                attempt = 0;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                if (_registered)
                    AppLog.Warn($"中继会话断开 · {ex.Message}");
                _registered = false;
                _lastError = ex.Message;
            }

            attempt++;
            var delay = TimeSpan.FromMilliseconds(Math.Min(
                MaxReconnectDelay.TotalMilliseconds,
                BaseReconnectDelay.TotalMilliseconds * Math.Pow(2, Math.Min(attempt, 6))));
            try { await Task.Delay(delay, ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { break; }
        }
    }

    private async Task RunSessionAsync(CancellationToken ct)
    {
        string wsUrl, roomKey, deviceId, localId;
        int tcpPort;
        lock (_stateGate)
        {
            wsUrl = _wsUrl;
            roomKey = _roomKey;
            deviceId = _deviceId;
            tcpPort = _tcpPort;
            localId = _localDeviceId;
        }

        using var socket = new ClientWebSocket();
        socket.Options.KeepAliveInterval = TimeSpan.FromSeconds(30);
        try
        {
            var localIp = await ConnectCapturingLocalIpAsync(socket, wsUrl, ct).ConfigureAwait(false);
            lock (_stateGate) _registerLocalIp = localIp;
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException($"WebSocket 连接失败：{ex.Message}", ex);
        }

        _lastError = "";
        _registered = false;
        _socket = socket;
        try
        {
            await ReceiveWelcomeAsync(socket, ct).ConfigureAwait(false);

            var candidates = await CollectCandidatesAsync(tcpPort, ct).ConfigureAwait(false);
            var nics = NetworkTopologyCollector.CollectNics();
            var epochs = NetworkTopologyCollector.CollectLanEpochs();
            var wakeMacs = Wol.WolSelfCheck.LocalPhysicalMacs();
            var hello = new RelayWireMessage
            {
                Type = RelayMessageTypes.Hello,
                DeviceId = deviceId,
                Name = LocalPeerIdentity.MachineName,
                RoomKey = roomKey,
                Platform = LocalPeerIdentity.Platform,
                TcpPort = tcpPort > 0 ? tcpPort : null,
                Candidates = candidates.Count > 0 ? candidates : null,
                // topology.v1：注册即带静态网络身份，老服务忽略未知字段
                Nics = nics.Count > 0 ? nics : null,
                WakeMacs = wakeMacs.Count > 0 ? wakeMacs : null,
                LanEpochIds = epochs.Count > 0 ? epochs : null,
                Roles = NetworkTopologyCollector.CollectRoles()
            };
            await SendAsync(socket, hello, ct).ConfigureAwait(false);

            await WaitRegisteredAsync(socket, ct).ConfigureAwait(false);
            _registered = true;
            _lastError = "";
            AppLog.Info(
                $"中继注册成功 · 房间 {roomKey} · 设备 {deviceId} · {LocalPeerIdentity.MachineName}");
            // 候选仅在本次连接注册时上报（hello + 注册后一次），网卡变化由拓扑循环增量补发
            if (candidates.Count > 0)
            {
                lock (_stateGate) _sentCandidates = candidates;
                await SendAsync(socket, new RelayWireMessage
                {
                    Type = RelayMessageTypes.Candidates,
                    Candidates = candidates
                }, ct).ConfigureAwait(false);
            }

            bool supportsTopology;
            lock (_stateGate) supportsTopology = _serverCapabilities.Contains(RelayCapabilities.TopologyV1);
            if (supportsTopology)
                await SendTopologyReportAsync(socket, ct).ConfigureAwait(false);

            using var sessionCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            var pingTask = PingLoopAsync(socket, sessionCts.Token);
            var topologyTask = supportsTopology
                ? TopologyLoopAsync(socket, sessionCts.Token)
                : Task.CompletedTask;
            try
            {
                await ReceiveLoopAsync(socket, localId, sessionCts.Token).ConfigureAwait(false);
            }
            finally
            {
                sessionCts.Cancel();
                try { await pingTask.ConfigureAwait(false); } catch { /* ignore */ }
                try { await topologyTask.ConfigureAwait(false); } catch { /* ignore */ }
            }
        }
        finally
        {
            _registered = false;
            if (ReferenceEquals(_socket, socket))
                _socket = null;
            FailPipes();
        }
    }

    private async Task ReceiveWelcomeAsync(ClientWebSocket socket, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(HandshakeTimeout);
        var msg = await ReceiveJsonAsync(socket, timeout.Token).ConfigureAwait(false);
        if (!string.Equals(msg?.Type, RelayMessageTypes.Welcome, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("未收到 welcome");

        SignalingServerIdentity.RememberServerName(msg!.ServerName);

        lock (_stateGate)
        {
            SignalingServerIdentity.RememberServerHost(_wsUrl);
            _serverCapabilities.Clear();
            if (msg!.Capabilities is { Count: > 0 })
            {
                foreach (var cap in msg.Capabilities.Where(c => !string.IsNullOrWhiteSpace(c)))
                    _serverCapabilities.Add(cap.Trim());
            }

            // 有 STUN 提示就先占位，真正探测在收集候选时做（失败不影响注册）
            _stunHint = msg.Stun is { IsUsable: true } stun ? stun : null;
        }

        if (msg.ViewUrls is { Count: > 0 })
            FlyScreen.Services.ScreenExtend.BrowserProjectionRelayViews.Remember(msg.ViewUrls);
    }

    /// <summary>网络变化后立即补一帧拓扑（无需等满 30s 周期）。</summary>
    public void RequestTopologyFlush()
    {
        try
        {
            if (_topologyKick.CurrentCount == 0) _topologyKick.Release();
        }
        catch
        {
            // ignore
        }
    }

    private async Task TopologyLoopAsync(ClientWebSocket socket, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested && socket.State == WebSocketState.Open)
        {
            try
            {
                await _topologyKick.WaitAsync(TopologyInterval, ct).ConfigureAwait(false);
                if (socket.State != WebSocketState.Open) break;
                await RefreshCandidatesIfChangedAsync(socket, ct).ConfigureAwait(false);
                await SendTopologyReportAsync(socket, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (WebSocketException)
            {
                break;
            }
            catch
            {
                // 单次上报失败不拆连接，下一拍重试
            }
        }
    }

    /// <summary>网卡变化（DHCP 换址 / Tailscale 上线 / 拔网线）时增量补发候选，修正服务端陈旧地址。</summary>
    private async Task RefreshCandidatesIfChangedAsync(ClientWebSocket socket, CancellationToken ct)
    {
        int port;
        lock (_stateGate) port = _tcpPort;
        var current = await CollectCandidatesAsync(port, ct).ConfigureAwait(false);
        bool changed;
        lock (_stateGate)
        {
            changed = !SameCandidates(_sentCandidates, current);
            if (changed) _sentCandidates = current;
        }

        if (!changed || socket.State != WebSocketState.Open) return;
        await SendAsync(socket, new RelayWireMessage
        {
            Type = RelayMessageTypes.Candidates,
            Candidates = current
        }, ct).ConfigureAwait(false);
    }

    private async Task SendTopologyReportAsync(ClientWebSocket socket, CancellationToken ct)
    {
        var seq = Interlocked.Increment(ref _topologySeq);
        var report = NetworkTopologyCollector.BuildReport(seq);
        await SendAsync(socket, new RelayWireMessage
        {
            Type = RelayMessageTypes.TopologyReport,
            Topology = report
        }, ct).ConfigureAwait(false);
    }

    private static bool SameCandidates(
        IReadOnlyList<RelayAddressCandidate> left,
        IReadOnlyList<RelayAddressCandidate> right)
    {
        if (left.Count != right.Count) return false;
        static string Key(RelayAddressCandidate c) => $"{c.Kind}|{c.Address}";
        var a = left.Select(Key).OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToArray();
        var b = right.Select(Key).OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToArray();
        return a.SequenceEqual(b, StringComparer.OrdinalIgnoreCase);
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
                    ApplyDeviceList(msg.Devices, _localDeviceId);
                return;
            }

            if (string.Equals(msg.Type, RelayMessageTypes.Devices, StringComparison.OrdinalIgnoreCase))
                ApplyDeviceList(msg.Devices, _localDeviceId);
        }

        throw new OperationCanceledException();
    }

    private async Task ReceiveLoopAsync(ClientWebSocket socket, string localId, CancellationToken ct)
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

            RelayWireMessage? msg;
            try
            {
                msg = JsonSerializer.Deserialize<RelayWireMessage>(
                    Encoding.UTF8.GetString(raw.Value.Data), RelayWire.JsonOptions);
            }
            catch
            {
                continue;
            }

            if (msg == null || string.IsNullOrWhiteSpace(msg.Type)) continue;

            switch (msg.Type.ToLowerInvariant())
            {
                case RelayMessageTypes.Devices:
                    ApplyDeviceList(msg.Devices, localId);
                    break;
                case RelayMessageTypes.DeviceUpdated:
                    if (msg.Device != null)
                        ApplyDevicePatch(msg.Device, localId);
                    break;
                case RelayMessageTypes.Signal:
                    if (string.Equals(msg.MsgType, "relay-request", StringComparison.OrdinalIgnoreCase)
                        && !string.IsNullOrWhiteSpace(msg.From)
                        && !string.IsNullOrWhiteSpace(msg.SessionId))
                    {
                        var from = msg.From;
                        var sid = msg.SessionId;
                        _ = Task.Run(() => AcceptIncomingRelayAsync(from, sid, ct));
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
                        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                        var rtt = (int)Math.Max(1, now - sent);
                        _lastRttMs = rtt;
                        NotifyDevicesChanged();
                    }

                    break;
                case RelayMessageTypes.Error:
                    if (!string.IsNullOrWhiteSpace(msg.SessionId)
                        && _readyWaits.TryRemove(msg.SessionId, out var failed))
                        failed.TrySetResult(false);
                    else if (string.Equals(msg.Code, "relay_open_failed", StringComparison.OrdinalIgnoreCase)
                             || string.Equals(msg.Code, "peer_offline", StringComparison.OrdinalIgnoreCase))
                    {
                        foreach (var kv in _readyWaits.ToArray())
                        {
                            if (_readyWaits.TryRemove(kv.Key, out var wait))
                                wait.TrySetResult(false);
                        }
                    }
                    else if (!_registered)
                        _lastError = string.IsNullOrWhiteSpace(msg.Message) ? msg.Code ?? "error" : msg.Message;
                    break;
            }
        }
    }

    private async Task PingLoopAsync(ClientWebSocket socket, CancellationToken ct)
    {
        while (socket.State == WebSocketState.Open && !ct.IsCancellationRequested)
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

    private void ApplyDeviceList(List<RelayDeviceDto>? dtos, string localDeviceId)
    {
        if (dtos == null) return;
        lock (_stateGate)
        {
            _devices = dtos
                .Where(d => !string.IsNullOrWhiteSpace(d.Name))
                .Where(d => !string.Equals(d.Id, localDeviceId, StringComparison.OrdinalIgnoreCase))
                .Select(MapDevice)
                .OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        NotifyDevicesChanged();
    }

    private void ApplyDevicePatch(RelayDeviceDto dto, string localDeviceId)
    {
        if (string.Equals(dto.Id, localDeviceId, StringComparison.OrdinalIgnoreCase)) return;
        lock (_stateGate)
        {
            var idx = _devices.FindIndex(d => string.Equals(d.Id, dto.Id, StringComparison.OrdinalIgnoreCase));
            if (!dto.Online)
            {
                if (idx >= 0) _devices.RemoveAt(idx);
            }
            else if (idx >= 0)
            {
                _devices[idx] = MapDevice(dto);
            }
            else if (!string.IsNullOrWhiteSpace(dto.Name))
            {
                _devices.Add(MapDevice(dto));
                _devices.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
            }
        }

        NotifyDevicesChanged();
    }

    private void NotifyDevicesChanged()
    {
        List<RelayDiscoveredDevice> list;
        int? rtt;
        lock (_stateGate)
        {
            list = _devices.Select(CloneDevice).ToList();
            rtt = _lastRttMs;
        }

        try { DevicesChanged?.Invoke(_endpointId, list, rtt); } catch { /* ignore */ }
    }

    private RelayDiscoveredDevice MapDevice(RelayDeviceDto d)
    {
        // 调用方须已持有 _stateGate。拷贝候选列表，避免与 ListP2PTargets 共享可变实例。
        if (!string.IsNullOrWhiteSpace(d.Id))
            _candidates[d.Id] = d.Candidates is { Count: > 0 } ? d.Candidates.ToList() : [];
        return new RelayDiscoveredDevice
        {
            Id = d.Id,
            Name = d.Name,
            Online = d.Online,
            TcpPort = d.TcpPort,
            RemoteAddress = d.RemoteAddress,
            CandidateAddresses = ExtractDisplayCandidateAddresses(d.Candidates, d.TcpPort),
            Macs = d.Macs is { Count: > 0 } ? [.. d.Macs] : []
        };
    }

    private static RelayDiscoveredDevice CloneDevice(RelayDiscoveredDevice d) => new()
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
    };

    /// <summary>DTO → 设备管理缓存项（不含本机侧候选字典副作用）。</summary>
    public static RelayDiscoveredDevice ToDiscoveredDevice(RelayDeviceDto d) => new()
    {
        Id = d.Id,
        Name = d.Name,
        Online = d.Online,
        TcpPort = d.TcpPort,
        RemoteAddress = d.RemoteAddress,
        CandidateAddresses = ExtractDisplayCandidateAddresses(d.Candidates, d.TcpPort),
        Macs = d.Macs is { Count: > 0 } ? [.. d.Macs] : []
    };

    /// <summary>供设备管理展示：只要 host 类 IPv4 候选，去掉 relay / 环回 / Docker 网桥。</summary>
    public static List<string> ExtractDisplayCandidateAddresses(
        List<RelayAddressCandidate>? candidates,
        int? tcpPort)
    {
        var port = tcpPort is > 0 and <= 65535 ? tcpPort.Value : 15155;
        var preferred = new List<string>();
        var rest = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var c in candidates ?? [])
        {
            if (string.Equals(c.Kind, "relay", StringComparison.OrdinalIgnoreCase))
                continue;
            if (!TryParseEndpoint(c.Address, port, out var ip, out var p))
                continue;
            if (ip.AddressFamily != AddressFamily.InterNetwork)
                continue;
            if (IsUnusableDisplayIp(ip))
                continue;
            var text = $"{ip}:{p}";
            if (!seen.Add(ip.ToString()))
                continue;
            if (string.Equals(c.Kind, RelayAddressKinds.ProxyObserved, StringComparison.OrdinalIgnoreCase))
                preferred.Add(text);
            else
                rest.Add(text);
        }

        preferred.AddRange(rest);
        return preferred;
    }

    private static bool IsUnusableDisplayIp(IPAddress ip)
    {
        if (IPAddress.IsLoopback(ip)) return true;
        var b = ip.GetAddressBytes();
        if (b.Length != 4) return true;
        if (b[0] == 0 || b[0] >= 224) return true;
        if (b[0] == 169 && b[1] == 254) return true;
        // Docker 默认 bridge 网关/网段：信令容器里看到的 RemoteAddress 常落在此，不能当设备 IP
        if (b[0] == 172 && b[1] == 17) return true;
        return false;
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

    private static async Task<RelayWireMessage?> ReceiveJsonAsync(ClientWebSocket socket, CancellationToken ct)
    {
        while (true)
        {
            var raw = await ReceiveRawAsync(socket, ct).ConfigureAwait(false);
            if (raw == null) return null;
            if (raw.Value.Type != WebSocketMessageType.Text || raw.Value.Data.Length == 0)
                continue;
            return JsonSerializer.Deserialize<RelayWireMessage>(
                Encoding.UTF8.GetString(raw.Value.Data), RelayWire.JsonOptions);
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

    private async Task AcceptIncomingRelayAsync(string fromDeviceId, string sessionId, CancellationToken ct)
    {
        if (!_accepting.TryAdd(sessionId, 0)) return;
        var wait = ArmReady(sessionId);
        TcpClient? local = null;
        try
        {
            var socket = _socket;
            if (socket == null || !_registered) return;

            // 与 WaitReady 并行拨本机监听，缩短 Ready 后到管道就绪的窗口
            var dial = _localAcceptDial;
            var dialTask = dial != null
                ? DialLocalSafeAsync(dial, ct)
                : Task.FromResult<TcpClient?>(null);

            await SendAsync(socket, new RelayWireMessage
            {
                Type = RelayMessageTypes.RelayOpen,
                PeerId = fromDeviceId,
                SessionId = sessionId
            }, ct).ConfigureAwait(false);

            var ready = await WaitReadyAsync(wait, sessionId, TimeSpan.FromSeconds(12), ct).ConfigureAwait(false);
            local = await dialTask.ConfigureAwait(false);

            if (!ready)
            {
                try { local?.Dispose(); } catch { /* ignore */ }
                local = null;
                return;
            }

            if (local == null || !local.Connected)
            {
                try { local?.Dispose(); } catch { /* ignore */ }
                local = null;
                await SendCloseAsync(sessionId, ct).ConfigureAwait(false);
                return;
            }

            StartPipe(sessionId, local, ct);
            local = null; // 所有权交给 pipe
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
            try { local?.Dispose(); } catch { /* ignore */ }
            _accepting.TryRemove(sessionId, out _);
        }
    }

    private static async Task<TcpClient?> DialLocalSafeAsync(
        Func<CancellationToken, Task<TcpClient?>> dial, CancellationToken ct)
    {
        try { return await dial(ct).ConfigureAwait(false); }
        catch { return null; }
    }

    private async Task<TcpClient?> SpliceLoopbackAsync(string sessionId, CancellationToken ct)
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        TcpClient? client = null;
        try
        {
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            var acceptTask = listener.AcceptTcpClientAsync(ct).AsTask();
            client = new TcpClient { NoDelay = true };
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(3));
            await client.ConnectAsync(IPAddress.Loopback, port, timeout.Token).ConfigureAwait(false);
            var accepted = await acceptTask.ConfigureAwait(false);
            accepted.NoDelay = true;
            StartPipe(sessionId, accepted, ct);
            var ready = client;
            client = null;
            return ready;
        }
        catch
        {
            try { client?.Dispose(); } catch { /* ignore */ }
            await SendCloseAsync(sessionId, CancellationToken.None).ConfigureAwait(false);
            return null;
        }
        finally
        {
            try { listener.Stop(); } catch { /* ignore */ }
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
        var pipe = new RelayPipe(sessionId, guid, tcp, pipeCts);
        if (!_pipes.TryAdd(sessionId, pipe))
        {
            pipeCts.Dispose();
            try { tcp.Dispose(); } catch { /* ignore */ }
            return;
        }

        // 灌入 Ready 前已到达、因管道未建而暂存的帧
        if (_earlyBinary.TryRemove(sessionId, out var early))
        {
            while (early.TryDequeue(out var chunk))
                pipe.Incoming.Writer.TryWrite(chunk);
        }

        _ = Task.Run(() => PumpPipeAsync(pipe));
    }

    private async Task PumpPipeAsync(RelayPipe pipe)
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
                {
                    await stream.WriteAsync(chunk, ct).ConfigureAwait(false);
                }
            }, ct);

            await Task.WhenAny(readTask, writeTask).ConfigureAwait(false);
            try { pipe.Cts.Cancel(); } catch { /* ignore */ }
            try { pipe.Incoming.Writer.TryComplete(); } catch { /* ignore */ }
            try { pipe.Tcp.Close(); } catch { /* ignore */ }
            // 必须观察两侧任务，否则对端先关时另一侧 IOException 会变成 UnobservedTaskException
            await Task.WhenAll(ObservePipeSideAsync(readTask), ObservePipeSideAsync(writeTask))
                .ConfigureAwait(false);
        }
        catch
        {
            // 对端或本机套接字已关闭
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

        // 管道尚未 StartPipe：短时缓存，避免局域网中继抢跑丢掉握手首包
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
            // 连接已断
        }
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

    private void ClosePipe(RelayPipe pipe, bool notify)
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

    private static int RankKind(string? kind, IPAddress ip)
    {
        var v4 = ip.AddressFamily == AddressFamily.InterNetwork;
        var priv = v4 && IsPrivateOrLocal(ip);
        if (string.Equals(kind, "host", StringComparison.OrdinalIgnoreCase) && priv) return 0;
        if (string.Equals(kind, "ipv6", StringComparison.OrdinalIgnoreCase)) return 1;
        if (string.Equals(kind, "host", StringComparison.OrdinalIgnoreCase)) return 2;
        if (string.Equals(kind, "srflx", StringComparison.OrdinalIgnoreCase)) return 3;
        return priv ? 2 : 4;
    }

    private static bool IsPrivateOrLocal(IPAddress ip)
    {
        var b = ip.GetAddressBytes();
        if (b.Length != 4) return false;
        if (b[0] == 10) return true;
        if (b[0] == 172 && b[1] >= 16 && b[1] <= 31) return true;
        if (b[0] == 192 && b[1] == 168) return true;
        if (b[0] == 100 && b[1] >= 64 && b[1] <= 127) return true;
        return false;
    }

    internal static bool TryParseEndpoint(string? address, int fallbackPort, out IPAddress ip, out int port)
    {
        ip = IPAddress.None;
        port = 0;
        address = (address ?? "").Trim();
        if (address.Length == 0) return false;

        if (address.StartsWith('['))
        {
            var end = address.IndexOf(']');
            if (end <= 1) return false;
            if (!IPAddress.TryParse(address[1..end], out ip!)) return false;
            if (address.Length > end + 1 && address[end + 1] == ':')
            {
                if (!int.TryParse(address[(end + 2)..], out port)) return false;
            }
            else port = fallbackPort;
            return port is > 0 and <= 65535;
        }

        var colon = address.LastIndexOf(':');
        if (colon > 0
            && IPAddress.TryParse(address[..colon], out ip!)
            && int.TryParse(address[(colon + 1)..], out port))
            return port is > 0 and <= 65535;

        if (IPAddress.TryParse(address, out ip!))
        {
            port = fallbackPort;
            return port is > 0 and <= 65535;
        }

        return false;
    }

    /// <summary>STUN 反射地址缓存有效期：换网/DHCP 后 10 分钟内一定会重测一次。</summary>
    private static readonly TimeSpan StunCacheTtl = TimeSpan.FromMinutes(10);

    /// <summary>
    /// 本次要上报的候选 = 本机网卡 + STUN 反射地址。
    /// 网卡列表可能包含虚拟网卡/NAT 内网地址，STUN 反射地址补上「别人看到的我」。
    /// </summary>
    private async Task<List<RelayAddressCandidate>> CollectCandidatesAsync(int tcpPort, CancellationToken ct)
    {
        string pathIp, wsUrl;
        lock (_stateGate)
        {
            pathIp = _registerLocalIp;
            wsUrl = _wsUrl;
        }

        if (string.IsNullOrWhiteSpace(pathIp)
            && Uri.TryCreate(wsUrl, UriKind.Absolute, out var uri))
        {
            pathIp = NicService.TryGetLocalIpv4UsedToReach(uri.Host, uri.IsDefaultPort ? DefaultEdgePort : uri.Port)
                     ?? "";
        }

        var list = CollectLocalCandidates(tcpPort, pathIp);
        var stun = await TryGetStunCandidateAsync(tcpPort, ct).ConfigureAwait(false);
        if (stun is not null) list.Add(stun);
        return list;
    }

    /// <summary>连信令 WebSocket，并记下这次 TCP 实际走的本机 IPv4。</summary>
    internal static async Task<string> ConnectCapturingLocalIpAsync(
        ClientWebSocket socket,
        string wsUrl,
        CancellationToken ct)
    {
        var captured = "";
        var handler = new SocketsHttpHandler
        {
            ConnectCallback = async (context, token) =>
            {
                var sock = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                try
                {
                    await sock.ConnectAsync(context.DnsEndPoint, token).ConfigureAwait(false);
                    captured = FormatLocalIpv4(sock.LocalEndPoint);
                    return new NetworkStream(sock, ownsSocket: true);
                }
                catch
                {
                    sock.Dispose();
                    throw;
                }
            }
        };
        var invoker = new HttpMessageInvoker(handler, disposeHandler: true);
        try
        {
            await socket.ConnectAsync(new Uri(wsUrl), invoker, ct).ConfigureAwait(false);
        }
        finally
        {
            invoker.Dispose();
        }

        if (captured.Length == 0 && Uri.TryCreate(wsUrl, UriKind.Absolute, out var uri))
        {
            captured = NicService.TryGetLocalIpv4UsedToReach(
                           uri.Host, uri.IsDefaultPort ? DefaultEdgePort : uri.Port)
                       ?? "";
        }

        return captured;
    }

    private static string FormatLocalIpv4(EndPoint? local)
    {
        if (local is not IPEndPoint ep) return "";
        var addr = ep.Address;
        if (addr.IsIPv4MappedToIPv6) addr = addr.MapToIPv4();
        if (addr.AddressFamily != AddressFamily.InterNetwork) return "";
        if (IPAddress.IsLoopback(addr) || IPAddress.Any.Equals(addr)) return "";
        return addr.ToString();
    }

    private async Task<RelayAddressCandidate?> TryGetStunCandidateAsync(int tcpPort, CancellationToken ct)
    {
        if (tcpPort is <= 0 or > 65535) return null;

        RelayStunHint? hint;
        lock (_stateGate) hint = _stunHint;
        if (hint is not { IsUsable: true }) return null;

        lock (_stateGate)
        {
            if (_stunMapped is { } cached
                && cached.TcpPort == tcpPort
                && DateTime.UtcNow - cached.At < StunCacheTtl)
            {
                return IsUnusableStunExit(cached.Address) ? null : BuildStunCandidate(cached.Address, tcpPort);
            }
        }

        var mapped = await StunProbe.ProbeAsync(hint.Host!, hint.Port!.Value, TimeSpan.FromSeconds(2), ct)
            .ConfigureAwait(false);
        if (mapped is null)
        {
            AppLog.Info($"STUN 反射未取到地址（{hint.Host}:{hint.Port}），仅上报本机网卡候选");
            return null;
        }

        var address = mapped.Address.ToString();
        lock (_stateGate) _stunMapped = (address, tcpPort, DateTime.UtcNow);
        if (IsUnusableStunExit(address))
        {
            // Docker/NAT 部署下 STUN 看到的是网桥出口（如 172.19.0.1），对端根本拨不到
            AppLog.Info($"STUN 反射地址 {address} 是 NAT/网桥出口，不作为候选上报");
            return null;
        }

        AppLog.Info($"STUN 反射地址 {FormatHostPort(address, tcpPort)}（{hint.Host}:{hint.Port}）");
        return BuildStunCandidate(address, tcpPort);
    }

    private static RelayAddressCandidate BuildStunCandidate(string address, int tcpPort)
        => new()
        {
            Kind = RelayAddressKinds.Stun,
            Address = FormatHostPort(address, tcpPort),
            Priority = 5
        };

    /// <summary>
    /// STUN 反射地址是否只是 NAT/网桥出口：回环、169.254、Docker 默认桥接段
    /// （172.17.0.0/16 ~ 172.31.0.0/16）。这类地址不可达，不能进候选。
    /// </summary>
    private static bool IsUnusableStunExit(string? address)
    {
        if (string.IsNullOrWhiteSpace(address)) return true;
        if (!IPAddress.TryParse(address, out var ip)) return true;
        if (IPAddress.IsLoopback(ip)) return true;
        if (ip.AddressFamily != AddressFamily.InterNetwork) return false;

        var bytes = ip.GetAddressBytes();
        if (bytes[0] == 169 && bytes[1] == 254) return true;
        return bytes[0] == 172 && bytes[1] >= 17 && bytes[1] <= 31;
    }

    /// <summary>IPv6 地址必须加方括号，否则 host:port 无法解析。</summary>
    private static string FormatHostPort(string address, int port)
        => address.Contains(':') ? $"[{address}]:{port}" : $"{address}:{port}";

    /// <summary>
    /// 本机 hello 候选。建连网卡 IP 排第一；其余只收宣告口（物理/无线/overlay），
    /// 虚拟口除非正是这次请求走的那块网卡，否则不上报。
    /// </summary>
    public static List<RelayAddressCandidate> CollectLocalCandidates(int tcpPort, string? pathLocalIp = null)
    {
        var list = new List<RelayAddressCandidate>();
        if (tcpPort is <= 0 or > 65535) return list;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var path = (pathLocalIp ?? "").Trim();
        if (path.Length > 0
            && IPAddress.TryParse(path, out var pathAddr)
            && pathAddr.AddressFamily == AddressFamily.InterNetwork
            && !IsUnusableDisplayIp(pathAddr))
        {
            var text = $"{path}:{tcpPort}";
            seen.Add(text);
            list.Add(new RelayAddressCandidate
            {
                Kind = RelayAddressKinds.Host,
                Address = text,
                Priority = -1
            });
        }

        try
        {
            var announce = NicService.ListAnnounceIpv4Nics(includeOverlay: true);
            var announceIds = new HashSet<string>(
                announce.Select(n => n.Id).Where(id => !string.IsNullOrWhiteSpace(id)),
                StringComparer.OrdinalIgnoreCase);
            var announceIps = new HashSet<string>(
                announce.Select(n => (n.IPv4 ?? "").Trim()).Where(ip => ip.Length > 0),
                StringComparer.OrdinalIgnoreCase);

            foreach (var nic in NicService.GetAllNetworkInterfacesCached())
            {
                if (nic.OperationalStatus != OperationalStatus.Up
                    && nic.OperationalStatus != OperationalStatus.Unknown)
                    continue;
                if (nic.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;

                IPInterfaceProperties props;
                try { props = nic.GetIPProperties(); }
                catch { continue; }

                var ownsPath = path.Length > 0 && props.UnicastAddresses.Any(u =>
                    u.Address.AddressFamily == AddressFamily.InterNetwork
                    && string.Equals(u.Address.ToString(), path, StringComparison.OrdinalIgnoreCase));
                var allowed = ownsPath
                              || announceIds.Contains(nic.Id)
                              || props.UnicastAddresses.Any(u =>
                                  u.Address.AddressFamily == AddressFamily.InterNetwork
                                  && announceIps.Contains(u.Address.ToString()));
                if (!allowed) continue;

                foreach (var uni in props.UnicastAddresses)
                {
                    var addr = uni.Address;
                    if (addr == null || IPAddress.IsLoopback(addr)) continue;
                    if (addr.AddressFamily == AddressFamily.InterNetworkV6)
                    {
                        if (addr.IsIPv6LinkLocal || addr.IsIPv6Multicast) continue;
                    }
                    else if (addr.AddressFamily == AddressFamily.InterNetwork)
                    {
                        if (IsUnusableDisplayIp(addr)) continue;
                    }
                    else continue;

                    var text = addr.AddressFamily == AddressFamily.InterNetworkV6
                        ? $"[{addr}]:{tcpPort}"
                        : $"{addr}:{tcpPort}";
                    if (!seen.Add(text)) continue;
                    var kind = addr.AddressFamily == AddressFamily.InterNetworkV6
                        ? RelayAddressKinds.Ipv6
                        : RelayAddressKinds.Host;
                    list.Add(new RelayAddressCandidate
                    {
                        Kind = kind,
                        Address = text,
                        Priority = list.Count * 10
                    });
                }
            }
        }
        catch
        {
            return list;
        }

        return list;
    }

    private sealed class RelayPipe
    {
        public RelayPipe(string sessionId, Guid sessionGuid, TcpClient tcp, CancellationTokenSource cts)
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

    /// <summary>中继边缘 WebSocket 默认端口（与 FlyScreen.Relay EdgeListen 一致；勿与 Peer TCP 15155 混淆）。</summary>
    public const int DefaultEdgePort = 8443;

    public static string NormalizeWebSocketUrl(string raw, int defaultEdgePort = DefaultEdgePort)
    {
        raw = (raw ?? "").Trim();
        if (string.IsNullOrWhiteSpace(raw))
            return "";

        var edgePort = defaultEdgePort > 0 ? defaultEdgePort : DefaultEdgePort;
        var trimmed = raw.TrimEnd('/');
        if (trimmed.EndsWith("/ws", StringComparison.OrdinalIgnoreCase))
        {
            // 已是完整 ws(s) URL
            if (trimmed.Contains("://", StringComparison.Ordinal))
                return trimmed;
            // 形如 host:8443/ws
            if (ConnectionEndpointProbe.TryParseHostPort(trimmed[..^3].TrimEnd('/'), out var h0, out var p0, edgePort))
                return $"ws://{h0}:{p0}/ws";
            return trimmed;
        }

        if (Uri.TryCreate(raw, UriKind.Absolute, out var uri)
            && (uri.Scheme == "ws" || uri.Scheme == "wss" || uri.Scheme == "http" || uri.Scheme == "https"))
        {
            var scheme = uri.Scheme is "https" or "wss" ? "wss" : "ws";
            var path = string.IsNullOrEmpty(uri.AbsolutePath) || uri.AbsolutePath == "/"
                ? "/ws"
                : uri.AbsolutePath.TrimEnd('/') + "/ws";
            var builder = new UriBuilder(uri) { Scheme = scheme, Path = path };
            // 无显式端口时 UriBuilder 可能落到 80/443；边缘默认 8443
            if (uri.IsDefaultPort)
                builder.Port = edgePort;
            return builder.Uri.ToString().TrimEnd('/');
        }

        if (ConnectionEndpointProbe.TryParseHostPort(raw, out var host, out var port, edgePort))
            return $"ws://{host}:{port}/ws";

        return "";
    }
}

public sealed record RelayConnectResult(bool Ok, string Message, int? RttMs, IReadOnlyList<RelayDiscoveredDevice> Devices)
{
    public static RelayConnectResult Fail(string message)
        => new(false, message, null, Array.Empty<RelayDiscoveredDevice>());
}
