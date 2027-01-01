using System.Text.Json;
using FlyScreen.Models;
using FlyScreen.Services.Network.Relay;

namespace FlyScreen.Services.ScreenExtend;

/// <summary>信令公布的浏览器投影观看入口。投影主机用它生成复制列表，上行仍走本机连接配置。</summary>
public static class BrowserProjectionRelayViews
{
    private static readonly object Gate = new();
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(3) };
    private static List<string> _origins = [];

    public static event Action? Changed;

    public static IReadOnlyList<string> Snapshot()
    {
        lock (Gate) return _origins.ToList();
    }

    public static void Remember(IEnumerable<string>? origins)
    {
        var next = NormalizeAll(origins);
        if (next.Count == 0) return;
        lock (Gate)
        {
            var merged = _origins.ToList();
            var changed = false;
            foreach (var origin in next)
            {
                if (merged.Contains(origin, StringComparer.OrdinalIgnoreCase)) continue;
                merged.Add(origin);
                changed = true;
            }

            if (!changed) return;
            _origins = merged;
        }

        Changed?.Invoke();
        BrowserProjectionUrls.NotifyChanged();
    }

    public static void Replace(IEnumerable<string>? origins)
    {
        var next = NormalizeAll(origins);
        lock (Gate)
        {
            if (_origins.SequenceEqual(next, StringComparer.OrdinalIgnoreCase)) return;
            _origins = next;
        }

        Changed?.Invoke();
        BrowserProjectionUrls.NotifyChanged();
    }

    public static void Reset()
    {
        lock (Gate)
        {
            if (_origins.Count == 0) return;
            _origins = [];
        }

        Changed?.Invoke();
        BrowserProjectionUrls.NotifyChanged();
    }

    public static async Task RefreshAsync(AppSettings settings, CancellationToken ct = default)
    {
        if (settings.ConnectionEndpoints == null) return;
        var fetched = new List<string>();
        var anyOk = false;
        foreach (var ep in settings.ConnectionEndpoints)
        {
            if (ep == null || ep.Kind != ConnectionEndpoint.KindRelay) continue;
            var info = ToInfoUrl(ep.Address);
            if (info == null) continue;
            try
            {
                using var resp = await Http.GetAsync(info, ct).ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode) continue;
                await using var stream = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct).ConfigureAwait(false);
                anyOk = true;
                if (doc.RootElement.TryGetProperty("viewUrls", out var arr) && arr.ValueKind == JsonValueKind.Array)
                {
                    foreach (var item in arr.EnumerateArray())
                    {
                        if (item.ValueKind == JsonValueKind.String)
                            fetched.Add(item.GetString() ?? "");
                    }
                }

                if (doc.RootElement.TryGetProperty("edgeUrl", out var edge) && edge.ValueKind == JsonValueKind.String)
                    fetched.Add(edge.GetString() ?? "");
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
                /* 旧信令或当前入口暂时不可达时保留 welcome 缓存 */
            }
        }

        if (anyOk) Replace(fetched);
    }

    public static string? ToOrigin(string? raw)
    {
        var text = (raw ?? "").Trim().TrimEnd('/');
        if (text.Length == 0) return null;
        if (text.EndsWith("/view", StringComparison.OrdinalIgnoreCase))
            text = text[..^5].TrimEnd('/');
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
        var port = uri.IsDefaultPort
            ? (scheme == "https" ? 443 : 80)
            : uri.Port;
        return scheme + "://" + uri.Host + ":" + port;
    }

    public static string? ToViewUrl(string? origin, string deviceId)
    {
        var baseUrl = ToOrigin(origin);
        if (baseUrl == null || string.IsNullOrWhiteSpace(deviceId)) return null;
        return baseUrl + "/view?device=" + Uri.EscapeDataString(deviceId);
    }

    public static string? ToInfoUrl(string? relayAddress)
    {
        var ws = RelayClient.NormalizeWebSocketUrl(relayAddress ?? "");
        if (string.IsNullOrWhiteSpace(ws) || !Uri.TryCreate(ws, UriKind.Absolute, out var uri))
            return null;
        var scheme = uri.Scheme == "wss" ? "https" : "http";
        return scheme + "://" + uri.Host + ":" + uri.Port + "/v1/info";
    }

    private static List<string> NormalizeAll(IEnumerable<string>? origins)
    {
        var list = new List<string>();
        if (origins == null) return list;
        foreach (var raw in origins)
        {
            var origin = ToOrigin(raw);
            if (origin == null) continue;
            if (!list.Contains(origin, StringComparer.OrdinalIgnoreCase))
                list.Add(origin);
        }

        return list;
    }
}
