using System.Text.RegularExpressions;

namespace FlyScreen.Services.ScreenExtend;

/// <summary>当前浏览器投影的外网观看地址。由网关在隧道就绪后写入，停止时清空。</summary>
public static class BrowserProjectionWan
{
    private static readonly Regex QuickUrl = new(
        @"https://[a-z0-9-]+\.trycloudflare\.com/?",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex FallbackUrl = new(
        @"https://(?!admin\.)(?:[a-z0-9-]+\.)+(?:lhr\.life|localhost\.run|lhr\.rocks)/?",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static string? _publicUrl;
    private static string? _lastError;

    /// <summary>外网地址就绪、失败或清空时通知地址列表刷新。</summary>
    public static event Action? Changed;

    public static string? PublicUrl
    {
        get => _publicUrl;
        set
        {
            var next = string.IsNullOrWhiteSpace(value) ? null : value;
            if (string.Equals(_publicUrl, next, StringComparison.Ordinal)) return;
            _publicUrl = next;
            if (next != null) _lastError = null;
            Changed?.Invoke();
            BrowserProjectionUrls.NotifyChanged();
        }
    }

    public static string? LastError
    {
        get => _lastError;
        set
        {
            var next = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
            if (string.Equals(_lastError, next, StringComparison.Ordinal)) return;
            _lastError = next;
            Changed?.Invoke();
            BrowserProjectionUrls.NotifyChanged();
        }
    }

    public static void MarkFailed(string? error)
    {
        _publicUrl = null;
        _lastError = string.IsNullOrWhiteSpace(error) ? "外网未建立" : error.Trim();
        Changed?.Invoke();
        BrowserProjectionUrls.NotifyChanged();
    }

    public static void Reset()
    {
        if (_publicUrl == null && _lastError == null) return;
        _publicUrl = null;
        _lastError = null;
        Changed?.Invoke();
        BrowserProjectionUrls.NotifyChanged();
    }

    public static string? TryParseQuickTunnelUrl(string? text)
        => NormalizeUrl(QuickUrl, text);

    public static string? TryParseFallbackTunnelUrl(string? text)
        => NormalizeUrl(FallbackUrl, text);

    private static string? NormalizeUrl(Regex regex, string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var m = regex.Match(text);
        if (!m.Success) return null;
        var url = m.Value.TrimEnd('/');
        return url.ToLowerInvariant() + "/";
    }
}
