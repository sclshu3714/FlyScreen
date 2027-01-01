using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using FlyScreen.Relay.Infrastructure;
using FlyScreen.Relay.Options;

namespace FlyScreen.Relay.Services;

/// <summary>收集观众浏览器能用来打开 /view 的信令入口。含局域网、overlay 与 PublicEdgeUrl。</summary>
internal static class EdgeViewUrlCollector
{
    public static List<string> Collect(RelayOptions opts, string? requestScheme = null, HostString? requestHost = null)
    {
        var list = new List<string>();
        Add(list, NormalizeOrigin(opts.PublicEdgeUrl));

        if (requestHost is { HasValue: true } host && !string.IsNullOrWhiteSpace(host.Value))
        {
            var scheme = string.Equals(requestScheme, "https", StringComparison.OrdinalIgnoreCase) ? "https" : "http";
            Add(list, scheme + "://" + host.Value.Trim().TrimEnd('/'));
        }

        var port = RelayServiceCollectionExtensions.ParseListen(opts.EdgeListen, 8443).Port;
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up) continue;
                if (nic.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                foreach (var addr in nic.GetIPProperties().UnicastAddresses)
                {
                    if (addr.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                    if (IPAddress.IsLoopback(addr.Address)) continue;
                    var bytes = addr.Address.GetAddressBytes();
                    if (bytes.Length == 4 && bytes[0] == 169 && bytes[1] == 254) continue;
                    Add(list, "http://" + addr.Address + ":" + port);
                }
            }
        }
        catch
        {
            /* 枚举失败时仍保留 PublicEdgeUrl 与当前请求入口 */
        }

        return list;
    }

    internal static string? NormalizeOrigin(string? raw)
    {
        var text = (raw ?? "").Trim().TrimEnd('/');
        if (text.Length == 0) return null;
        if (!text.Contains("://", StringComparison.Ordinal))
            text = "http://" + text;
        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri)) return null;
        var scheme = uri.Scheme switch
        {
            "wss" or "https" => "https",
            "ws" or "http" => "http",
            _ => null
        };
        if (scheme == null || string.IsNullOrWhiteSpace(uri.Host)) return null;
        var port = uri.IsDefaultPort ? (scheme == "https" ? 443 : 80) : uri.Port;
        return scheme + "://" + uri.Host + ":" + port;
    }

    private static void Add(List<string> list, string? origin)
    {
        if (string.IsNullOrWhiteSpace(origin)) return;
        if (!list.Contains(origin, StringComparer.OrdinalIgnoreCase))
            list.Add(origin);
    }
}
