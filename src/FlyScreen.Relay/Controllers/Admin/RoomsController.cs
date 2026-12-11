using FlyScreen.Relay.Infrastructure;
using FlyScreen.Relay.Models;
using FlyScreen.Relay.Services;
using Microsoft.AspNetCore.Mvc;

namespace FlyScreen.Relay.Controllers.Admin;

/// <summary>房间资源：查询 / 删除 / 批量删除 / 清空。</summary>
[ApiController]
[RelayScope(RelayScope.Admin)]
[Route("api/rooms")]
public sealed class RoomsController(DeviceRegistry devices, AdminCatalog catalog) : ControllerBase
{
    /// <summary>GET /api/rooms — 房间列表（不含设备明细）。</summary>
    [HttpGet]
    public IActionResult List()
        => Ok(new { rooms = catalog.ListRooms(includeDevices: false) });

    /// <summary>GET /api/rooms/{roomId} — 单个房间（含设备）。</summary>
    [HttpGet("{roomId}")]
    public IActionResult Get(string roomId)
    {
        var room = catalog.FindRoom(roomId);
        return room is null
            ? NotFound(new { error = "not_found", message = "房间不存在" })
            : Ok(room);
    }

    /// <summary>DELETE /api/rooms/{roomId} — 删除房间及其设备记录。</summary>
    [HttpDelete("{roomId}")]
    public async Task<IActionResult> Delete(string roomId)
    {
        if (catalog.FindRoom(roomId) is null)
            return NotFound(new { ok = false, error = "not_found" });

        var ok = await devices.DeleteRoomAsync(roomId).ConfigureAwait(false);
        return ok
            ? Ok(new { ok = true, deleted = roomId })
            : NotFound(new { ok = false, error = "not_found" });
    }

    /// <summary>POST /api/rooms/batch-delete — 批量删除。</summary>
    [HttpPost("batch-delete")]
    public async Task<IActionResult> BatchDelete([FromBody] BatchIdsBody body)
        => Ok(new { ok = true, deleted = await devices.DeleteRoomsAsync(body.Ids ?? []).ConfigureAwait(false) });

    /// <summary>POST /api/rooms/clear — 清空全部房间。</summary>
    [HttpPost("clear")]
    public async Task<IActionResult> Clear()
        => Ok(new { ok = true, cleared = await devices.ClearAllAsync().ConfigureAwait(false) });
}