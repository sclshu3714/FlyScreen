using FlyScreen.Relay.Infrastructure;
using FlyScreen.Relay.Models;
using FlyScreen.Relay.Services;
using Microsoft.AspNetCore.Mvc;

namespace FlyScreen.Relay.Controllers.Admin;

/// <summary>在线设备资源：踢下线 / 删除 / 批量删除。</summary>
[ApiController]
[RelayScope(RelayScope.Admin)]
[Route("api/devices")]
public sealed class DevicesController(DeviceRegistry devices, AdminCatalog catalog) : ControllerBase
{
    /// <summary>POST /api/devices/{deviceId}/kick — 强制下线（保留注册记录）。</summary>
    [HttpPost("{deviceId}/kick")]
    public async Task<IActionResult> Kick(string deviceId)
    {
        if (!devices.TryGetByDeviceId(deviceId, out var conn) || conn is null)
            return NotFound(new { ok = false, error = "not_found" });

        await devices.KickAsync(deviceId).ConfigureAwait(false);
        return Ok(new { ok = true, kicked = deviceId });
    }

    /// <summary>DELETE /api/devices/{deviceId} — 删除设备记录。</summary>
    [HttpDelete("{deviceId}")]
    public async Task<IActionResult> Delete(string deviceId)
    {
        var exists = catalog.ListRooms(includeDevices: true)
            .SelectMany(r => r.Devices)
            .Any(d => string.Equals(d.Id, deviceId, StringComparison.OrdinalIgnoreCase));
        if (!exists && !devices.TryGetByDeviceId(deviceId, out _))
            return NotFound(new { ok = false, error = "not_found" });

        var ok = await devices.DeleteDeviceAsync(deviceId).ConfigureAwait(false);
        return ok
            ? Ok(new { ok = true, deleted = deviceId })
            : NotFound(new { ok = false, error = "not_found" });
    }

    /// <summary>POST /api/devices/batch-delete — 批量删除。</summary>
    [HttpPost("batch-delete")]
    public async Task<IActionResult> BatchDelete([FromBody] BatchIdsBody body)
        => Ok(new { ok = true, deleted = await devices.DeleteDevicesAsync(body.Ids ?? []).ConfigureAwait(false) });
}