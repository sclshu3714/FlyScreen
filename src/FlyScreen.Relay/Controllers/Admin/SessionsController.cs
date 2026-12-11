using FlyScreen.Relay.Infrastructure;
using FlyScreen.Relay.Models;
using FlyScreen.Relay.Services;
using Microsoft.AspNetCore.Mvc;

namespace FlyScreen.Relay.Controllers.Admin;

/// <summary>中继会话资源：关闭 / 批量关闭 / 全部关闭。</summary>
[ApiController]
[RelayScope(RelayScope.Admin)]
[Route("api/sessions")]
public sealed class SessionsController(RelaySessionManager sessions) : ControllerBase
{
    /// <summary>POST /api/sessions/{sessionId}/close — 关闭单个会话。</summary>
    [HttpPost("{sessionId}/close")]
    public IActionResult Close(string sessionId)
    {
        if (!sessions.TryGet(sessionId, out var session) || session is null)
            return NotFound(new { ok = false, error = "not_found" });

        sessions.Close(sessionId, "admin");
        return Ok(new { ok = true, closed = sessionId });
    }

    /// <summary>POST /api/sessions/batch-close — 批量关闭。</summary>
    [HttpPost("batch-close")]
    public IActionResult BatchClose([FromBody] BatchIdsBody body)
        => Ok(new { ok = true, closed = sessions.CloseMany(body.Ids ?? []) });

    /// <summary>POST /api/sessions/clear — 关闭全部会话。</summary>
    [HttpPost("clear")]
    public IActionResult Clear()
        => Ok(new { ok = true, closed = sessions.CloseAll() });
}