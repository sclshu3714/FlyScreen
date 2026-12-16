using FlyScreen.Relay.Infrastructure;
using FlyScreen.Relay.Options;
using FlyScreen.Relay.Services;
using Microsoft.Extensions.Options;

var builder = WebApplication.CreateBuilder(args);

var relayOpts = builder.Configuration
    .GetSection(RelayOptions.SectionName)
    .Get<RelayOptions>() ?? new RelayOptions();

var edgeEp = RelayServiceCollectionExtensions.ParseListen(relayOpts.EdgeListen, 8443);
var adminEp = RelayServiceCollectionExtensions.ParseListen(relayOpts.AdminListen, 9080);

// 单进程、双监听口：边缘口（客户端信令/发现）与管理口（Web 控制台 API）
builder.WebHost.ConfigureKestrel(kestrel =>
{
    kestrel.Listen(edgeEp.Address, edgeEp.Port);
    kestrel.Listen(adminEp.Address, adminEp.Port);
});

builder.Services.AddRelayCore(builder.Configuration);

// RESTful Web API：控制器承载全部 HTTP 资源端点（响应结构与迁移前保持一致）
builder.Services.AddControllers();

builder.Services.AddSingleton(new RelayPorts(edgeEp.Port, adminEp.Port));

// 拓扑快照在 64 台设备时可达数百 KB，gzip 后约二十分之一；SSE 逐帧 FlushAsync 会被压缩中间件同步刷出
builder.Services.AddResponseCompression(o =>
{
    o.EnableForHttps = true;
    o.MimeTypes =
    [
        "application/json",
        "text/event-stream",
        "text/html",
        "text/css",
        "application/javascript",
        "text/javascript"
    ];
});

var app = builder.Build();

app.UseResponseCompression();
app.UseWebSockets(new WebSocketOptions { KeepAliveInterval = TimeSpan.FromSeconds(30) });
app.UseDefaultFiles();
app.UseStaticFiles(new StaticFileOptions
{
    OnPrepareResponse = ctx => ctx.Context.Response.Headers.CacheControl = "no-cache"
});

app.MapControllers();

// 信令通道：WebSocket（实时双向，REST 无法替代，作为 /ws 专用端点保留）
app.MapSignalWebSocket();

app.Lifetime.ApplicationStarted.Register(() =>
{
    var log = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("FlyScreen.Relay");
    log.LogInformation(
        "玄鸟中继已启动：边缘 {Edge}（WS/HTTP API），管理 {Admin}（Web 控制台 API），Peer TCP {Peer}，STUN UDP {Stun}，发现 UDP {Disco}",
        relayOpts.EdgeListen,
        relayOpts.AdminListen,
        relayOpts.PeerTcpPort,
        relayOpts.StunUdpPort,
        relayOpts.DiscoveryUdpPort);
});

await app.RunAsync().ConfigureAwait(false);