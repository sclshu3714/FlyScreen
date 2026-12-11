using FlyScreen.Relay.Infrastructure;
using FlyScreen.Relay.Options;
using FlyScreen.Relay.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace FlyScreen.Relay.Controllers.Admin;

/// <summary>管理口健康检查。</summary>
[ApiController]
[RelayScope(RelayScope.Admin)]
[Route("api/health")]
public sealed class HealthController(
    IOptionsMonitor<RelayOptions> opt,
    DeviceRegistry devices,
    AdminCatalog catalog,
    RelaySessionManager sessions,
    RelayStats stats) : ControllerBase
{
    [HttpGet]
    public IActionResult Get()
    {
        var rooms = catalog.ListRooms(includeDevices: false);
        return Ok(new
        {
            ok = true,
            server = opt.CurrentValue.ServerName,
            startedAt = stats.StartedAt,
            uptimeSec = (long)(DateTimeOffset.UtcNow - stats.StartedAt).TotalSeconds,
            devices = devices.OnlineCount,
            registeredDevices = rooms.Sum(r => r.DeviceCount),
            rooms = rooms.Count,
            sessions = sessions.ActiveCount,
            relayBytes = stats.RelayBytes,
            signals = stats.SignalsForwarded
        });
    }
}