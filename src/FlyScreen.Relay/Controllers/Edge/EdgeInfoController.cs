using FlyScreen.Relay.Infrastructure;
using FlyScreen.Relay.Options;
using FlyScreen.Relay.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace FlyScreen.Relay.Controllers.Edge;

/// <summary>边缘口：服务信息与服务健康。</summary>
[ApiController]
[RelayScope(RelayScope.Edge)]
public sealed class EdgeInfoController(
    IOptionsMonitor<RelayOptions> opt,
    DeviceRegistry devices,
    RelaySessionManager sessions) : ControllerBase
{
    /// <summary>GET /health — 边缘口存活探测。</summary>
    [HttpGet("/health")]
    public IActionResult Health() => Ok(new { ok = true });

    /// <summary>GET /v1/info — 客户端连接所需的入口信息。</summary>
    [HttpGet("/v1/info")]
    public IActionResult Info()
    {
        var o = opt.CurrentValue;
        var publicUrl = string.IsNullOrWhiteSpace(o.PublicEdgeUrl)
            ? $"{Request.Scheme}://{Request.Host}"
            : o.PublicEdgeUrl.TrimEnd('/');

        return Ok(new
        {
            server = o.ServerName,
            version = typeof(EdgeInfoController).Assembly.GetName().Version?.ToString() ?? "1.0.0",
            edgeUrl = publicUrl,
            viewUrls = EdgeViewUrlCollector.Collect(o, Request.Scheme, Request.Host),
            wsPath = "/ws",
            stunUdpPort = o.StunUdpPort,
            peerTcpPort = o.PeerTcpPort,
            discoveryUdpPort = o.DiscoveryUdpPort,
            devicesOnline = devices.OnlineCount,
            sessionsActive = sessions.ActiveCount,
            connectAdvice = new Models.ConnectAdvice()
        });
    }
}