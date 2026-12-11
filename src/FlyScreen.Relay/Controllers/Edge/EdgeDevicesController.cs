using FlyScreen.Relay.Infrastructure;
using FlyScreen.Relay.Services;
using Microsoft.AspNetCore.Mvc;

namespace FlyScreen.Relay.Controllers.Edge;

/// <summary>边缘口：设备发现。</summary>
[ApiController]
[RelayScope(RelayScope.Edge)]
[Route("v1")]
public sealed class EdgeDevicesController(DeviceRegistry devices) : ControllerBase
{
    /// <summary>
    /// GET /v1/devices?roomKey=... — 指定房间（由 roomKey 哈希得到）的在线设备。
    /// roomKey 也可放在 X-Room-Key 头。
    /// </summary>
    [HttpGet("devices")]
    public IActionResult ListRoom([FromQuery] string? roomKey)
    {
        var key = roomKey
                  ?? Request.Headers["X-Room-Key"].FirstOrDefault()
                  ?? "";
        var roomId = DeviceRegistry.HashRoomKey(key);
        var list = devices.ListRoom(roomId);
        return Ok(new { roomId, count = list.Count, devices = list });
    }

    /// <summary>GET /v1/discover — 本机局域网内全部在线设备。</summary>
    [HttpGet("discover")]
    public IActionResult Discover()
    {
        var list = devices.ListAll();
        return Ok(new { count = list.Count, devices = list });
    }
}