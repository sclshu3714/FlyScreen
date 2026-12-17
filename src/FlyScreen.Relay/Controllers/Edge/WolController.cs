using FlyScreen.Relay.Infrastructure;
using FlyScreen.Relay.Services;
using Microsoft.AspNetCore.Mvc;

namespace FlyScreen.Relay.Controllers.Edge;

/// <summary>
/// 边缘口：代发 WOL。客户端在直连信令已建立时走 WebSocket 的 wol.request，
/// 该 HTTP 端点留给脚本/控制台/无法维持长连接的场景。
/// </summary>
[ApiController]
[RelayScope(RelayScope.Edge)]
public sealed class WolController(DeviceRegistry devices, ILogger<WolController> log) : ControllerBase
{
    /// <summary>POST /api/wol — 请中继在自身广播域代发魔术包。</summary>
    [HttpPost("/api/wol")]
    public async Task<IActionResult> WakeAsync([FromBody] WolBody body, CancellationToken ct)
    {
        if (body is null) return BadRequest(new { ok = false, message = "缺少请求体" });

        var macs = new List<string>();
        foreach (var mac in body.Macs ?? [])
        {
            var normalized = WolService.NormalizeMac(mac);
            if (normalized is null) continue;
            if (!macs.Contains(normalized, StringComparer.OrdinalIgnoreCase)) macs.Add(normalized);
        }

        if (macs.Count == 0 && !string.IsNullOrWhiteSpace(body.DeviceId))
        {
            if (devices.TryGetByDeviceId(body.DeviceId!.Trim(), out var device) && device is not null)
            {
                foreach (var mac in device.WakeMacs() ?? [])
                {
                    if (!macs.Contains(mac, StringComparer.OrdinalIgnoreCase)) macs.Add(mac);
                }
            }
        }

        if (macs.Count == 0)
            return Ok(new { ok = false, sent = 0, message = "没有可用 MAC（请传 macs 或在线设备的 deviceId）", macs });

        var (ok, sent, message) = await WolService.SendAsync(macs, body.Ports, body.Targets, ct: ct)
            .ConfigureAwait(false);
        log.LogInformation("HTTP WOL {Ok} {Sent} 包 MAC=[{Macs}] {Msg}", ok, sent, string.Join(",", macs), message);
        return Ok(new { ok, sent, message, macs });
    }

    public sealed class WolBody
    {
        /// <summary>信令侧设备 Id（可选）：服务端按其上报的物理网卡 MAC 兜底。</summary>
        public string? DeviceId { get; set; }

        /// <summary>目标 MAC 列表（任意写法）。</summary>
        public List<string>? Macs { get; set; }

        /// <summary>WOL 端口；缺省 9 / 7。</summary>
        public List<int>? Ports { get; set; }

        /// <summary>额外广播/单播地址（例如跨网段目标所在网段的 x.x.x.255）。</summary>
        public List<string>? Targets { get; set; }
    }
}
