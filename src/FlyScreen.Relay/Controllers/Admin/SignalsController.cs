using FlyScreen.Relay.Infrastructure;
using FlyScreen.Relay.Models;
using FlyScreen.Relay.Services;
using Microsoft.AspNetCore.Mvc;

namespace FlyScreen.Relay.Controllers.Admin;

/// <summary>信令审计日志（记录/查询/清理）。</summary>
[ApiController]
[RelayScope(RelayScope.Admin)]
[Route("api/signals")]
public sealed class SignalsController(SignalLog signals) : ControllerBase
{
    /// <summary>GET /api/signals?limit=100 — 最近的信令摘要。</summary>
    [HttpGet]
    public IActionResult List([FromQuery] int? limit)
        => Ok(new { signals = signals.ListSummaries(limit ?? 100) });

    /// <summary>GET /api/signals/{id} — 单条信令详情。</summary>
    [HttpGet("{id}")]
    public IActionResult Get(string id)
    {
        var row = signals.Find(id);
        return row is null
            ? NotFound(new { error = "not_found", message = "信令记录不存在或已过期" })
            : Ok(row);
    }

    /// <summary>POST /api/signals/batch-delete — 批量删除。</summary>
    [HttpPost("batch-delete")]
    public IActionResult BatchDelete([FromBody] BatchIdsBody body)
        => Ok(new { ok = true, deleted = signals.DeleteMany(body.Ids ?? []) });

    /// <summary>POST /api/signals/clear — 清空。</summary>
    [HttpPost("clear")]
    public IActionResult Clear()
        => Ok(new { ok = true, cleared = signals.Clear() });
}