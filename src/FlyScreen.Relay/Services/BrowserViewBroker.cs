using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using FlyScreen.Relay.Models;
using FlyScreen.WebGateway;

namespace FlyScreen.Relay.Services;

/// <summary>信令边缘口上的浏览器投影转发。管理口 9080 不走这里。</summary>
public sealed class BrowserViewBroker
{
    private readonly DeviceRegistry _devices;
    private readonly ConcurrentDictionary<string, HostUplink> _uplinks = new(StringComparer.OrdinalIgnoreCase);
    private readonly ILogger<BrowserViewBroker> _log;

    public BrowserViewBroker(DeviceRegistry devices, ILogger<BrowserViewBroker> log)
    {
        _devices = devices;
        _log = log;
    }

    public IResult ListHosts()
    {
        var hosts = _uplinks.Values
            .Select(u => new { deviceId = u.DeviceId, name = u.Name })
            .ToList();
        return Results.Json(new { hosts });
    }

    public async Task HandleIndexAsync(HttpContext ctx)
    {
        var device = ctx.Request.Query["device"].ToString();
        if (string.IsNullOrWhiteSpace(device))
        {
            ctx.Response.ContentType = "text/html; charset=utf-8";
            await ctx.Response.WriteAsync(BrowserViewAssets.SignalingIndexHtml).ConfigureAwait(false);
            return;
        }

        ctx.Response.ContentType = "text/html; charset=utf-8";
        await ctx.Response.WriteAsync(BrowserViewAssets.Html).ConfigureAwait(false);
    }

    public async Task HandleUplinkAsync(HttpContext ctx)
    {
        if (!ctx.WebSockets.IsWebSocketRequest)
        {
            ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }

        using var socket = await ctx.WebSockets.AcceptWebSocketAsync().ConfigureAwait(false);
        var buf = new byte[256 * 1024];
        HostUplink? uplink = null;
        try
        {
            while (socket.State == WebSocketState.Open)
            {
                var result = await ReceiveFullAsync(socket, buf, ctx.RequestAborted).ConfigureAwait(false);
                if (result is null || result.Value.Type == WebSocketMessageType.Close) break;

                if (uplink == null)
                {
                    if (result.Value.Type != WebSocketMessageType.Text) continue;
                    var json = Encoding.UTF8.GetString(buf, 0, result.Value.Count);
                    if (!TryAcceptUplink(json, socket, out uplink, out var error))
                    {
                        await SendTextAsync(socket, JsonSerializer.Serialize(new { type = "bye", reason = error }),
                            ctx.RequestAborted).ConfigureAwait(false);
                        break;
                    }

                    _uplinks[uplink.DeviceId] = uplink;
                    _log.LogInformation("浏览器投影 uplink {Device} {Name}", uplink.DeviceId, uplink.Name);
                    continue;
                }

                if (result.Value.Type == WebSocketMessageType.Binary)
                {
                    var packet = buf.AsSpan(0, result.Value.Count).ToArray();
                    await uplink.BroadcastBinaryAsync(packet, ctx.RequestAborted).ConfigureAwait(false);
                    continue;
                }

                var text = Encoding.UTF8.GetString(buf, 0, result.Value.Count);
                await HandleHostTextAsync(uplink, text, ctx.RequestAborted).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) { /* ignore */ }
        catch (WebSocketException) { /* ignore */ }
        finally
        {
            if (uplink != null)
            {
                _uplinks.TryRemove(uplink.DeviceId, out _);
                await uplink.CloseViewersAsync("主机已结束投影").ConfigureAwait(false);
            }
        }
    }

    public async Task HandleViewerAsync(HttpContext ctx)
    {
        if (!ctx.WebSockets.IsWebSocketRequest)
        {
            ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }

        var deviceId = ctx.Request.Query["device"].ToString();
        if (string.IsNullOrWhiteSpace(deviceId))
            deviceId = ctx.Request.Query["host"].ToString();
        using var socket = await ctx.WebSockets.AcceptWebSocketAsync().ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(deviceId) || !_uplinks.TryGetValue(deviceId, out var uplink))
        {
            await SendTextAsync(socket, "{\"type\":\"bye\",\"reason\":\"主机未开启浏览器投影\"}", ctx.RequestAborted)
                .ConfigureAwait(false);
            return;
        }

        var viewer = uplink.AddViewer(socket);
        var buf = new byte[64 * 1024];
        try
        {
            while (socket.State == WebSocketState.Open)
            {
                var result = await ReceiveFullAsync(socket, buf, ctx.RequestAborted).ConfigureAwait(false);
                if (result is null || result.Value.Type == WebSocketMessageType.Close) break;
                if (result.Value.Type != WebSocketMessageType.Text) continue;
                var json = Encoding.UTF8.GetString(buf, 0, result.Value.Count);
                await HandleViewerTextAsync(uplink, viewer, json, ctx.RequestAborted).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) { /* ignore */ }
        catch (WebSocketException) { /* ignore */ }
        finally
        {
            uplink.RemoveViewer(viewer);
        }
    }

    private bool TryAcceptUplink(string json, WebSocket socket, out HostUplink uplink, out string error)
    {
        uplink = null!;
        error = "登记失败";
        try
        {
            using var doc = JsonDocument.Parse(json);
            var type = doc.RootElement.TryGetProperty("type", out var t) ? t.GetString() : "";
            var deviceId = doc.RootElement.TryGetProperty("deviceId", out var d) ? d.GetString() : "";
            var roomKey = doc.RootElement.TryGetProperty("roomKey", out var k) ? k.GetString() : "";
            var name = doc.RootElement.TryGetProperty("name", out var n) ? n.GetString() : deviceId;
            if (!string.Equals(type, "uplink", StringComparison.OrdinalIgnoreCase)
                || string.IsNullOrWhiteSpace(deviceId))
            {
                error = "登记参数无效";
                return false;
            }

            if (!_devices.TryGetByDeviceId(deviceId, out var live) || live is null)
            {
                error = "主机未在信令注册";
                return false;
            }

            var room = DeviceRegistry.HashRoomKey(roomKey ?? "");
            if (!string.Equals(room, live.RoomId, StringComparison.OrdinalIgnoreCase))
            {
                error = "房间校验失败";
                return false;
            }

            uplink = new HostUplink(deviceId, name ?? deviceId, socket);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private async Task HandleViewerTextAsync(HostUplink uplink, ViewSocket viewer, string json, CancellationToken ct)
    {
        using var doc = JsonDocument.Parse(json);
        var type = doc.RootElement.TryGetProperty("type", out var t) ? t.GetString() : "";
        if (type == "auth")
        {
            var password = doc.RootElement.TryGetProperty("password", out var p) ? p.GetString() : null;
            var requestId = Guid.NewGuid().ToString("N");
            viewer.PendingAuth = requestId;
            var payload = JsonSerializer.Serialize(new { type = "auth", requestId, password });
            await uplink.SendTextAsync(payload, ct).ConfigureAwait(false);
            return;
        }

        if (!viewer.Authed) return;
        await uplink.SendTextAsync(json, ct).ConfigureAwait(false);
    }

    private async Task HandleHostTextAsync(HostUplink uplink, string json, CancellationToken ct)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var type = doc.RootElement.TryGetProperty("type", out var t) ? t.GetString() : "";
            if (type == "authResult")
            {
                var requestId = doc.RootElement.TryGetProperty("requestId", out var r) ? r.GetString() : "";
                var ok = doc.RootElement.TryGetProperty("ok", out var o) && o.GetBoolean();
                var token = doc.RootElement.TryGetProperty("token", out var tok) ? tok.GetString() : "";
                foreach (var v in uplink.Viewers)
                {
                    if (!string.Equals(v.PendingAuth, requestId, StringComparison.Ordinal)) continue;
                    v.PendingAuth = null;
                    v.Authed = ok;
                    v.Token = token;
                    await SendTextAsync(v.Socket, json, ct).ConfigureAwait(false);
                    if (ok)
                        await SendTextAsync(v.Socket, "{\"type\":\"hello\",\"remoteControl\":true,\"audio\":true,\"clipboard\":true}", ct)
                            .ConfigureAwait(false);
                }

                return;
            }

            foreach (var v in uplink.Viewers)
            {
                if (!v.Authed) continue;
                await SendTextAsync(v.Socket, json, ct).ConfigureAwait(false);
            }
        }
        catch { /* ignore */ }
    }

    private static async Task SendTextAsync(WebSocket socket, string text, CancellationToken ct)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        await socket.SendAsync(bytes, WebSocketMessageType.Text, true, ct).ConfigureAwait(false);
    }

    private static async Task<(WebSocketMessageType Type, int Count)?> ReceiveFullAsync(
        WebSocket socket, byte[] buffer, CancellationToken ct)
    {
        var count = 0;
        WebSocketMessageType type = WebSocketMessageType.Text;
        while (true)
        {
            if (count >= buffer.Length) return (type, count);
            var result = await socket.ReceiveAsync(buffer.AsMemory(count, buffer.Length - count), ct)
                .ConfigureAwait(false);
            type = result.MessageType;
            count += result.Count;
            if (result.EndOfMessage || result.MessageType == WebSocketMessageType.Close)
                return (type, count);
        }
    }

    private sealed class HostUplink
    {
        private readonly ConcurrentDictionary<Guid, ViewSocket> _viewers = new();
        private readonly SemaphoreSlim _send = new(1, 1);

        public HostUplink(string deviceId, string name, WebSocket socket)
        {
            DeviceId = deviceId;
            Name = name;
            Socket = socket;
        }

        public string DeviceId { get; }
        public string Name { get; }
        public WebSocket Socket { get; }
        public IEnumerable<ViewSocket> Viewers => _viewers.Values;

        public ViewSocket AddViewer(WebSocket socket)
        {
            var v = new ViewSocket(socket);
            _viewers[v.Id] = v;
            return v;
        }

        public void RemoveViewer(ViewSocket viewer) => _viewers.TryRemove(viewer.Id, out _);

        public async Task SendTextAsync(string text, CancellationToken ct)
        {
            var bytes = Encoding.UTF8.GetBytes(text);
            await _send.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                if (Socket.State == WebSocketState.Open)
                    await Socket.SendAsync(bytes, WebSocketMessageType.Text, true, ct).ConfigureAwait(false);
            }
            finally { _send.Release(); }
        }

        public async Task BroadcastBinaryAsync(byte[] packet, CancellationToken ct)
        {
            foreach (var v in _viewers.Values)
            {
                if (!v.Authed || v.Socket.State != WebSocketState.Open) continue;
                try
                {
                    await v.Socket.SendAsync(packet, WebSocketMessageType.Binary, true, ct).ConfigureAwait(false);
                }
                catch { /* ignore */ }
            }
        }

        public async Task CloseViewersAsync(string reason)
        {
            var json = JsonSerializer.Serialize(new { type = "bye", reason });
            foreach (var v in _viewers.Values)
            {
                try { await BrowserViewBroker.SendTextAsync(v.Socket, json, CancellationToken.None).ConfigureAwait(false); }
                catch { /* ignore */ }
            }

            _viewers.Clear();
        }
    }

    private sealed class ViewSocket
    {
        public ViewSocket(WebSocket socket) => Socket = socket;
        public Guid Id { get; } = Guid.NewGuid();
        public WebSocket Socket { get; }
        public bool Authed { get; set; }
        public string? Token { get; set; }
        public string? PendingAuth { get; set; }
    }
}
