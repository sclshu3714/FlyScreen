using System.Text.RegularExpressions;

namespace FlyScreen.Services.ScreenExtend;

/// <summary>当前浏览器投影的外网观看地址。由网关在隧道就绪后写入，停止时清空。</summary>
public static class BrowserProjectionWan
{
    private static readonly Regex QuickUrl = new(
        @"https://[a-z0-9-]+\.trycloudflare\.com/?",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    public static string? PublicUrl { get; set; }

    public static string? TryParseQuickTunnelUrl(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var m = QuickUrl.Match(text);
        if (!m.Success) return null;
        var url = m.Value.TrimEnd('/');
        return url.ToLowerInvariant() + "/";
    }
}
