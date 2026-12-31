using System.Net;
using FlyScreen.Relay.Options;
using FlyScreen.Relay.Services;
using Microsoft.Extensions.Options;

namespace FlyScreen.Relay.Infrastructure;

/// <summary>服务注册与监听口解析（Web API 宿主装配）。</summary>
public static class RelayServiceCollectionExtensions
{
    /// <summary>注册中继全部单例服务与后台服务。</summary>
    public static IServiceCollection AddRelayCore(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<RelayOptions>(configuration.GetSection(RelayOptions.SectionName));

        services.AddSingleton(sp =>
        {
            var env = sp.GetRequiredService<IHostEnvironment>();
            var opt = sp.GetRequiredService<IOptions<RelayOptions>>().Value;
            var log = sp.GetRequiredService<ILoggerFactory>().CreateLogger("FlyScreen.Relay.Database");
            return RelayStore.Open(opt.Database, env.ContentRootPath, log);
        });

        services.AddSingleton<RelayStats>();
        services.AddSingleton<AdminChangeNotifier>();
        services.AddSingleton<DeviceRegistry>();
        services.AddSingleton<AdminCatalog>();
        services.AddSingleton<SignalLog>();
        services.AddSingleton<RelaySessionManager>();
        services.AddSingleton<RoomTopologyBuilder>();
        services.AddSingleton<EdgeWebSocketHandler>();
        services.AddSingleton<BrowserViewBroker>();

        services.AddHostedService<StunServer>();
        services.AddHostedService<FlyScreenDiscoveryBridge>();
        services.AddHostedService<FlyScreenTcpProbeServer>();
        services.AddHostedService<MaintenanceService>();

        return services;
    }

    /// <summary>把 "host:port" / "port" / "ip:port" 解析为监听端点。</summary>
    public static IPEndPoint ParseListen(string? raw, int defaultPort)
    {
        raw = (raw ?? "").Trim();
        if (string.IsNullOrWhiteSpace(raw))
            return new IPEndPoint(IPAddress.Any, defaultPort);

        if (IPEndPoint.TryParse(raw, out var ep))
            return ep;

        var idx = raw.LastIndexOf(':');
        if (idx > 0 && int.TryParse(raw[(idx + 1)..], out var port) && port is > 0 and <= 65535)
        {
            var host = raw[..idx];
            if (host is "0.0.0.0" or "*")
                return new IPEndPoint(IPAddress.Any, port);
            if (host is "::" or "[::]")
                return new IPEndPoint(IPAddress.IPv6Any, port);
            if (IPAddress.TryParse(host.Trim('[', ']'), out var ip))
                return new IPEndPoint(ip, port);
            return new IPEndPoint(IPAddress.Any, port);
        }

        return new IPEndPoint(IPAddress.Any, defaultPort);
    }
}