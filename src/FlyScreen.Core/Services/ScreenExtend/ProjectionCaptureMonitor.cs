namespace FlyScreen.Services.ScreenExtend;

/// <summary>投影采集屏键：本机记忆用，不进协议。</summary>
public static class ProjectionCaptureMonitor
{
    public const string Primary = "primary";
    public const string VirtualNew = "virtual-new";

    public static bool IsPrimary(string? key)
        => string.Equals((key ?? "").Trim(), Primary, StringComparison.OrdinalIgnoreCase);

    public static bool IsVirtualNew(string? key)
        => string.Equals((key ?? "").Trim(), VirtualNew, StringComparison.OrdinalIgnoreCase);

    public static bool NeedsVirtualDisplay(string? key)
        => IsVirtualNew(key);

    /// <summary>是否像本机已枚举屏（monitor:/bounds:/primary），而非新建虚拟屏。</summary>
    public static bool IsExistingMonitorKey(string? key)
    {
        var k = (key ?? "").Trim();
        if (string.IsNullOrEmpty(k) || IsVirtualNew(k))
            return false;
        return IsPrimary(k)
               || k.StartsWith("monitor:", StringComparison.OrdinalIgnoreCase)
               || k.StartsWith("bounds:", StringComparison.OrdinalIgnoreCase);
    }

    public static string FromDeviceOrBounds(string? deviceName, int left, int top, int width, int height)
    {
        var device = (deviceName ?? "").Trim();
        if (!string.IsNullOrEmpty(device))
            return "monitor:" + device;
        return $"bounds:{left},{top},{width}x{height}";
    }

    public static bool TryParseBounds(string key, out int left, out int top, out int width, out int height)
    {
        left = top = width = height = 0;
        var k = (key ?? "").Trim();
        if (!k.StartsWith("bounds:", StringComparison.OrdinalIgnoreCase))
            return false;
        var body = k["bounds:".Length..];
        var parts = body.Split(',');
        if (parts.Length != 3) return false;
        var x = parts[2].IndexOf('x', StringComparison.OrdinalIgnoreCase);
        if (x <= 0) return false;
        return int.TryParse(parts[0], out left)
               && int.TryParse(parts[1], out top)
               && int.TryParse(parts[2][..x], out width)
               && int.TryParse(parts[2][(x + 1)..], out height);
    }

    /// <summary>
    /// 默认采集键：复制→主屏；扩展→新建虚拟屏（物理屏请用复制）。
    /// </summary>
    public static string DefaultForMode(DisplayProjectionMode mode, string? preferredSecondaryKey = null)
    {
        _ = preferredSecondaryKey; // 扩展不再默认绑物理副屏
        return mode == DisplayProjectionMode.Clone ? Primary : VirtualNew;
    }

    /// <summary>
    /// 按投影方式钳制采集键：扩展强制虚拟新建；复制若记忆了虚拟新建则回落主屏。
    /// </summary>
    public static string ClampForMode(DisplayProjectionMode mode, string? key)
    {
        var k = (key ?? "").Trim();
        if (mode == DisplayProjectionMode.Extend)
            return VirtualNew;
        if (IsVirtualNew(k) || string.IsNullOrEmpty(k))
            return Primary;
        return k;
    }
}
