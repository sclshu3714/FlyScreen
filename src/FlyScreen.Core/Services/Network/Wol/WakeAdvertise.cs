using FlyScreen.Models;

namespace FlyScreen.Services.Network.Wol;

/// <summary>
/// 本机唤醒能力「告知其他设备」的唯一入口：
/// 置位持久位 → 立即重播发现包（带上物理网卡 MAC）。
/// 只在本机自检通过 / 修复成功后调用，避免把没就绪的机器标成可唤醒。
/// </summary>
public static class WakeAdvertise
{
    /// <summary>
    /// 标记本机可唤醒并立刻广播一次。返回 false 表示发现服务未启动，
    /// 此时对端要等下一轮心跳，但持久位已写入，联网后自动带上。
    /// </summary>
    public static async Task<bool> AdvertiseAsync(
        AppSettings? settings,
        DiscoveryService? discovery,
        CancellationToken ct = default)
    {
        if (settings == null) return false;
        if (!settings.WolAdvertised)
        {
            settings.WolAdvertised = true;
            try { settings.Save(); } catch { /* 落盘失败不影响本次广播 */ }
        }

        if (discovery == null) return false;
        try
        {
            return await discovery.RefreshWakeAdvertiseAsync(ct).ConfigureAwait(false);
        }
        catch
        {
            return false;
        }
    }
}
