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

        var views = app.ServiceProvider.GetRequiredService<Services.BrowserViewBroker>();
        app.Map("/view", async (HttpContext ctx) =>
        {
            if (!ports.IsEdge(ctx))
            {
                ctx.Response.StatusCode = StatusCodes.Status404NotFound;
                return;
            }

            await views.HandleIndexAsync(ctx).ConfigureAwait(false);
        });
        app.MapGet("/view/hosts", (HttpContext ctx) =>
        {
            if (!ports.IsEdge(ctx)) return Results.NotFound();
            return views.ListHosts();
        });
        app.Map("/view/ws", async (HttpContext ctx) =>
        {
            if (!ports.IsEdge(ctx))
            {
                ctx.Response.StatusCode = StatusCodes.Status404NotFound;
                return;
            }

            await views.HandleViewerAsync(ctx).ConfigureAwait(false);
        });
        app.Map("/view/uplink", async (HttpContext ctx) =>
        {
            if (!ports.IsEdge(ctx))
            {
                ctx.Response.StatusCode = StatusCodes.Status404NotFound;
                return;
            }

            await views.HandleUplinkAsync(ctx).ConfigureAwait(false);
        });

        return app;
    }
}