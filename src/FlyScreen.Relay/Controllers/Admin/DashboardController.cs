using System.Text.Json;
using System.Text.Json.Serialization;
using FlyScreen.Relay.Infrastructure;
using FlyScreen.Relay.Options;
using FlyScreen.Relay.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace FlyScreen.Relay.Controllers.Admin;

/// <summary>看板快照与实时推送（REST + SSE）。</summary>
[ApiController]
[RelayScope(RelayScope.Admin)]
[Route("api/dashboard")]
public sealed class DashboardController(
    IOptionsMonitor<RelayOptions> opt,
    AdminCatalog catalog,
    RelaySessionManager sessions,
    RelayStats stats,
    SignalLog signals,
    AdminChangeNotifier changes) : ControllerBase
{
    private static readonly JsonSerializerOptions StreamJson = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    /// <summary>GET /api/dashboard — 当前看板快照。</summary>
    [HttpGet]
    public IActionResult Get()
        => Ok(AdminDashboard.Build(opt, catalog, sessions, stats, signals: signals));

    /// <summary>
    /// GET /api/dashboard/stream — SSE。设备注册/离线、会话开闭立即推送，
    /// 流量等指标最多 1s 兜底一帧。
    /// </summary>
    [HttpGet("stream")]
    public async Task Stream(CancellationToken ct)
    {
        Response.Headers.ContentType = "text/event-stream; charset=utf-8";
        Response.Headers.CacheControl = "no-cache, no-store";
        Response.Headers.Connection = "keep-alive";
        Response.Headers["X-Accel-Buffering"] = "no";

        try
        {
            while (!ct.IsCancellationRequested)
            {
                var seen = changes.Version;
                try
                {
                    var snapshot = AdminDashboard.Build(
                        opt, catalog, sessions, stats,
                        includeRoomDevices: true, revision: seen, signals: signals);
                    var json = JsonSerializer.Serialize(snapshot, StreamJson);
                    await Response.WriteAsync("event: dashboard\ndata: ", ct).ConfigureAwait(false);
                    await Response.WriteAsync(json, ct).ConfigureAwait(false);
                    await Response.WriteAsync("\n\n", ct).ConfigureAwait(false);
                    await Response.Body.FlushAsync(ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch
                {
                    // 单帧组包失败不拆掉 SSE，下一拍再试
                    try { await Task.Delay(500, ct).ConfigureAwait(false); }
                    catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                }

                // 发送期间又有注册/离线等变化则立刻再推；否则最多等 1s（刷新流量等计数）
                if (changes.Version == seen)
                    await changes.WaitAsync(TimeSpan.FromSeconds(1), ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // 客户端断开
        }
    }
}