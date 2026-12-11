using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace FlyScreen.Relay.Infrastructure;

/// <summary>
/// 中继单进程监听两个端口：边缘口（客户端信令/发现）与管理口（Web 控制台 API）。
/// 同一套管线共用，靠实际监听端口区分资源可见性，避免管理接口暴露在边缘口。
/// </summary>
public sealed record RelayPorts(int EdgePort, int AdminPort)
{
    public bool IsAdmin(HttpContext ctx) => ctx.Connection.LocalPort == AdminPort;

    public bool IsEdge(HttpContext ctx) => ctx.Connection.LocalPort == EdgePort;
}

/// <summary>接口归属的监听口。</summary>
public enum RelayScope
{
    Admin,
    Edge
}

/// <summary>
/// 以端口做访问隔离的 Action 过滤器：命中错误端口时返回 404（与既有行为一致，不暴露资源存在性）。
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = false, Inherited = true)]
public sealed class RelayScopeAttribute(RelayScope scope) : Attribute, IAsyncActionFilter
{
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var ports = context.HttpContext.RequestServices.GetRequiredService<RelayPorts>();
        var allowed = scope == RelayScope.Admin ? ports.IsAdmin(context.HttpContext) : ports.IsEdge(context.HttpContext);
        if (!allowed)
        {
            context.Result = new NotFoundResult();
            return;
        }

        await next().ConfigureAwait(false);
    }
}