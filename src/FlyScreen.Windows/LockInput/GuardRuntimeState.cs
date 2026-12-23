using System.Diagnostics;
using System.Text;
using FlyScreen.Services;

namespace FlyScreen.LockInput;

/// <summary>玄鸟·守护运行时状态（能力开关 / 主程序 Arm·Disarm），落在 AppData\FlyScreen\guard\。</summary>
public static class GuardRuntimeState
{
    public const string DisarmEventName = @"Local\FlyScreen.Guard.DisarmRelaunch";

    /// <summary>
    /// 守护公共数据根。<b>必须</b>是程序与 SYSTEM 服务都看得到的同一目录：
    /// 用 %APPDATA% 时服务侧会落到 systemprofile\AppData，与用户写的状态不是同一份，
    /// 表现为「能力开关 / 崩溃拉起 / 登录前启动」永远不生效。
    /// </summary>
    public static string GuardRoot
    {
        get
        {
            var common = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
            if (!string.IsNullOrWhiteSpace(common))
                return Path.Combine(common, "FlyScreen");

            return FlyScreenDataPaths.Root; // 极端兜底（无 ProgramData 的环境）
        }
    }

    public static string GuardDirectory
    {
        get
        {
            var dir = Path.Combine(GuardRoot, "guard");
            try { Directory.CreateDirectory(dir); } catch { /* 由调用方判定可用性 */ }
            return dir;
        }
    }

    private static string CapabilityPath => Path.Combine(GuardDirectory, "lockinput.capability");
    private static string ArmPath => Path.Combine(GuardDirectory, "appwatch.arm");
    private static string PrelogonPath => Path.Combine(GuardDirectory, "prelogon.launch");
    private static string SkipOncePath => Path.Combine(GuardDirectory, "prelogon.skiponce");

    /// <summary>
    /// 安装器写入：本次控制台会话不要由守护拉起（用户在安装完成页选择「不启动」）。
    /// 只影响这一次，下次开机/下次登录自启照旧。
    /// </summary>
    public static void WritePrelogonSkipOnce(uint sessionId)
    {
        try
        {
            Directory.CreateDirectory(GuardDirectory);
            File.WriteAllText(SkipOncePath, sessionId.ToString(), Encoding.UTF8);
        }
        catch { /* ignore */ }
    }

    /// <summary>读取并消费「本次会话不拉起」标记；标记属于其它会话时作废并放行。</summary>
    public static bool TryConsumePrelogonSkipOnce(uint sessionId)
    {
        try
        {
            if (!File.Exists(SkipOncePath))
                return false;

            var text = File.ReadAllText(SkipOncePath).Trim();
            try { File.Delete(SkipOncePath); } catch { /* ignore */ }
            return !uint.TryParse(text, out var target) || target == sessionId;
        }
        catch
        {
            return false;
        }
    }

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

    /// <summary>
    /// 登录前启动登记：<c>1</c> 表示由守护服务在开机时把主程序拉进控制台会话（--prelogon）。
    /// 服务以 SYSTEM 读取，所以落在 <see cref="GuardDirectory"/>（ProgramData），不能用用户 AppData。
    /// </summary>
    public static void SetPrelogonLaunch(bool enabled, string? exePath)
    {
        try
        {
            Directory.CreateDirectory(GuardDirectory);
            File.WriteAllText(
                PrelogonPath,
                (enabled ? "1" : "0") + "\n" + (exePath ?? "").Trim() + "\n",
                Encoding.UTF8);
        }
        catch { /* ignore */ }
    }

    /// <summary>读取登录前启动登记；文件缺失视为未开启。</summary>
    public static bool TryReadPrelogonLaunch(out bool enabled, out string exePath)
    {
        enabled = false;
        exePath = "";
        try
        {
            if (!File.Exists(PrelogonPath))
                return false;

            var lines = File.ReadAllLines(PrelogonPath);
            enabled = lines.Length > 0 && lines[0].Trim() is "1" or "true" or "True";
            exePath = lines.Length > 1 ? lines[1].Trim() : "";
            return true;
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
            // 第三行记进程启动时刻：重启后 pid 可能被复用，服务侧靠它判断「还是不是同一个进程」
            File.WriteAllText(
                ArmPath,
                $"{pid}\n{exePath.Trim()}\n{TryReadStartTicks(pid)}\n",
                Encoding.UTF8);
        }
        catch { /* ignore */ }
    }

    private static long TryReadStartTicks(int pid)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            return p.StartTime.ToUniversalTime().Ticks;
        }
        catch
        {
            return 0;
        }
    }

    /// <summary>登记的进程是否仍是「同一个进程」（校验启动时刻，抵御 pid 复用）。</summary>
    private static bool StillSameProcess(int pid, long startTicks)
    {
        if (startTicks <= 0)
            return true; // 旧格式 / 读不到，放行由存活判断兜底

        try
        {
            using var p = Process.GetProcessById(pid);
            return p.StartTime.ToUniversalTime().Ticks == startTicks;
        }
        catch
        {
            return false;
        }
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
            if (string.IsNullOrWhiteSpace(exePath))
                return false;

            var startTicks = 0L;
            if (lines.Length > 2)
                _ = long.TryParse(lines[2].Trim(), out startTicks);

            return StillSameProcess(pid, startTicks);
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
