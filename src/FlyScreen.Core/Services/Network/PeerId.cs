namespace FlyScreen.Services.Network;

/// <summary>
/// 对端身份键（PeerId）。机器名可能重复、IP 也可能相同，链路表与布局槽位必须按设备身份绑定：
/// 有 <c>DeviceId</c> 时用 <c>dev:{32位hex}</c>，旧端没有设备 Id 才退回机器名。
/// 显示仍然用机器名，PeerId 只做身份，不参与界面文案。
/// </summary>
public static class PeerId
{
    public const string DevicePrefix = "dev:";

    /// <summary>由设备 Id 与显示名算出身份键。</summary>
    public static string For(string? deviceId, string? name)
    {
        var id = (deviceId ?? "").Trim().ToLowerInvariant();
        return id.Length > 0 ? DevicePrefix + id : (name ?? "").Trim();
    }

    /// <summary>身份键里带的设备 Id；退回机器名的旧键返回空串。</summary>
    public static string DeviceIdOf(string? peerId)
    {
        var key = (peerId ?? "").Trim();
        return IsDeviceKey(key) ? key[DevicePrefix.Length..].Trim().ToLowerInvariant() : "";
    }

    public static bool IsDeviceKey(string? peerId)
        => (peerId ?? "").Trim().StartsWith(DevicePrefix, StringComparison.OrdinalIgnoreCase);
}
