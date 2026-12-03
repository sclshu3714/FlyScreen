using System.Runtime.InteropServices;
using FlyScreen.Native;
using FlyScreen.Services.ScreenExtend;

namespace FlyScreen.ScreenExtend;

public readonly record struct MonitorRect(
    int Left,
    int Top,
    int Width,
    int Height,
    bool IsPrimary,
    string DeviceName = "",
    string FriendlyName = "",
    bool IsVirtual = false)
{
    public int Right => Left + Width;
    public int Bottom => Top + Height;

    public string CaptureKey => ProjectionCaptureMonitor.FromDeviceOrBounds(DeviceName, Left, Top, Width, Height);
}

/// <summary>枚举系统监视器（含虚拟 IDD 出现后的扩展屏）。</summary>
public static class DisplayMonitorEnum
{
    public static List<MonitorRect> GetAll()
    {
        var list = new List<MonitorRect>();
        NativeMethods.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero,
            (hMon, _, _, _) =>
            {
                var ex = new NativeMethods.MONITORINFOEX
                {
                    cbSize = Marshal.SizeOf<NativeMethods.MONITORINFOEX>()
                };
                if (NativeMethods.GetMonitorInfoEx(hMon, ref ex))
                {
                    var r = ex.rcMonitor;
                    var device = (ex.szDevice ?? "").Trim();
                    var (friendly, isVirtual) = ResolveMonitorIdentity(device);
                    list.Add(new MonitorRect(
                        r.Left, r.Top,
                        Math.Max(1, r.Right - r.Left),
                        Math.Max(1, r.Bottom - r.Top),
                        (ex.dwFlags & NativeMethods.MONITORINFOF_PRIMARY) != 0,
                        device,
                        friendly,
                        isVirtual));
                    return true;
                }

                var info = new NativeMethods.MONITORINFO { cbSize = Marshal.SizeOf<NativeMethods.MONITORINFO>() };
                if (NativeMethods.GetMonitorInfo(hMon, ref info))
                {
                    var r = info.rcMonitor;
                    list.Add(new MonitorRect(
                        r.Left, r.Top,
                        Math.Max(1, r.Right - r.Left),
                        Math.Max(1, r.Bottom - r.Top),
                        (info.dwFlags & NativeMethods.MONITORINFOF_PRIMARY) != 0));
                }

                return true;
            }, IntPtr.Zero);
        return list;
    }

    /// <summary>
    /// 投影弹窗采集源列表（不含「新建虚拟屏」项）。
    /// 复制模式默认排除虚拟屏，避免与物理副屏显示成两个一样的「Generic PnP」。
    /// </summary>
    public static IReadOnlyList<(string Key, string Label, bool IsPrimary)> ListForCapturePicker(
        bool includeVirtual = false)
    {
        var all = GetAll()
            .Where(m => includeVirtual || !m.IsVirtual)
            .OrderByDescending(x => x.IsPrimary)
            .ThenBy(x => x.Left)
            .ThenBy(x => x.Top)
            .ToList();

        // 同名同分辨率时用位置区分
        var nameCounts = all
            .GroupBy(m => $"{m.FriendlyName}|{m.Width}x{m.Height}|{m.IsVirtual}", StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);

        var result = new List<(string, string, bool)>(all.Count);
        var index = 0;
        foreach (var m in all)
        {
            index++;
            var name = !string.IsNullOrWhiteSpace(m.FriendlyName)
                ? m.FriendlyName
                : !string.IsNullOrWhiteSpace(m.DeviceName)
                    ? m.DeviceName
                    : $"显示器 {index}";
            var role = m.IsPrimary ? "主屏" : m.IsVirtual ? "虚拟屏" : "副屏";
            var keyName = $"{m.FriendlyName}|{m.Width}x{m.Height}|{m.IsVirtual}";
            var needPos = !m.IsPrimary
                          && nameCounts.TryGetValue(keyName, out var c)
                          && c > 1;
            var label = needPos
                ? $"{name}（{role} · {m.Width}×{m.Height} · 位置 {m.Left},{m.Top}）"
                : $"{name}（{role} · {m.Width}×{m.Height}）";
            result.Add((m.CaptureKey, label, m.IsPrimary));
        }

        return result;
    }

    public static MonitorRect? FindByCaptureKey(string? key)
    {
        var k = (key ?? "").Trim();
        if (string.IsNullOrEmpty(k))
            return null;
        if (ProjectionCaptureMonitor.IsPrimary(k))
            return FindPrimary();
        if (ProjectionCaptureMonitor.IsVirtualNew(k))
            return FindBestExtendTarget();

        var all = GetAll();
        if (k.StartsWith("monitor:", StringComparison.OrdinalIgnoreCase))
        {
            var device = k["monitor:".Length..].Trim();
            foreach (var m in all)
            {
                if (string.Equals(m.DeviceName, device, StringComparison.OrdinalIgnoreCase))
                    return m;
            }
        }

        if (ProjectionCaptureMonitor.TryParseBounds(k, out var left, out var top, out var width, out var height))
        {
            foreach (var m in all)
            {
                if (m.Left == left && m.Top == top && m.Width == width && m.Height == height)
                    return m;
            }
        }

        return null;
    }

    /// <summary>
    /// 扩展采集目标：优先虚拟副屏（面积最大），避免误采更大物理副屏；
    /// 无虚拟时再退回最大物理副屏（仅无真屏临时 /extend 场景）。
    /// </summary>
    public static MonitorRect? FindBestExtendTarget()
    {
        var all = GetAll();
        var secondary = all.Where(m => !m.IsPrimary).ToList();
        if (secondary.Count == 0) return null;

        var virtualBest = secondary
            .Where(m => m.IsVirtual)
            .OrderByDescending(m => m.Width * (long)m.Height)
            .ToList();
        if (virtualBest.Count > 0)
            return virtualBest[0];

        return secondary.OrderByDescending(m => m.Width * (long)m.Height).First();
    }

    /// <summary>主显示器；无则取第一块。</summary>
    public static MonitorRect? FindPrimary()
    {
        var all = GetAll();
        if (all.Count == 0) return null;
        foreach (var m in all)
            if (m.IsPrimary) return m;
        return all[0];
    }

    public static int Count => GetAll().Count;

    private static (string FriendlyName, bool IsVirtual) ResolveMonitorIdentity(string deviceName)
    {
        if (string.IsNullOrWhiteSpace(deviceName))
            return ("", false);

        try
        {
            var mon = new NativeMethods.DISPLAY_DEVICE
            {
                cb = Marshal.SizeOf<NativeMethods.DISPLAY_DEVICE>()
            };
            var monOk = NativeMethods.EnumDisplayDevices(deviceName, 0, ref mon, 0);
            var monStr = monOk ? (mon.DeviceString ?? "") : "";
            var monId = monOk ? (mon.DeviceID ?? "") : "";
            var monKey = monOk ? (mon.DeviceKey ?? "") : "";

            var adapterStr = "";
            var adapterId = "";
            var adapterKey = "";
            for (uint i = 0; ; i++)
            {
                var adapter = new NativeMethods.DISPLAY_DEVICE
                {
                    cb = Marshal.SizeOf<NativeMethods.DISPLAY_DEVICE>()
                };
                if (!NativeMethods.EnumDisplayDevices(null, i, ref adapter, 0))
                    break;
                if (!string.Equals(adapter.DeviceName?.Trim(), deviceName, StringComparison.OrdinalIgnoreCase))
                    continue;
                adapterStr = adapter.DeviceString ?? "";
                adapterId = adapter.DeviceID ?? "";
                adapterKey = adapter.DeviceKey ?? "";
                break;
            }

            var blob = string.Join('\n', monStr, monId, monKey, adapterStr, adapterId, adapterKey);
            var isVirtual = LooksLikeVirtualDisplay(blob);
            var friendly = monStr.Trim();
            if (isVirtual && (string.IsNullOrWhiteSpace(friendly)
                              || friendly.Equals("Generic PnP Monitor", StringComparison.OrdinalIgnoreCase)))
                friendly = "虚拟显示器";
            return (friendly, isVirtual);
        }
        catch
        {
            return ("", false);
        }
    }

    private static bool LooksLikeVirtualDisplay(string blob)
    {
        if (string.IsNullOrWhiteSpace(blob)) return false;
        return blob.Contains("MttVDD", StringComparison.OrdinalIgnoreCase)
               || blob.Contains("MTTVDD", StringComparison.OrdinalIgnoreCase)
               || blob.Contains("Virtual Display", StringComparison.OrdinalIgnoreCase)
               || blob.Contains("IddCx", StringComparison.OrdinalIgnoreCase)
               || blob.Contains("Root\\MttVDD", StringComparison.OrdinalIgnoreCase)
               || blob.Contains("Root\\Display", StringComparison.OrdinalIgnoreCase)
               || blob.Contains("USBMMIdd", StringComparison.OrdinalIgnoreCase)
               || blob.Contains("IndirectDisplay", StringComparison.OrdinalIgnoreCase);
    }
}
