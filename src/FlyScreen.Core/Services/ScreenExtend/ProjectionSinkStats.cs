using FlyScreen.Helpers.Localization;

namespace FlyScreen.Services.ScreenExtend;

/// <summary>播放端某一路投影的实时链路统计（收帧口径，按需折算，不常驻线程）。</summary>
public sealed record ProjectionSinkStats(
    string Peer,
    string? SourceHostPeer,
    Guid SessionId,
    double Kbps,
    double Fps,
    int TargetFps,
    int Width,
    int Height,
    string CodecName,
    bool RemoteControl,
    bool AudioSync,
    double RemoteCpuPercent,
    double RemoteMemPercent,
    double RemoteGpuPercent,
    bool IsRelay)
{
    /// <summary>画面质量结论（按端到端延迟分档）：文案 + 档位 1 绿 / 2 黄 / 3 橙 / 4 红。</summary>
    public static (string Text, int Tier) Quality(int? latencyMs) => latencyMs switch
    {
        null or <= 0 => (Loc.T("Proj.Link.QualityWait"), 0),
        < ProjectionLatency.GoodMs => (Loc.T("Proj.Link.QualityGood"), 1),
        < 250 => (Loc.T("Proj.Link.QualityFair"), 2),
        < ProjectionLatency.BadMs => (Loc.T("Proj.Link.QualitySlow"), 3),
        _ => (Loc.T("Proj.Link.QualityBad"), 4)
    };
}

/// <summary>投影链路展示文案：真实通道路径、速率/帧率、复制信息。</summary>
public static class ProjectionLinkText
{
    /// <summary>
    /// 真实通道路径：直连为「本机 → 对方」，经中继为「本机 → 中继节点 → 真实推流端」。
    /// </summary>
    public static string Channel(string? localName, ProjectionSinkStats? stats)
    {
        var local = string.IsNullOrWhiteSpace(localName) ? Loc.T("Proj.Link.LocalSelf") : localName.Trim();
        if (stats == null) return local;

        var peer = (stats.Peer ?? "").Trim();
        if (peer.Length == 0) return local;

        var source = (stats.SourceHostPeer ?? "").Trim();
        return source.Length > 0
            ? $"{local} → {peer} → {source}"
            : $"{local} → {peer}";
    }

    /// <summary>速率文案：KB/s（<1KB/s 显示 0KB/s，≥1MB/s 显示 MB/s）。</summary>
    public static string Speed(double kbps) => kbps switch
    {
        <= 0 => "0 KB/s",
        < 8_000 => $"{Math.Round(kbps / 8, 0):0} KB/s",
        _ => $"{kbps / 8 / 1024:0.0} MB/s"
    };

    public static string Fps(double fps, int targetFps)
    {
        var cur = Math.Round(fps <= 0 ? 0 : fps, 0);
        return targetFps > 0 ? $"{cur:0} fps / 目标 {targetFps} fps" : $"{cur:0} fps";
    }

    public static string Percent(double value) => value < 0 ? "—" : $"{Math.Round(value, 0):0}%";

    /// <summary>「复制信息」文本：排障用，一次贴全。</summary>
    public static string CopyBlock(string? localName, ProjectionSinkStats? stats, int? latencyMs)
    {
        var quality = ProjectionSinkStats.Quality(latencyMs).Text;
        var lines = new List<string>
        {
            "玄鸟投影链路信息",
            $"时间：{DateTime.Now:yyyy-MM-dd HH:mm:ss}",
            $"质量：{quality}",
            $"通道：{Channel(localName, stats)}",
            $"延迟：{(latencyMs is int ms && ms > 0 ? $"{ms} ms" : "—")}"
        };

        if (stats != null)
        {
            lines.Add($"速率：{Speed(stats.Kbps)}");
            lines.Add($"帧率：{Fps(stats.Fps, stats.TargetFps)}");
            lines.Add($"画面：{(stats.Width > 0 ? $"{stats.Width}x{stats.Height}" : "—")}"
                      + $" · {(string.IsNullOrWhiteSpace(stats.CodecName) ? "—" : stats.CodecName)}");
            lines.Add($"线路：{(stats.IsRelay ? Loc.T("Proj.Link.Relay") : Loc.T("Proj.Link.Direct"))}");
            lines.Add($"本机/对方 CPU：{Percent(FlyScreen.Services.Diagnostics.SystemLoad.CpuPercent())}/{Percent(stats.RemoteCpuPercent)}");
            lines.Add($"本机/对方 内存：{Percent(FlyScreen.Services.Diagnostics.SystemLoad.MemoryPercent())}/{Percent(stats.RemoteMemPercent)}");
            lines.Add($"本机/对方 GPU：{Percent(FlyScreen.Services.Diagnostics.SystemLoad.GpuPercent())}/{Percent(stats.RemoteGpuPercent)}");
            lines.Add($"回控：{(stats.RemoteControl ? "开" : "关")} · 声音：{(stats.AudioSync ? "开" : "关")}");
            lines.Add($"会话：{stats.SessionId:D}");
        }

        return string.Join(Environment.NewLine, lines);
    }
}
