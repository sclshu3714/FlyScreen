namespace FlyScreen.Services.Input;

/// <summary>
/// 游戏名单里的进程名归一化：取文件名、去 .exe、转小写。
/// 名单要跨端同步，两端必须用同一套规则，否则「手机加了、电脑不认」。
/// </summary>
public static class GameProcessNames
{
    public static string Normalize(string? processName)
    {
        if (string.IsNullOrWhiteSpace(processName)) return "";
        var name = processName.Trim();
        var slash = name.LastIndexOfAny(['\\', '/']);
        if (slash >= 0 && slash < name.Length - 1) name = name[(slash + 1)..];
        if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = name[..^4];
        return name.ToLowerInvariant();
    }

    /// <summary>整份名单归一化：去空、去重、排序（顺序稳定，便于比对与持久化）。</summary>
    public static List<string> NormalizeList(IEnumerable<string>? names)
        => names is null
            ? []
            : names.Select(Normalize)
                .Where(n => n.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
                .ToList();
}
