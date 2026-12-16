using System.Text.Json;
using System.Text.Json.Serialization;
using FlyScreen.Relay.Infrastructure;
using FlyScreen.Relay.Services;
using Microsoft.AspNetCore.Mvc;

namespace FlyScreen.Relay.Controllers.Admin;

/// <summary>房间网络拓扑：单次快照 + SSE 增量推送（管理口专用）。</summary>
[ApiController]
[RelayScope(RelayScope.Admin)]
[Route("api/rooms/{roomId}/topology")]
public sealed class TopologyController(RoomTopologyBuilder builder, AdminChangeNotifier changes) : ControllerBase
{
    private static readonly JsonSerializerOptions StreamJson = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    /// <summary>GET /api/rooms/{roomId}/topology — 当前拓扑快照。</summary>
    [HttpGet]
    public IActionResult Get(string roomId)
    {
        var snapshot = builder.Build(roomId, changes.Version);
        return snapshot is null
            ? NotFound(new { error = "not_found", message = "房间不存在" })
            : Ok(snapshot);
    }

    /// <summary>
    /// GET /api/rooms/{roomId}/topology/stream — SSE。设备/连接/上报变化立即推，
    /// RTT 等指标最多 2s 兜底一帧。
    /// </summary>
    [HttpGet("stream")]
    public async Task Stream(string roomId, CancellationToken ct)
    {
        Response.Headers.ContentType = "text/event-stream; charset=utf-8";
        Response.Headers.CacheControl = "no-cache, no-store";
        Response.Headers.Connection = "keep-alive";
        Response.Headers["X-Accel-Buffering"] = "no";

        long lastRevision = 0;
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var seen = changes.Version;
                try
                {
                    var snapshot = builder.Build(roomId, seen);
                    if (snapshot is null)
                    {
                        await Response.WriteAsync("event: gone\ndata: {\"error\":\"not_found\"}\n\n", ct)
                            .ConfigureAwait(false);
                        await Response.Body.FlushAsync(ct).ConfigureAwait(false);
                        return;
                    }

                    if (snapshot.Revision != lastRevision)
                    {
                        lastRevision = snapshot.Revision;
                        var json = JsonSerializer.Serialize(snapshot, StreamJson);
                        await Response.WriteAsync("event: topology\ndata: ", ct).ConfigureAwait(false);
                        await Response.WriteAsync(json, ct).ConfigureAwait(false);
                        await Response.WriteAsync("\n\n", ct).ConfigureAwait(false);
                        await Response.Body.FlushAsync(ct).ConfigureAwait(false);
                    }
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch
                {
                    try { await Task.Delay(500, ct).ConfigureAwait(false); }
                    catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                }

                if (changes.Version == seen)
                    await changes.WaitAsync(TimeSpan.FromSeconds(2), ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // 客户端关闭页面
        }
    }
}
