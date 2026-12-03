using FlyScreen.Services;

namespace FlyScreen.ScreenExtend;

/// <summary>
/// 扩展投影（含 VDD）进行中的持久脏标记。
/// 进程被杀/崩溃时据此收拢；若开始时已有物理副屏，收拢时禁止 /internal。
/// </summary>
public static class DisplayTopologyDirty
{
    public static string MarkerPath => Path.Combine(FlyScreenDataPaths.Root, "display-topology-extend.dirty");

    public static bool IsMarked
    {
        get
        {
            try { return File.Exists(MarkerPath); }
            catch { return false; }
        }
    }

    /// <summary>脏标记记载：建虚拟屏前本机已有物理副屏（停投/崩溃兜底不得 /internal）。</summary>
    public static bool HadPhysicalSecondary
    {
        get
        {
            try
            {
                if (!File.Exists(MarkerPath)) return false;
                foreach (var line in File.ReadLines(MarkerPath))
                {
                    if (line.StartsWith("physical=1", StringComparison.OrdinalIgnoreCase))
                        return true;
                }
            }
            catch { /* ignore */ }

            return false;
        }
    }

    public static void Mark(bool hadPhysicalSecondary = false)
    {
        try
        {
            Directory.CreateDirectory(FlyScreenDataPaths.Root);
            File.WriteAllText(
                MarkerPath,
                DateTime.UtcNow.ToString("o") + Environment.NewLine
                + (hadPhysicalSecondary ? "physical=1" : "physical=0") + Environment.NewLine);
        }
        catch
        {
            // ignore
        }

        // 主进程被杀 → TopologyGuard；Guard 被先杀 → 保活定时重拉
        DisplayTopologyWatchdog.EnsureRunning();
    }

    public static void Clear()
    {
        try
        {
            if (File.Exists(MarkerPath))
                File.Delete(MarkerPath);
        }
        catch
        {
            // ignore
        }
    }
}
