using FlyScreen.Services.Network;

namespace FlyScreen.Services.ScreenExtend;

/// <summary>解析 HostRequest 的媒体对端（直连 Sink 或经 Relay 的 FinalSink）。</summary>
public static class ProjectionHostRequestMedia
{
    public static async Task<(string MediaPeer, string? FinalSink, string? Error)> ResolveAsync(
        ConnectionManager connections,
        string sinkPeer,
        string? relayPeer,
        CancellationToken ct = default)
    {
        var sink = (sinkPeer ?? "").Trim();
        if (string.IsNullOrWhiteSpace(sink))
            return ("", null, "未指定接收端");

        var relay = string.IsNullOrWhiteSpace(relayPeer) ? null : relayPeer.Trim();
        if (relay != null
            && string.Equals(relay, sink, StringComparison.OrdinalIgnoreCase))
            relay = null;

        var sinkIsLocal = string.Equals(sink, LocalPeerIdentity.MachineName, StringComparison.OrdinalIgnoreCase);

        if (sinkIsLocal || connections.IsPeerReachable(sink))
        {
            if (!sinkIsLocal && !connections.IsPeerReachable(sink))
            {
                try { await connections.EnsureAdHocPeerAsync(sink, ct).ConfigureAwait(false); }
                catch { /* ignore */ }
            }
            if (!sinkIsLocal && !connections.IsPeerReachable(sink))
                return ("", null, $"接收端「{sink}」未连接");
            return (sink, null, null);
        }

        if (!string.IsNullOrWhiteSpace(relay))
        {
            if (!connections.IsPeerReachable(relay))
            {
                try { await connections.EnsureAdHocPeerAsync(relay, ct).ConfigureAwait(false); }
                catch { /* ignore */ }
            }
            if (!connections.IsPeerReachable(relay))
                return ("", null, $"中继端「{relay}」未连接");
            return (relay, sink, null);
        }

        try { await connections.EnsureAdHocPeerAsync(sink, ct).ConfigureAwait(false); }
        catch { /* ignore */ }
        if (!connections.IsPeerReachable(sink))
            return ("", null, $"接收端「{sink}」未连接（可在操作端开启「经本机中继」）");
        return (sink, null, null);
    }
}
