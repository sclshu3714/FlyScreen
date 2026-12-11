namespace FlyScreen.Relay.Infrastructure;

/// <summary>信令 WebSocket 端点（/ws）：握手与消息循环交给 EdgeWebSocketHandler。</summary>
public static class SignalEndpointExtensions
{
    public static IEndpointRouteBuilder MapSignalWebSocket(this IEndpointRouteBuilder app)
    {
        var ports = app.ServiceProvider.GetRequiredService<RelayPorts>();
        var handler = app.ServiceProvider.GetRequiredService<Services.EdgeWebSocketHandler>();

        app.Map("/ws", async (HttpContext ctx) =>
        {
            if (!ports.IsEdge(ctx))
            {
                ctx.Response.StatusCode = StatusCodes.Status404NotFound;
                return;
            }

            await handler.HandleAsync(ctx).ConfigureAwait(false);
        });

        return app;
    }
}