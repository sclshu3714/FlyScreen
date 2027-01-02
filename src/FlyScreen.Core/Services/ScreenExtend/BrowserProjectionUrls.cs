using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using FlyScreen.Models;
using FlyScreen.Services.Network.Relay;

namespace FlyScreen.Services.ScreenExtend;

/// <summary>浏览器投影入口地址。只列 IPv4，不把安全密码写进 URL。</summary>
public static class BrowserProjectionUrls
{
    /// <summary>外网地址或信令公布入口变化时通知复制列表刷新。</summary>
    public static event Action? Changed;

    public static void NotifyChanged() => Changed?.Invoke();

    public static IReadOnlyList<string> ListLanHttp(int port = BrowserProjectionHub.DefaultPort)
    {
        var list = new List<string> { $"http://127.0.0.1:{port}/" };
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
                    var url = $"http://{addr.Address}:{port}/";
                    if (!list.Contains(url, StringComparer.OrdinalIgnoreCase))
                        list.Add(url);
                }
            }
        }
        catch
        {
            /* ignore */
        }

        return list;
    }

    public static IReadOnlyList<string> ListSignalingView(AppSettings settings, string deviceId)
    {
        var list = new List<string>();
        if (settings.ConnectionEndpoints == null) return list;
        foreach (var origin in BrowserProjectionRelayViews.Snapshot())
        {
            var view = BrowserProjectionRelayViews.ToViewUrl(origin, deviceId);
            if (view == null) continue;
            if (!list.Contains(view, StringComparer.OrdinalIgnoreCase))
                list.Add(view);
        }

        foreach (var ep in settings.ConnectionEndpoints)
        {
            if (ep == null || ep.Kind != ConnectionEndpoint.KindRelay) continue;
            var ws = RelayClient.NormalizeWebSocketUrl(ep.Address);
            if (string.IsNullOrWhiteSpace(ws)) continue;
            if (!Uri.TryCreate(ws, UriKind.Absolute, out var uri)) continue;
            var scheme = uri.Scheme == "wss" ? "https" : "http";
            var view = $"{scheme}://{uri.Host}:{uri.Port}/view?device={Uri.EscapeDataString(deviceId)}";
            if (!list.Contains(view, StringComparer.OrdinalIgnoreCase))
                list.Add(view);
        }

        return list;
    }

    public static IReadOnlyList<string> ListSignalingUplink(AppSettings settings)
    {
        var list = new List<string>();
        if (settings.ConnectionEndpoints == null) return list;
        foreach (var ep in settings.ConnectionEndpoints)
        {
            if (ep == null || ep.Kind != ConnectionEndpoint.KindRelay) continue;
            var ws = RelayClient.NormalizeWebSocketUrl(ep.Address);
            if (string.IsNullOrWhiteSpace(ws)) continue;
            if (!Uri.TryCreate(ws, UriKind.Absolute, out var uri)) continue;
            var uplink = $"{uri.Scheme}://{uri.Host}:{uri.Port}/view/uplink";
            if (!list.Contains(uplink, StringComparer.OrdinalIgnoreCase))
                list.Add(uplink);
        }

        return list;
    }

    public static string Describe(IReadOnlyList<string> lan, IReadOnlyList<string> signaling, string? wan = null)
    {
        var parts = new List<string>();
        if (lan.Count > 0) parts.Add("局域网 " + string.Join(" 、 ", lan));
        if (signaling.Count > 0) parts.Add("信令 " + string.Join(" 、 ", signaling));
        if (!string.IsNullOrWhiteSpace(wan)) parts.Add("外网 " + wan);
        return parts.Count == 0 ? "浏览器投影已开启，请在本机网关地址打开并输入安全密码" : string.Join("；", parts);
    }

    public const string StartedHint = "浏览器投影已开启。打开后须输入安全密码。";

    /// <summary>结果列表：局域网地址在前，信令地址在后。勾选外网时即使地址尚未就绪也占一行。</summary>
    public static IReadOnlyList<BrowserProjectionUrlItem> ListItems(AppSettings settings, int port = 0)
    {
        if (port <= 0)
            port = BrowserProjectionHub.ResolvePort(settings);
        var list = new List<BrowserProjectionUrlItem>();
        foreach (var url in ListLanHttp(port))
            list.Add(new BrowserProjectionUrlItem("局域网", url));
        var deviceId = settings.EnsureRelayDeviceId();
        foreach (var url in ListSignalingView(settings, deviceId))
            list.Add(new BrowserProjectionUrlItem("信令", url));
        if (!string.IsNullOrWhiteSpace(BrowserProjectionWan.PublicUrl))
            list.Add(new BrowserProjectionUrlItem("外网", BrowserProjectionWan.PublicUrl!));
        else if (settings.BrowserProjectionCloudflareWan)
        {
            if (!string.IsNullOrWhiteSpace(BrowserProjectionWan.LastError))
                list.Add(new BrowserProjectionUrlItem("外网", "外网未建立，请用信令或局域网地址", CanCopy: false));
            else
                list.Add(new BrowserProjectionUrlItem("外网", "正在建立外网地址…", CanCopy: false));
        }

        return list;
    }
}

/// <summary>浏览器投影结果里的一条可复制地址。</summary>
public sealed record BrowserProjectionUrlItem(string Group, string Url, bool CanCopy = true);
