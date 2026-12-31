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
/// 本机浏览器投影网关。默认不监听；开启投影或作为中继节点收到宣告后才占用 15157。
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
    private bool _hosting;
    private readonly CancellationTokenSource _remoteCts = new();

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
        await EnsureListeningAsync().ConfigureAwait(false);
        service.BrowserHub.PackedMedia -= OnPackedMedia;
        service.BrowserHub.PackedMedia += OnPackedMedia;
        service.BrowserHub.ClipboardText -= OnClipboardText;
        service.BrowserHub.ClipboardText += OnClipboardText;
        StartUplink();
        await AnnounceAsync(true).ConfigureAwait(false);
        var deviceId = settings.EnsureRelayDeviceId();
        var lan = BrowserProjectionUrls.ListLanHttp();
        var sig = BrowserProjectionUrls.ListSignalingView(settings, deviceId);
        status?.Invoke("浏览器投影：" + BrowserProjectionUrls.Describe(lan, sig) + "。打开后须输入安全密码。");
    }

    public async Task StopHostAsync()
    {
        _hosting = false;
        try { await AnnounceAsync(false).ConfigureAwait(false); } catch { /* ignore */ }
        StopUplink();
        if (_service != null)
        {
            _service.BrowserHub.PackedMedia -= OnPackedMedia;
            _service.BrowserHub.ClipboardText -= OnClipboardText;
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
        }
    }

    public async ValueTask DisposeAsync()
    {
        await StopHostAsync().ConfigureAwait(false);
        _remotes.Clear();
        await StopListeningAsync().ConfigureAwait(false);
    }

    private async Task EnsureListeningAsync()
    {
        lock (_gate)
        {
            if (_app != null) return;
        }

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
            k.Listen(IPAddress.Any, BrowserProjectionHub.DefaultPort);
        });
        var app = builder.Build();
        app.UseWebSockets(new WebSocketOptions { KeepAliveInterval = TimeSpan.FromSeconds(20) });
        app.MapGet("/", () => Results.Content(BrowserViewAssets.Html, "text/html; charset=utf-8"));
        app.MapGet("/health", () => Results.Json(new { ok = true, hosting = _hosting }));
        app.MapPost("/auth", AuthAsync);
        app.Map("/ws", HandleViewerSocketAsync);
        await app.StartAsync().ConfigureAwait(false);
        if (!IsPortListening(BrowserProjectionHub.DefaultPort))
        {
            try { await app.StopAsync().ConfigureAwait(false); } catch { /* ignore */ }
            try { await app.DisposeAsync().ConfigureAwait(false); } catch { /* ignore */ }
            throw new InvalidOperationException($"浏览器投影网关未能监听 {BrowserProjectionHub.DefaultPort}");
        }

        lock (_gate) _app = app;
        _status?.Invoke($"浏览器投影：网关已监听 {BrowserProjectionHub.DefaultPort}");
    }

    private async Task StopListeningAsync()
    {
        WebApplication? app;
        lock (_gate)
        {
            app = _app;
            _app = null;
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
            var recv = ReceiveViewerLoopAsync(socket, viewer, ctx.RequestAborted);
            while (!ctx.RequestAborted.IsCancellationRequested && socket.State == WebSocketState.Open)
            {
                var (bin, text, closed, reason) = await viewer.WaitAsync(ctx.RequestAborted).ConfigureAwait(false);
                if (closed)
                {
                    await SendTextAsync(socket, JsonSerializer.Serialize(new { type = "bye", reason }, JsonOpt),
                        ctx.RequestAborted).ConfigureAwait(false);
                    break;
                }

                if (bin != null)
                    await socket.SendAsync(bin, WebSocketMessageType.Binary, true, ctx.RequestAborted)
                        .ConfigureAwait(false);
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
            HandleViewerText(json);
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

    private void HandleSubscribe(string peer, byte[] payload)
    {
        var msg = MessageCodec.DecodeJson<BrowserProjectionSubscribePayload>(payload);
        lock (_gate)
        {
            if (msg is { Active: true }) _subscribers.Add(peer);
            else _subscribers.Remove(peer);
        }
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

        _status?.Invoke($"浏览器投影：中继节点已为 {peer} 提供入口 http://本机:{BrowserProjectionHub.DefaultPort}/?host={Uri.EscapeDataString(peer)}");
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
                        if (packet == null) break;
                        await ws.SendAsync(packet, WebSocketMessageType.Binary, true, ct).ConfigureAwait(false);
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
            await SendTextAsync(socket, "{\"type\":\"hello\",\"remoteControl\":true,\"audio\":true,\"clipboard\":true}", ct)
                .ConfigureAwait(false);
            var buf = new byte[64 * 1024];
            var recv = Task.Run(async () =>
            {
                while (!ct.IsCancellationRequested && socket.State == WebSocketState.Open)
                {
                    var result = await socket.ReceiveAsync(buf, ct).ConfigureAwait(false);
                    if (result.MessageType == WebSocketMessageType.Close) break;
                    if (result.MessageType != WebSocketMessageType.Text) continue;
                    var json = Encoding.UTF8.GetString(buf, 0, result.Count);
                    ForwardRemoteViewerText(remote.Peer, json);
                }
            }, ct);

            while (!ct.IsCancellationRequested && socket.State == WebSocketState.Open)
            {
                var packet = await viewer.WaitAsync(ct).ConfigureAwait(false);
                if (packet == null) break;
                await socket.SendAsync(packet, WebSocketMessageType.Binary, true, ct).ConfigureAwait(false);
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

            if (type != "input") return;
            var input = JsonSerializer.Deserialize<ScreenExtendInputPayload>(json, JsonOpt);
            if (input == null) return;
            _ = _connections.SendToAsync(peer, MessageType.BrowserProjectionInput, MessageCodec.JsonBytes(input));
        }
        catch { /* ignore */ }
    }

    private async Task AnnounceAsync(bool active)
    {
        if (_connections == null || _settings == null) return;
        var payload = MessageCodec.JsonBytes(new BrowserProjectionAnnouncePayload
        {
            Active = active,
            Port = BrowserProjectionHub.DefaultPort,
            DeviceId = _settings.EnsureRelayDeviceId(),
            MachineName = Environment.MachineName,
            LanUrls = active ? BrowserProjectionUrls.ListLanHttp().ToList() : null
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
        try
        {
            while (!ct.IsCancellationRequested && ws.State == WebSocketState.Open)
            {
                var (bin, text, closed, reason) = await viewer.WaitAsync(ct).ConfigureAwait(false);
                if (closed)
                {
                    await SendTextAsync(ws, JsonSerializer.Serialize(new { type = "bye", reason }, JsonOpt), ct)
                        .ConfigureAwait(false);
                    break;
                }

                if (bin != null)
                    await ws.SendAsync(bin, WebSocketMessageType.Binary, true, ct).ConfigureAwait(false);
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

        public void Offer(byte[] packet)
        {
            _last = packet;
            foreach (var v in _viewers.Values)
                v.Offer(packet);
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
                v.Offer(null);
        }
    }

    private sealed class RemoteViewer
    {
        private readonly object _gate = new();
        private byte[]? _latest;
        private TaskCompletionSource _pulse = NewPulse();
        public Guid Id { get; } = Guid.NewGuid();

        public void Offer(byte[]? packet)
        {
            lock (_gate)
            {
                _latest = packet;
                _pulse.TrySetResult();
            }
        }

        public async Task<byte[]?> WaitAsync(CancellationToken ct)
        {
            Task wait;
            lock (_gate)
            {
                if (_latest != null) return Take_NoLock();
                wait = _pulse.Task;
            }

            try { await wait.WaitAsync(ct).ConfigureAwait(false); }
            catch { return null; }
            lock (_gate) return Take_NoLock();
        }

        private byte[]? Take_NoLock()
        {
            var p = _latest;
            _latest = null;
            _pulse = NewPulse();
            return p;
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
