using System.Text;
using FlyScreen.Services;

namespace FlyScreen.LockInput;

/// <summary>玄鸟·守护运行时状态（能力开关 / 主程序 Arm·Disarm），落在 AppData\FlyScreen\guard\。</summary>
public static class GuardRuntimeState
{
    public const string DisarmEventName = @"Local\FlyScreen.Guard.DisarmRelaunch";

    public static string GuardDirectory
    {
        get
        {
            var dir = Path.Combine(FlyScreenDataPaths.Root, "guard");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    private static string CapabilityPath => Path.Combine(GuardDirectory, "lockinput.capability");
    private static string ArmPath => Path.Combine(GuardDirectory, "appwatch.arm");

    public static void SetLockInputCapability(bool enabled)
    {
        try
        {
            File.WriteAllText(CapabilityPath, enabled ? "1" : "0", Encoding.UTF8);
        }
        catch { /* ignore */ }
    }

    public static bool IsLockInputCapabilityEnabled()
    {
        try
        {
            if (!File.Exists(CapabilityPath))
                return true; // 缺省与设置默认开启一致；服务侧仍受主程序 Apply 写入约束
            var t = File.ReadAllText(CapabilityPath).Trim();
            return t is "1" or "true" or "True";
        }
        catch
        {
            return false;
        }
    }

    /// <summary>主程序启动时登记 PID 与路径，并清除 Disarm。</summary>
    public static void ArmAppWatch(int pid, string exePath)
    {
        try
        {
            ClearDisarmEvent();
            File.WriteAllText(
                ArmPath,
                $"{pid}\n{exePath.Trim()}\n{DateTime.UtcNow:O}",
                Encoding.UTF8);
        }
        catch { /* ignore */ }
    }

    /// <summary>正常退出 / 更新 / 卸载：禁止拉起。</summary>
    public static void DisarmAppWatch()
    {
        try
        {
            using var ev = new EventWaitHandle(true, EventResetMode.ManualReset, DisarmEventName);
            ev.Set();
        }
        catch { /* ignore */ }

        ClearAppWatchArm();
    }

    public static void ClearAppWatchArm()
    {
        try
        {
            if (File.Exists(ArmPath))
                File.Delete(ArmPath);
        }
        catch { /* ignore */ }
    }

    public static bool IsAppWatchDisarmed()
    {
        try
        {
            using var ev = EventWaitHandle.OpenExisting(DisarmEventName);
            return ev.WaitOne(0);
        }
        catch (WaitHandleCannotBeOpenedException)
        {
            return false;
        }
        catch
        {
            return false;
        }
    }

    public static bool TryReadAppWatch(out int pid, out string exePath)
    {
        pid = 0;
        exePath = "";
        try
        {
            if (!File.Exists(ArmPath))
                return false;
            var lines = File.ReadAllLines(ArmPath);
            if (lines.Length < 2)
                return false;
            if (!int.TryParse(lines[0].Trim(), out pid) || pid <= 0)
                return false;
            exePath = lines[1].Trim();
            return !string.IsNullOrWhiteSpace(exePath);
        }
        catch
        {
            return false;
        }
    }

    private static void ClearDisarmEvent()
    {
        try
        {
            using var ev = new EventWaitHandle(false, EventResetMode.ManualReset, DisarmEventName);
            ev.Reset();
        }
        catch { /* ignore */ }
    }
}
