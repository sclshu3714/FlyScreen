using System.Collections.Concurrent;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using FlyScreen.Models;
using FlyScreen.Services.Network;
using FlyScreen.Services.ScreenExtend;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace FlyScreen.WebGateway;

/// <summary>
/// 本机浏览器投影网关。默认不监听；开启投影或作为中继节点收到宣告后才占用配置口（默认 15157）。
/// </summary>
public sealed class BrowserProjectionGateway : IAsyncDisposable
{
    private static readonly JsonSerializerOptions JsonOpt = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    private readonly object _gate = new();
    private readonly ConcurrentDictionary<string, RemoteHost> _remotes = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, TaskCompletionSource<BrowserProjectionAuthResultPayload>> _authWait = new();
    private readonly HashSet<string> _subscribers = new(StringComparer.OrdinalIgnoreCase);
    private WebApplication? _app;
    private ScreenExtendService? _service;
    private ConnectionManager? _connections;
    private AppSettings? _settings;
    private Action<string>? _status;
    private CancellationTokenSource? _uplinkCts;
    private CancellationTokenSource? _statsCts;
    private CloudflareQuickTunnel? _tunnel;
    private CancellationTokenSource? _wanCts;
    private bool _hosting;
    private int _listenPort;
    private readonly CancellationTokenSource _remoteCts = new();

    private int CurrentPort => BrowserProjectionHub.ResolvePort(_settings);

    public bool IsListening
    {
        get { lock (_gate) return _app != null; }
    }

    public void Attach(
        ScreenExtendService service,
        ConnectionManager connections,
        AppSettings settings,
        Action<string>? status = null)
    {
        _service = service;
        _connections = connections;
        _settings = settings;
        _status = status;
    }

    public async Task StartHostAsync(
        ScreenExtendService service,
        ConnectionManager connections,
        AppSettings settings,
        Action<string>? status = null)
    {
        _service = service;
        _connections = connections;
        _settings = settings;
        _status = status;
        _hosting = true;
        await BrowserProjectionRelayViews.RefreshAsync(settings).ConfigureAwait(false);
        await EnsureListeningAsync().ConfigureAwait(false);
        service.BrowserHub.PackedMedia -= OnPackedMedia;
        service.BrowserHub.PackedMedia += OnPackedMedia;
        service.BrowserHub.ClipboardText -= OnClipboardText;
        service.BrowserHub.ClipboardText += OnClipboardText;
        service.BrowserHub.ControlJson -= OnControlJson;
        service.BrowserHub.ControlJson += OnControlJson;
        service.SessionStateChanged -= OnHostSessionState;
        service.SessionStateChanged += OnHostSessionState;
        StartUplink();
        StartStatsLoop();
        PushBrowserUi();
        await AnnounceAsync(true).ConfigureAwait(false);
        var deviceId = settings.EnsureRelayDeviceId();
        var port = CurrentPort;
        var lan = BrowserProjectionUrls.ListLanHttp(port);
        var sig = BrowserProjectionUrls.ListSignalingView(settings, deviceId);
        // 局域网先就绪。外网隧道含首次下载，不能挡住投影开始。
        status?.Invoke("浏览器投影：" + BrowserProjectionUrls.Describe(lan, sig) + "。打开后须输入安全密码。");
        if (settings.BrowserProjectionCloudflareWan)
            StartWanTunnel(settings, port, lan, sig);
        else
        {
            StopWanTunnel();
            if (_tunnel != null)
            {
                try { await _tunnel.StopAsync().ConfigureAwait(false); } catch { /* ignore */ }
            }

            BrowserProjectionWan.Reset();
        }
    }

    public async Task StopHostAsync()
    {
        _hosting = false;
        StopWanTunnel();
        try { await AnnounceAsync(false).ConfigureAwait(false); } catch { /* ignore */ }
        StopUplink();
        StopStatsLoop();
        if (_tunnel != null)
        {
            try { await _tunnel.StopAsync().ConfigureAwait(false); } catch { /* ignore */ }
        }

        BrowserProjectionWan.Reset();
        if (_service != null)
        {
            _service.BrowserHub.PackedMedia -= OnPackedMedia;
            _service.BrowserHub.ClipboardText -= OnClipboardText;
            _service.BrowserHub.ControlJson -= OnControlJson;
            _service.SessionStateChanged -= OnHostSessionState;
        }

        if (_remotes.IsEmpty)
            await StopListeningAsync().ConfigureAwait(false);
    }

    public void HandlePeerMessage(string peer, NetMessage msg)
    {
        switch (msg.Type)
        {
            case MessageType.BrowserProjectionAnnounce:
                _ = HandleAnnounceAsync(peer, msg.Payload);
                break;
            case MessageType.BrowserProjectionSubscribe:
                HandleSubscribe(peer, msg.Payload);
                break;
            case MessageType.BrowserProjectionAuth:
                _ = HandleAuthAsync(peer, msg.Payload);
                break;
            case MessageType.BrowserProjectionAuthResult:
                HandleAuthResult(msg.Payload);
                break;
            case MessageType.BrowserProjectionInput:
                HandleRemoteInput(msg.Payload);
                break;
            case MessageType.BrowserProjectionMedia:
                HandleRemoteMedia(peer, msg.Payload);
                break;
            case MessageType.BrowserProjectionClipboard:
                HandleRemoteClipboard(msg.Payload);
                break;
            case MessageType.BrowserProjectionControl:
                HandleRemoteControl(peer, msg.Payload);
                break;
        }
    }

    public async ValueTask DisposeAsync()
    {
        await StopHostAsync().ConfigureAwait(false);
        _remotes.Clear();
        await StopListeningAsync().ConfigureAwait(false);
    }

    /// <summary>配置口变化且网关已在听时，按新口重绑，并在投影中重启外网隧道。</summary>
    public async Task ApplyConfiguredPortAsync()
    {
        int bound;
        bool listening;
        lock (_gate)
        {
            listening = _app != null;
            bound = _listenPort;
        }

        if (!listening) return;
        var port = CurrentPort;
        if (bound == port) return;

        await StopListeningAsync().ConfigureAwait(false);
        await EnsureListeningAsync().ConfigureAwait(false);
        if (!_hosting) return;

        await AnnounceAsync(true).ConfigureAwait(false);
        if (_settings != null)
        {
            await BrowserProjectionRelayViews.RefreshAsync(_settings).ConfigureAwait(false);
            var deviceId = _settings.EnsureRelayDeviceId();
            var lan = BrowserProjectionUrls.ListLanHttp(port);
            var sig = BrowserProjectionUrls.ListSignalingView(_settings, deviceId);
            _status?.Invoke("浏览器投影：" + BrowserProjectionUrls.Describe(lan, sig) + "。打开后须输入安全密码。");
            if (_settings.BrowserProjectionCloudflareWan)
                StartWanTunnel(_settings, port, lan, sig);
        }
    }

    private void StartWanTunnel(
        AppSettings settings,
        int port,
        IReadOnlyList<string> lan,
        IReadOnlyList<string> sig)
    {
        StopWanTunnel();
        BrowserProjectionWan.Reset();
        var cts = new CancellationTokenSource();
        _wanCts = cts;
        _ = Task.Run(async () =>
        {
            try
            {
                _tunnel ??= new CloudflareQuickTunnel();
                var (tok, url, terr) = await _tunnel.StartAsync(
                    port,
                    settings.BrowserProjectionCloudflareMail,
                    _status,
                    cts.Token).ConfigureAwait(false);
                if (!_hosting || cts.IsCancellationRequested) return;
                if (tok)
                    _status?.Invoke("浏览器投影：" + BrowserProjectionUrls.Describe(lan, sig, url) + "。打开后须输入安全密码。");
                else
                {
                    BrowserProjectionWan.MarkFailed(terr);
                    _status?.Invoke("外网隧道未建立：" + (terr ?? "未知错误") + "。请改用信令或局域网地址观看。");
                }
            }
            catch (OperationCanceledException)
            {
                // 投影已停止
            }
            catch (Exception ex)
            {
                if (_hosting)
                {
                    BrowserProjectionWan.MarkFailed(ex.Message);
                    _status?.Invoke("外网隧道未建立：" + ex.Message + "。请改用信令或局域网地址观看。");
                }
            }
        }, cts.Token);
    }

    private void StopWanTunnel()
    {
        var cts = _wanCts;
        _wanCts = null;
        try { cts?.Cancel(); } catch { /* ignore */ }
        try { cts?.Dispose(); } catch { /* ignore */ }
    }

    private async Task EnsureListeningAsync()
    {
        var port = CurrentPort;
        lock (_gate)
        {
            if (_app != null && _listenPort == port) return;
        }

        if (_app != null)
            await StopListeningAsync().ConfigureAwait(false);

        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            Args = [],
            ContentRootPath = AppContext.BaseDirectory,
            EnvironmentName = Environments.Production
        });
        builder.Logging.SetMinimumLevel(LogLevel.Warning);
        builder.WebHost.UseSetting(WebHostDefaults.ServerUrlsKey, string.Empty);
        builder.WebHost.ConfigureKestrel(k =>
        {
            k.Listen(IPAddress.Any, port);
        });
        var app = builder.Build();
        app.UseWebSockets(new WebSocketOptions { KeepAliveInterval = TimeSpan.FromSeconds(20) });
        app.MapGet("/", () => Results.Content(BrowserViewAssets.Html, "text/html; charset=utf-8"));
        app.MapGet("/health", () => Results.Json(new { ok = true, hosting = _hosting }));
        app.MapPost("/auth", AuthAsync);
        app.Map("/ws", HandleViewerSocketAsync);
        await app.StartAsync().ConfigureAwait(false);
        if (!IsPortListening(port))
        {
            try { await app.StopAsync().ConfigureAwait(false); } catch { /* ignore */ }
            try { await app.DisposeAsync().ConfigureAwait(false); } catch { /* ignore */ }
            throw new InvalidOperationException($"浏览器投影网关未能监听 {port}");
        }

        lock (_gate)
        {
            _app = app;
            _listenPort = port;
        }
        _status?.Invoke($"浏览器投影：网关已监听 {port}");
    }

    private async Task StopListeningAsync()
    {
        WebApplication? app;
        lock (_gate)
        {
            app = _app;
            _app = null;
            _listenPort = 0;
        }

        if (app == null) return;
        try { await app.StopAsync().ConfigureAwait(false); } catch { /* ignore */ }
        try { await app.DisposeAsync().ConfigureAwait(false); } catch { /* ignore */ }
    }

    private async Task AuthAsync(HttpContext ctx)
    {
        AuthBody? body = null;
        try { body = await ctx.Request.ReadFromJsonAsync<AuthBody>(JsonOpt).ConfigureAwait(false); }
        catch { /* ignore */ }

        var host = (body?.Host ?? "").Trim();
        if (!string.IsNullOrEmpty(host) && _remotes.TryGetValue(host, out var remote))
        {
            var result = await AskRemoteAuthAsync(host, body?.Password).ConfigureAwait(false);
            await ctx.Response.WriteAsJsonAsync(new
            {
                ok = result.Ok,
                token = result.Token,
                error = result.Error
            }, JsonOpt).ConfigureAwait(false);
            return;
        }

        if (_service == null || !_service.BrowserHub.IsPublishing)
        {
            await ctx.Response.WriteAsJsonAsync(new { ok = false, error = "浏览器投影未开启" }, JsonOpt)
                .ConfigureAwait(false);
            return;
        }

        var ok = _service.BrowserHub.TryAuth(body?.Password, out var token, out var error);
        await ctx.Response.WriteAsJsonAsync(new { ok, token, error }, JsonOpt).ConfigureAwait(false);
    }

    private async Task HandleViewerSocketAsync(HttpContext ctx)
    {
        if (!ctx.WebSockets.IsWebSocketRequest)
        {
            ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }

        var token = ctx.Request.Query["token"].ToString();
        var host = ctx.Request.Query["host"].ToString();
        using var socket = await ctx.WebSockets.AcceptWebSocketAsync().ConfigureAwait(false);

        if (!string.IsNullOrWhiteSpace(host) && _remotes.TryGetValue(host, out var remote))
        {
            if (string.IsNullOrWhiteSpace(token))
            {
                await CloseAsync(socket, "需要安全密码").ConfigureAwait(false);
                return;
            }

            await PumpRemoteViewerAsync(remote, socket, ctx.RequestAborted).ConfigureAwait(false);
            return;
        }

        if (_service == null || !_service.BrowserHub.TokenValid(token))
        {
            await CloseAsync(socket, "需要安全密码").ConfigureAwait(false);
            return;
        }

        var viewer = _service.BrowserHub.AddViewer(ctx.Connection.RemoteIpAddress?.ToString());
        try
        {
            await SendTextAsync(socket, _service.BrowserHub.HelloJson(), ctx.RequestAborted).ConfigureAwait(false);
            await SendTextAsync(socket, BuildStateJson(), ctx.RequestAborted).ConfigureAwait(false);
            var recv = ReceiveViewerLoopAsync(socket, viewer, ctx.RequestAborted);
            while (!ctx.RequestAborted.IsCancellationRequested && socket.State == WebSocketState.Open)
            {
                var (bin, text, json, closed, reason) = await viewer.WaitAsync(ctx.RequestAborted).ConfigureAwait(false);
                if (closed)
                {
                    await SendTextAsync(socket, JsonSerializer.Serialize(new { type = "bye", reason }, JsonOpt),
                        ctx.RequestAborted).ConfigureAwait(false);
                    break;
                }

                if (bin != null)
                    await socket.SendAsync(bin, WebSocketMessageType.Binary, true, ctx.RequestAborted)
                        .ConfigureAwait(false);
                if (json is { Length: > 0 })
                {
                    foreach (var item in json)
                        await SendTextAsync(socket, item, ctx.RequestAborted).ConfigureAwait(false);
                }

                if (!string.IsNullOrEmpty(text))
                    await SendTextAsync(socket,
                        JsonSerializer.Serialize(new { type = "clipboard", text }, JsonOpt),
                        ctx.RequestAborted).ConfigureAwait(false);
            }

            try { await recv.ConfigureAwait(false); } catch { /* ignore */ }
        }
        finally
        {
            _service.BrowserHub.RemoveViewer(viewer);
        }
    }

    private async Task ReceiveViewerLoopAsync(WebSocket socket, BrowserProjectionHub.Viewer viewer, CancellationToken ct)
    {
        var buf = new byte[64 * 1024];
        while (!ct.IsCancellationRequested && socket.State == WebSocketState.Open && !viewer.Closed)
        {
            var result = await socket.ReceiveAsync(buf, ct).ConfigureAwait(false);
            if (result.MessageType == WebSocketMessageType.Close) break;
            if (result.MessageType != WebSocketMessageType.Text) continue;
            var json = Encoding.UTF8.GetString(buf, 0, result.Count);
            if (await TryReplyPingAsync(socket, json, ct).ConfigureAwait(false))
                continue;
            HandleViewerText(json);
        }
    }

    private static async Task<bool> TryReplyPingAsync(WebSocket socket, string json, CancellationToken ct)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var type = doc.RootElement.TryGetProperty("type", out var t) ? t.GetString() : "";
            if (type != "ping") return false;
            await SendTextAsync(socket, "{\"type\":\"pong\"}", ct).ConfigureAwait(false);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private void HandleViewerText(string json)
    {
        if (_service == null) return;
        try
        {
            using var doc = JsonDocument.Parse(json);
            var type = doc.RootElement.TryGetProperty("type", out var t) ? t.GetString() : "";
            if (type == "needJpeg")
            {
                _service.SwitchBrowserHostToJpeg();
                return;
            }

            if (type == "clipboard")
            {
                var text = doc.RootElement.TryGetProperty("text", out var tx) ? tx.GetString() : null;
                _service.BrowserHub.AcceptClipboardText(text);
                return;
            }

            if (type == "settings")
            {
                var update = JsonSerializer.Deserialize<ScreenExtendSettingsUpdatePayload>(json, JsonOpt);
                if (update != null)
                    _ = ApplyBrowserSettingsAndNotifyAsync(update);
                return;
            }

            if (type != "input") return;
            var input = JsonSerializer.Deserialize<ScreenExtendInputPayload>(json, JsonOpt);
            if (input != null)
                _service.AcceptBrowserInput(input);
        }
        catch
        {
            /* ignore */
        }
    }

    private void OnPackedMedia(byte[] packed)
    {
        if (_connections == null) return;
        string[] peers;
        lock (_gate) peers = _subscribers.ToArray();
        foreach (var peer in peers)
        {
            try { _connections.SendLatest(peer, MessageType.BrowserProjectionMedia, packed); }
            catch { /* ignore */ }
        }
    }

    private void OnClipboardText(string text)
    {
        if (_connections == null) return;
        string[] peers;
        lock (_gate) peers = _subscribers.ToArray();
        var payload = MessageCodec.JsonBytes(new BrowserProjectionClipboardPayload { Text = text });
        foreach (var peer in peers)
        {
            try { _ = _connections.SendToAsync(peer, MessageType.BrowserProjectionClipboard, payload); }
            catch { /* ignore */ }
        }
    }

    private void OnControlJson(string json)
    {
        if (_connections == null || string.IsNullOrWhiteSpace(json)) return;
        string[] peers;
        lock (_gate) peers = _subscribers.ToArray();
        var payload = MessageCodec.JsonBytes(new BrowserProjectionControlPayload { Json = json });
        foreach (var peer in peers)
        {
            try { _ = _connections.SendToAsync(peer, MessageType.BrowserProjectionControl, payload); }
            catch { /* ignore */ }
        }
    }

    private void OnHostSessionState(string peer, ScreenExtendSessionStatePayload state)
    {
        if (!_hosting || _service == null || !_service.BrowserHub.IsPublishing) return;
        PushBrowserUi();
    }

    private void PushBrowserUi()
    {
        if (_service == null || !_service.BrowserHub.IsPublishing) return;
        try
        {
            _service.BrowserHub.OfferJson(_service.BrowserHub.HelloJson());
            _service.BrowserHub.OfferJson(BuildStateJson());
        }
        catch { /* ignore */ }
    }

    private string BuildStateJson()
    {
        ScreenExtendSessionStatePayload state = new();
        if (_service != null)
            _service.TryGetHostSessionState(out state);
        var codec = _service?.HostVideoCodec.ToString() ?? "";
        return JsonSerializer.Serialize(new
        {
            type = "state",
            hostName = Environment.MachineName,
            preferredWidth = state.PreferredWidth,
            preferredHeight = state.PreferredHeight,
            fps = state.Fps,
            jpegQuality = state.JpegQuality,
            cropBlackBars = state.CropBlackBars,
            audioSync = state.AudioSync,
            remoteControl = state.RemoteControl,
            audioSyncAllowed = state.AudioSyncAllowed,
            remoteControlAllowed = state.RemoteControlAllowed,
            privacyHostShield = state.PrivacyHostShield,
            cpuPercent = state.CpuPercent,
            memPercent = state.MemPercent,
            gpuPercent = state.GpuPercent,
            codec,
            resolutions = ProjectionDisplayPresets.Resolutions.Select(r => new { w = r.W, h = r.H }).ToArray(),
            frameRates = ProjectionDisplayPresets.FrameRates,
            qualities = ProjectionDisplayPresets.JpegQualities
        }, JsonOpt);
    }

    private string BuildStatsJson()
    {
        if (_service == null)
            return "{\"type\":\"stats\"}";
        var snap = _service.BrowserHub.SnapshotSendStats();
        return JsonSerializer.Serialize(new
        {
            type = "stats",
            kbps = snap.Kbps,
            fps = snap.Fps,
            width = snap.Width,
            height = snap.Height,
            codec = snap.Codec
        }, JsonOpt);
    }

    private async Task ApplyBrowserSettingsAndNotifyAsync(ScreenExtendSettingsUpdatePayload update)
    {
        if (_service == null) return;
        try
        {
            var (ok, error) = await _service.ApplyBrowserSettingsAsync(update).ConfigureAwait(false);
            _service.BrowserHub.OfferJson(JsonSerializer.Serialize(new
            {
                type = "settingsAck",
                ok,
                error
            }, JsonOpt));
            if (ok) PushBrowserUi();
        }
        catch (Exception ex)
        {
            try
            {
                _service.BrowserHub.OfferJson(JsonSerializer.Serialize(new
                {
                    type = "settingsAck",
                    ok = false,
                    error = ex.Message
                }, JsonOpt));
            }
            catch { /* ignore */ }
        }
    }

    private void StartStatsLoop()
    {
        StopStatsLoop();
        _statsCts = new CancellationTokenSource();
        var ct = _statsCts.Token;
        _ = Task.Run(async () =>
        {
            while (!ct.IsCancellationRequested && _hosting)
            {
                try
                {
                    await Task.Delay(1000, ct).ConfigureAwait(false);
                    if (_service == null || !_service.BrowserHub.IsPublishing) continue;
                    _service.BrowserHub.OfferJson(BuildStatsJson());
                    if (_service.TryGetHostSessionState(out _))
                        _service.BrowserHub.OfferJson(BuildStateJson());
                }
                catch (OperationCanceledException) { break; }
                catch { /* ignore */ }
            }
        }, ct);
    }

    private void StopStatsLoop()
    {
        try { _statsCts?.Cancel(); } catch { /* ignore */ }
        _statsCts = null;
    }

    private void HandleSubscribe(string peer, byte[] payload)
    {
        var msg = MessageCodec.DecodeJson<BrowserProjectionSubscribePayload>(payload);
        lock (_gate)
        {
            if (msg is { Active: true }) _subscribers.Add(peer);
            else _subscribers.Remove(peer);
        }

        if (msg is { Active: true })
            PushBrowserUi();
    }

    private async Task HandleAuthAsync(string peer, byte[] payload)
    {
        if (_service == null || _connections == null) return;
        var req = MessageCodec.DecodeJson<BrowserProjectionAuthPayload>(payload);
        if (req == null) return;
        var ok = _service.BrowserHub.TryAuth(req.Password, out var token, out var error);
        var result = new BrowserProjectionAuthResultPayload
        {
            RequestId = req.RequestId,
            Ok = ok,
            Token = ok ? token : null,
            Error = ok ? null : error
        };
        try
        {
            await _connections.SendToAsync(peer, MessageType.BrowserProjectionAuthResult,
                MessageCodec.JsonBytes(result)).ConfigureAwait(false);
        }
        catch { /* ignore */ }
    }

    private void HandleAuthResult(byte[] payload)
    {
        var result = MessageCodec.DecodeJson<BrowserProjectionAuthResultPayload>(payload);
        if (result == null || string.IsNullOrEmpty(result.RequestId)) return;
        if (_authWait.TryRemove(result.RequestId, out var tcs))
            tcs.TrySetResult(result);
    }

    private void HandleRemoteInput(byte[] payload)
    {
        if (_service == null) return;
        var input = MessageCodec.DecodeJson<ScreenExtendInputPayload>(payload);
        if (input != null)
            _service.AcceptBrowserInput(input);
    }

    private void HandleRemoteClipboard(byte[] payload)
    {
        if (_service == null) return;
        var msg = MessageCodec.DecodeJson<BrowserProjectionClipboardPayload>(payload);
        if (!string.IsNullOrEmpty(msg?.Text))
            _service.BrowserHub.AcceptClipboardText(msg.Text);
    }

    private void HandleRemoteControl(string peer, byte[] payload)
    {
        var msg = MessageCodec.DecodeJson<BrowserProjectionControlPayload>(payload);
        if (string.IsNullOrWhiteSpace(msg?.Json)) return;

        if (_remotes.TryGetValue(peer, out var remote))
        {
            remote.OfferJson(msg.Json);
            return;
        }

        if (_hosting)
            HandleViewerText(msg.Json);
    }

    private void HandleRemoteMedia(string peer, byte[] payload)
    {
        if (_remotes.TryGetValue(peer, out var remote))
            remote.Offer(payload);
    }

    private async Task HandleAnnounceAsync(string peer, byte[] payload)
    {
        if (_settings is not { ActAsRelayNode: true }) return;
        var ann = MessageCodec.DecodeJson<BrowserProjectionAnnouncePayload>(payload);
        if (ann == null) return;
        if (!ann.Active)
        {
            if (_remotes.TryRemove(peer, out var gone))
                gone.Close();
            if (!_hosting && _remotes.IsEmpty)
                await StopListeningAsync().ConfigureAwait(false);
            return;
        }

        _service ??= null;
        _connections ??= null;
        var remote = _remotes.GetOrAdd(peer, _ => new RemoteHost(peer));
        remote.MachineName = ann.MachineName ?? peer;
        await EnsureListeningAsync().ConfigureAwait(false);
        if (_connections != null)
        {
            try
            {
                await _connections.SendToAsync(peer, MessageType.BrowserProjectionSubscribe,
                    MessageCodec.JsonBytes(new BrowserProjectionSubscribePayload { Active = true }))
                    .ConfigureAwait(false);
            }
            catch { /* ignore */ }
        }

        _status?.Invoke($"浏览器投影：中继节点已为 {peer} 提供入口 http://本机:{CurrentPort}/?host={Uri.EscapeDataString(peer)}");
        if (!string.IsNullOrWhiteSpace(ann.DeviceId))
            StartRemoteUplink(peer, ann.DeviceId!);
    }

    private void StartRemoteUplink(string peer, string deviceId)
    {
        if (_settings == null) return;
        var urls = BrowserProjectionUrls.ListSignalingUplink(_settings);
        if (urls.Count == 0) return;
        var ct = _remoteCts.Token;
        foreach (var url in urls)
            _ = Task.Run(() => RemoteUplinkLoopAsync(url, peer, deviceId, ct), ct);
    }

    private async Task RemoteUplinkLoopAsync(string url, string peer, string deviceId, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested && _remotes.ContainsKey(peer))
        {
            try
            {
                using var ws = new ClientWebSocket();
                await ws.ConnectAsync(new Uri(url), ct).ConfigureAwait(false);
                var hello = JsonSerializer.Serialize(new
                {
                    type = "uplink",
                    deviceId,
                    roomKey = _settings!.SecurityKey,
                    name = peer
                }, JsonOpt);
                await SendTextAsync(ws, hello, ct).ConfigureAwait(false);

                if (!_remotes.TryGetValue(peer, out var remote)) break;
                var viewer = remote.AddViewer();
                try
                {
                    var recv = RemoteUplinkRecvAsync(ws, peer, ct);
                    while (!ct.IsCancellationRequested && ws.State == WebSocketState.Open)
                    {
                        var packet = await viewer.WaitAsync(ct).ConfigureAwait(false);
                        if (packet.Closed) break;
                        if (packet.Binary != null)
                            await ws.SendAsync(packet.Binary, WebSocketMessageType.Binary, true, ct).ConfigureAwait(false);
                        if (!string.IsNullOrEmpty(packet.Json))
                            await SendTextAsync(ws, packet.Json, ct).ConfigureAwait(false);
                    }

                    try { await recv.ConfigureAwait(false); } catch { /* ignore */ }
                }
                finally
                {
                    remote.RemoveViewer(viewer);
                }
            }
            catch (OperationCanceledException) { break; }
            catch
            {
                try { await Task.Delay(3000, ct).ConfigureAwait(false); } catch { break; }
            }
        }
    }

    private async Task RemoteUplinkRecvAsync(ClientWebSocket ws, string peer, CancellationToken ct)
    {
        var buf = new byte[64 * 1024];
        while (!ct.IsCancellationRequested && ws.State == WebSocketState.Open)
        {
            var result = await ws.ReceiveAsync(buf, ct).ConfigureAwait(false);
            if (result.MessageType == WebSocketMessageType.Close) break;
            if (result.MessageType != WebSocketMessageType.Text) continue;
            var json = Encoding.UTF8.GetString(buf, 0, result.Count);
            try
            {
                using var doc = JsonDocument.Parse(json);
                var type = doc.RootElement.TryGetProperty("type", out var t) ? t.GetString() : "";
                if (type == "auth")
                {
                    var password = doc.RootElement.TryGetProperty("password", out var p) ? p.GetString() : null;
                    var requestId = doc.RootElement.TryGetProperty("requestId", out var r) ? r.GetString() ?? "" : "";
                    var auth = await AskRemoteAuthAsync(peer, password).ConfigureAwait(false);
                    await SendTextAsync(ws, JsonSerializer.Serialize(new
                    {
                        type = "authResult",
                        requestId,
                        ok = auth.Ok,
                        token = auth.Token,
                        error = auth.Error
                    }, JsonOpt), ct).ConfigureAwait(false);
                    continue;
                }

                ForwardRemoteViewerText(peer, json);
            }
            catch { /* ignore */ }
        }
    }

    private async Task<BrowserProjectionAuthResultPayload> AskRemoteAuthAsync(string peer, string? password)
    {
        if (_connections == null)
            return new BrowserProjectionAuthResultPayload { Ok = false, Error = "中继节点未就绪" };
        var id = Guid.NewGuid().ToString("N");
        var tcs = new TaskCompletionSource<BrowserProjectionAuthResultPayload>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        _authWait[id] = tcs;
        try
        {
            await _connections.SendToAsync(peer, MessageType.BrowserProjectionAuth,
                MessageCodec.JsonBytes(new BrowserProjectionAuthPayload { RequestId = id, Password = password }))
                .ConfigureAwait(false);
            var done = await Task.WhenAny(tcs.Task, Task.Delay(8000)).ConfigureAwait(false);
            if (done != tcs.Task)
                return new BrowserProjectionAuthResultPayload { Ok = false, Error = "主机未响应安全密码校验" };
            return await tcs.Task.ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            return new BrowserProjectionAuthResultPayload { Ok = false, Error = ex.Message };
        }
        finally
        {
            _authWait.TryRemove(id, out _);
        }
    }

    private async Task PumpRemoteViewerAsync(RemoteHost remote, WebSocket socket, CancellationToken ct)
    {
        var viewer = remote.AddViewer();
        try
        {
            var hello = remote.LastHello
                        ?? "{\"type\":\"hello\",\"remoteControl\":false,\"audio\":false,\"clipboard\":false}";
            await SendTextAsync(socket, hello, ct).ConfigureAwait(false);
            if (!string.IsNullOrEmpty(remote.LastState))
                await SendTextAsync(socket, remote.LastState, ct).ConfigureAwait(false);
            var buf = new byte[64 * 1024];
            var recv = Task.Run(async () =>
            {
                while (!ct.IsCancellationRequested && socket.State == WebSocketState.Open)
                {
                    var result = await socket.ReceiveAsync(buf, ct).ConfigureAwait(false);
                    if (result.MessageType == WebSocketMessageType.Close) break;
                    if (result.MessageType != WebSocketMessageType.Text) continue;
                    var json = Encoding.UTF8.GetString(buf, 0, result.Count);
                    if (await TryReplyPingAsync(socket, json, ct).ConfigureAwait(false))
                        continue;
                    ForwardRemoteViewerText(remote.Peer, json);
                }
            }, ct);

            while (!ct.IsCancellationRequested && socket.State == WebSocketState.Open)
            {
                var packet = await viewer.WaitAsync(ct).ConfigureAwait(false);
                if (packet.Closed) break;
                if (packet.Binary != null)
                    await socket.SendAsync(packet.Binary, WebSocketMessageType.Binary, true, ct).ConfigureAwait(false);
                if (!string.IsNullOrEmpty(packet.Json))
                    await SendTextAsync(socket, packet.Json, ct).ConfigureAwait(false);
            }

            try { await recv.ConfigureAwait(false); } catch { /* ignore */ }
        }
        finally
        {
            remote.RemoveViewer(viewer);
        }
    }

    private void ForwardRemoteViewerText(string peer, string json)
    {
        if (_connections == null) return;
        try
        {
            using var doc = JsonDocument.Parse(json);
            var type = doc.RootElement.TryGetProperty("type", out var t) ? t.GetString() : "";
            if (type == "clipboard")
            {
                var text = doc.RootElement.TryGetProperty("text", out var tx) ? tx.GetString() : null;
                _ = _connections.SendToAsync(peer, MessageType.BrowserProjectionClipboard,
                    MessageCodec.JsonBytes(new BrowserProjectionClipboardPayload { Text = text }));
                return;
            }

            if (type is "input")
            {
                var input = JsonSerializer.Deserialize<ScreenExtendInputPayload>(json, JsonOpt);
                if (input == null) return;
                _ = _connections.SendToAsync(peer, MessageType.BrowserProjectionInput, MessageCodec.JsonBytes(input));
                return;
            }

            if (type is "settings" or "needJpeg")
            {
                _ = _connections.SendToAsync(peer, MessageType.BrowserProjectionControl,
                    MessageCodec.JsonBytes(new BrowserProjectionControlPayload { Json = json }));
            }
        }
        catch { /* ignore */ }
    }

    private async Task AnnounceAsync(bool active)
    {
        if (_connections == null || _settings == null) return;
        var payload = MessageCodec.JsonBytes(new BrowserProjectionAnnouncePayload
        {
            Active = active,
            Port = CurrentPort,
            DeviceId = _settings.EnsureRelayDeviceId(),
            MachineName = Environment.MachineName,
            LanUrls = active ? BrowserProjectionUrls.ListLanHttp(CurrentPort).ToList() : null
        });
        foreach (var peer in _connections.ListLivePeerNames())
        {
            try { await _connections.SendToAsync(peer, MessageType.BrowserProjectionAnnounce, payload).ConfigureAwait(false); }
            catch { /* ignore */ }
        }
    }

    private void StartUplink()
    {
        StopUplink();
        if (_settings == null || _service == null) return;
        var urls = BrowserProjectionUrls.ListSignalingUplink(_settings);
        if (urls.Count == 0) return;
        _uplinkCts = new CancellationTokenSource();
        var ct = _uplinkCts.Token;
        foreach (var url in urls)
            _ = Task.Run(() => UplinkLoopAsync(url, ct), ct);
    }

    private void StopUplink()
    {
        try { _uplinkCts?.Cancel(); } catch { /* ignore */ }
        _uplinkCts = null;
    }

    private async Task UplinkLoopAsync(string url, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested && _hosting)
        {
            try
            {
                using var ws = new ClientWebSocket();
                await ws.ConnectAsync(new Uri(url), ct).ConfigureAwait(false);
                var hello = JsonSerializer.Serialize(new
                {
                    type = "uplink",
                    deviceId = _settings!.EnsureRelayDeviceId(),
                    roomKey = _settings.SecurityKey,
                    name = Environment.MachineName
                }, JsonOpt);
                await SendTextAsync(ws, hello, ct).ConfigureAwait(false);
                _status?.Invoke("浏览器投影：已向信令登记观看入口");

                var send = UplinkSendLoopAsync(ws, ct);
                var recv = UplinkRecvLoopAsync(ws, ct);
                await Task.WhenAny(send, recv).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { break; }
            catch
            {
                try { await Task.Delay(3000, ct).ConfigureAwait(false); } catch { break; }
            }
        }
    }

    private async Task UplinkSendLoopAsync(ClientWebSocket ws, CancellationToken ct)
    {
        if (_service == null) return;
        var viewer = _service.BrowserHub.AddViewer("signaling");
        PushBrowserUi();
        try
        {
            while (!ct.IsCancellationRequested && ws.State == WebSocketState.Open)
            {
                var (bin, text, json, closed, reason) = await viewer.WaitAsync(ct).ConfigureAwait(false);
                if (closed)
                {
                    await SendTextAsync(ws, JsonSerializer.Serialize(new { type = "bye", reason }, JsonOpt), ct)
                        .ConfigureAwait(false);
                    break;
                }

                if (bin != null)
                    await ws.SendAsync(bin, WebSocketMessageType.Binary, true, ct).ConfigureAwait(false);
                if (json is { Length: > 0 })
                {
                    foreach (var item in json)
                        await SendTextAsync(ws, item, ct).ConfigureAwait(false);
                }

                if (!string.IsNullOrEmpty(text))
                    await SendTextAsync(ws, JsonSerializer.Serialize(new { type = "clipboard", text }, JsonOpt), ct)
                        .ConfigureAwait(false);
            }
        }
        finally
        {
            _service.BrowserHub.RemoveViewer(viewer);
        }
    }

    private async Task UplinkRecvLoopAsync(ClientWebSocket ws, CancellationToken ct)
    {
        var buf = new byte[64 * 1024];
        while (!ct.IsCancellationRequested && ws.State == WebSocketState.Open)
        {
            var result = await ws.ReceiveAsync(buf, ct).ConfigureAwait(false);
            if (result.MessageType == WebSocketMessageType.Close) break;
            if (result.MessageType != WebSocketMessageType.Text) continue;
            var json = Encoding.UTF8.GetString(buf, 0, result.Count);
            if (await TryReplyPingAsync(ws, json, ct).ConfigureAwait(false))
                continue;
            await HandleUplinkTextAsync(ws, json, ct).ConfigureAwait(false);
        }
    }

    private async Task HandleUplinkTextAsync(ClientWebSocket ws, string json, CancellationToken ct)
    {
        if (_service == null) return;
        try
        {
            using var doc = JsonDocument.Parse(json);
            var type = doc.RootElement.TryGetProperty("type", out var t) ? t.GetString() : "";
            if (type == "auth")
            {
                var password = doc.RootElement.TryGetProperty("password", out var p) ? p.GetString() : null;
                var requestId = doc.RootElement.TryGetProperty("requestId", out var r) ? r.GetString() : "";
                var ok = _service.BrowserHub.TryAuth(password, out var token, out var error);
                await SendTextAsync(ws, JsonSerializer.Serialize(new
                {
                    type = "authResult",
                    requestId,
                    ok,
                    token,
                    error
                }, JsonOpt), ct).ConfigureAwait(false);
                if (ok)
                {
                    await SendTextAsync(ws, _service.BrowserHub.HelloJson(), ct).ConfigureAwait(false);
                    await SendTextAsync(ws, BuildStateJson(), ct).ConfigureAwait(false);
                }

                return;
            }

            HandleViewerText(json);
        }
        catch { /* ignore */ }
    }

    private static async Task SendTextAsync(WebSocket socket, string text, CancellationToken ct)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        await socket.SendAsync(bytes, WebSocketMessageType.Text, true, ct).ConfigureAwait(false);
    }

    private static async Task CloseAsync(WebSocket socket, string reason)
    {
        try
        {
            await SendTextAsync(socket, JsonSerializer.Serialize(new { type = "bye", reason }), CancellationToken.None)
                .ConfigureAwait(false);
            await socket.CloseAsync(WebSocketCloseStatus.PolicyViolation, reason, CancellationToken.None)
                .ConfigureAwait(false);
        }
        catch { /* ignore */ }
    }

    private sealed class AuthBody
    {
        public string? Password { get; set; }
        public string? Host { get; set; }
    }

    private sealed class RemoteHost
    {
        private readonly ConcurrentDictionary<Guid, RemoteViewer> _viewers = new();
        private byte[]? _last;

        public RemoteHost(string peer) => Peer = peer;
        public string Peer { get; }
        public string MachineName { get; set; } = "";
        public string? LastHello { get; private set; }
        public string? LastState { get; private set; }

        public void Offer(byte[] packet)
        {
            if (packet.Length <= 4 || packet[4] != BrowserProjectionWire.KindAudio)
                _last = packet;
            foreach (var v in _viewers.Values)
                v.Offer(packet);
        }

        public void OfferJson(string json)
        {
            if (string.IsNullOrWhiteSpace(json)) return;
            try
            {
                using var doc = JsonDocument.Parse(json);
                var type = doc.RootElement.TryGetProperty("type", out var t) ? t.GetString() : "";
                if (type == "hello") LastHello = json;
                else if (type == "state") LastState = json;
            }
            catch { /* ignore */ }

            foreach (var v in _viewers.Values)
                v.OfferJson(json);
        }

        public RemoteViewer AddViewer()
        {
            var v = new RemoteViewer();
            _viewers[v.Id] = v;
            if (_last != null) v.Offer(_last);
            return v;
        }

        public void RemoveViewer(RemoteViewer viewer) => _viewers.TryRemove(viewer.Id, out _);

        public void Close()
        {
            foreach (var v in _viewers.Values)
                v.Close();
        }
    }

    private readonly record struct RemotePacket(byte[]? Binary, string? Json, bool Closed);

    private sealed class RemoteViewer
    {
        private readonly object _gate = new();
        private byte[]? _latestVideo;
        private readonly Queue<byte[]> _audio = new();
        private readonly Queue<string> _json = new();
        private bool _closed;
        private TaskCompletionSource _pulse = NewPulse();
        public Guid Id { get; } = Guid.NewGuid();

        public void Offer(byte[]? packet)
        {
            if (packet == null) return;
            lock (_gate)
            {
                if (_closed) return;
                if (packet.Length > 4 && packet[4] == BrowserProjectionWire.KindAudio)
                {
                    _audio.Enqueue(packet);
                }
                else
                {
                    _latestVideo = packet;
                }

                _pulse.TrySetResult();
            }
        }

        public void OfferJson(string json)
        {
            lock (_gate)
            {
                if (_closed) return;
                _json.Enqueue(json);
                _pulse.TrySetResult();
            }
        }

        public void Close()
        {
            lock (_gate)
            {
                _closed = true;
                _pulse.TrySetResult();
            }
        }

        public async Task<RemotePacket> WaitAsync(CancellationToken ct)
        {
            Task wait;
            lock (_gate)
            {
                if (_latestVideo != null || _audio.Count > 0 || _json.Count > 0 || _closed)
                    return Take_NoLock();
                wait = _pulse.Task;
            }

            try { await wait.WaitAsync(ct).ConfigureAwait(false); }
            catch { return new RemotePacket(null, null, true); }
            lock (_gate) return Take_NoLock();
        }

        private RemotePacket Take_NoLock()
        {
            byte[]? p;
            if (_audio.Count > 0)
                p = _audio.Dequeue();
            else
            {
                p = _latestVideo;
                _latestVideo = null;
            }

            var json = _json.Count == 0 ? null : _json.Dequeue();
            _pulse = NewPulse();
            return new RemotePacket(p, json, _closed);
        }

        private static TaskCompletionSource NewPulse()
            => new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private static bool IsPortListening(int port)
    {
        try
        {
            foreach (var ep in IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners())
            {
                if (ep.Port == port) return true;
            }
        }
        catch
        {
            /* ignore */
        }

        return false;
    }
}
