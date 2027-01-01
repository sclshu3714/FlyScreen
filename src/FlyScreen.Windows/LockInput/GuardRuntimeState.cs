using System.Diagnostics;
using System.Security.AccessControl;
using System.Security.Principal;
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

    /// <summary>
    /// 确保 guard 目录对普通用户可写可改可删（服务以 SYSTEM 启动时调用一次）。
    /// <para>
    /// ProgramData 默认只给 Users「在本目录内创建文件」，该权限不继承到文件本身：
    /// 服务/管理员先写出来的 <c>appwatch.arm</c> 归 Administrators 所有、Users 只读，
    /// 用户身份的主程序既覆盖不了也删不掉，登记永远停在旧 pid，
    /// 守护便反复判「异常退出」并重新拉起 —— 表现为「托盘退出后又冒出来」。
    /// </para>
    /// 修法是给 guard 目录补一条 Users:Modify 的继承 ACE，并让已有文件重建继承。
    /// </summary>
    public static void EnsureGuardDirectoryWritable()
    {
        if (!OperatingSystem.IsWindows())
            return;

        try
        {
            var dir = GuardDirectory;
            var info = new DirectoryInfo(dir);
            var security = info.GetAccessControl();

            var users = new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null);
            var rule = new FileSystemAccessRule(
                users,
                FileSystemRights.Modify,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                PropagationFlags.None,
                AccessControlType.Allow);

            var already = security.GetAccessRules(true, true, typeof(SecurityIdentifier))
                .Cast<FileSystemAccessRule>()
                .Any(r => r.IdentityReference is SecurityIdentifier sid
                          && sid == users
                          && r.AccessControlType == AccessControlType.Allow
                          && (r.FileSystemRights & FileSystemRights.Modify) == FileSystemRights.Modify);

            if (!already)
            {
                security.AddAccessRule(rule);
                info.SetAccessControl(security);
            }

            // 已存在的文件不吃新继承：逐个补 ACE，让旧 arm/launch 文件立刻可被用户改写
            foreach (var path in Directory.EnumerateFiles(dir))
            {
                try
                {
                    var file = new FileInfo(path);
                    var fileSecurity = file.GetAccessControl();
                    var fileRule = new FileSystemAccessRule(users, FileSystemRights.Modify, AccessControlType.Allow);
                    if (fileSecurity.GetAccessRules(true, true, typeof(SecurityIdentifier))
                        .Cast<FileSystemAccessRule>()
                        .Any(r => r.IdentityReference is SecurityIdentifier sid2
                                  && sid2 == users
                                  && r.AccessControlType == AccessControlType.Allow
                                  && (r.FileSystemRights & FileSystemRights.Modify) == FileSystemRights.Modify))
                        continue;

                    fileSecurity.AddAccessRule(fileRule);
                    file.SetAccessControl(fileSecurity);
                }
                catch { /* 单个文件失败不影响其它 */ }
            }
        }
        catch { /* 非 SYSTEM 调用（无 WRITE_DAC）时静默跳过 */ }
    }

    private static string CapabilityPath => Path.Combine(GuardDirectory, "lockinput.capability");

    private static string ArmPath => Path.Combine(GuardDirectory, "appwatch.arm");
    private static string DisarmPath => Path.Combine(GuardDirectory, "appwatch.disarm");
    private static string CrashPath => Path.Combine(GuardDirectory, "appwatch.crash");
    private static string PrelogonPath => Path.Combine(GuardDirectory, "prelogon.launch");
    private static string SkipOncePath => Path.Combine(GuardDirectory, "prelogon.skiponce");
    private static string InstallHoldPath => Path.Combine(GuardDirectory, "install.hold");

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
    public static bool SetPrelogonLaunch(bool enabled, string? exePath)
    {
        try
        {
            Directory.CreateDirectory(GuardDirectory);
            File.WriteAllText(
                PrelogonPath,
                (enabled ? "1" : "0") + "\n" + (exePath ?? "").Trim() + "\n",
                Encoding.UTF8);
            return true;
        }
        catch (Exception ex)
        {
            AppLog.Warn($"登录前启动登记写入失败：{ex.Message}");
            return false;
        }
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

    /// <summary>主程序启动时登记 PID 与路径，并清除 Disarm（新实例视为受守护托管）。</summary>
    public static void ArmAppWatch(int pid, string exePath)
    {
        try
        {
            ClearDisarm();
            ClearDisarmEvent();
            // 第三行记进程启动时刻：重启后 pid 可能被复用，服务侧靠它判断「还是不是同一个进程」
            WriteShared(
                ArmPath,
                $"{pid}\n{exePath.Trim()}\n{TryReadStartTicks(pid)}\n");
        }
        catch { /* ignore */ }
    }

    /// <summary>
    /// 写共享状态文件。ProgramData 下的旧文件若归管理员/服务所有，普通用户没有写权限，
    /// 直接覆盖会抛 UnauthorizedAccessException；此时先删后建再写一次。
    /// （目录权限由 <see cref="EnsureGuardDirectoryWritable"/> 从根上修掉。）
    /// </summary>
    private static void WriteShared(string path, string content)
    {
        try
        {
            File.WriteAllText(path, content, Encoding.UTF8);
            return;
        }
        catch (UnauthorizedAccessException) { /* 落到删除重写 */ }
        catch (IOException) { /* 同上 */ }

        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch { /* ignore */ }

        File.WriteAllText(path, content, Encoding.UTF8);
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

    /// <summary>登记的进程是否仍是「同一个进程」（校验启动时刻，抵御 pid 复用）。进程已退出视为不同。</summary>
    public static bool IsArmedProcessAlive(int pid, long startTicks)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            if (p.HasExited)
                return false;
            if (startTicks <= 0)
                return true; // 旧格式 / 读不到启动时刻：只要进程还在就认
            return p.StartTime.ToUniversalTime().Ticks == startTicks;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>正常退出 / 更新 / 卸载：写入脱管标记并清除 arm，禁止守护拉起。</summary>
    public static void DisarmAppWatch()
    {
        try
        {
            // 文件标记为权威：服务（Session 0）与主程序（Session 1）在 ProgramData 同一目录，
            // 不依赖跨会话命名事件（Local 命名空间按会话隔离，服务端读不到主程序 Set 的事件）。
            WriteShared(DisarmPath, DateTime.UtcNow.ToString("O"));
        }
        catch { /* ignore */ }

        // 命名事件仅作辅助，保留兼容；守护侧判定以文件为准。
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

    /// <summary>清除脱管标记（新实例 Arm 或服务启动新班次时调用）。</summary>
    public static void ClearDisarm()
    {
        try
        {
            if (File.Exists(DisarmPath))
                File.Delete(DisarmPath);
        }
        catch { /* ignore */ }
    }

    public static bool IsAppWatchDisarmed()
    {
        // 权威：脱管文件存在即不拉起。
        try
        {
            if (File.Exists(DisarmPath))
                return true;
        }
        catch { /* ignore */ }

        // 辅助：兼容旧事件（跨会话可能失效，仅作补充）。
        try
        {
            using var ev = EventWaitHandle.OpenExisting(DisarmEventName);
            return ev.WaitOne(0);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// 读取 arm 登记。<b>进程已退出仍返回 true</b>：守护要靠这份登记判断「刚才那份实例没了」，
    /// 若在这里因进程不在而返回 false，异常退出永远走不到拉起。
    /// </summary>
    public static bool TryReadAppWatch(out int pid, out string exePath)
        => TryReadAppWatch(out pid, out exePath, out _);

    public static bool TryReadAppWatch(out int pid, out string exePath, out long startTicks)
    {
        pid = 0;
        exePath = "";
        startTicks = 0;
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

            if (lines.Length > 2)
                _ = long.TryParse(lines[2].Trim(), out startTicks);

            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>崩溃即将终止时落盘，守护据此与「任务管理器结束进程」区分。</summary>
    public static void MarkCrash()
    {
        try
        {
            WriteShared(CrashPath, DateTime.UtcNow.ToString("O") + "\n" + Environment.ProcessId);
        }
        catch { /* ignore */ }
    }

    public static bool HasCrashMarker()
    {
        try { return File.Exists(CrashPath); }
        catch { return false; }
    }

    public static void ClearCrashMarker()
    {
        try
        {
            if (File.Exists(CrashPath))
                File.Delete(CrashPath);
        }
        catch { /* ignore */ }
    }

    /// <summary>
    /// 退出码是否像崩溃：<c>0</c> 为正常退出，<c>1</c> 多为任务管理器/TerminateProcess。
    /// 其余（NTSTATUS、CLR 0xE0434352 等）按异常退出拉起。
    /// </summary>
    public static bool IsAbnormalExitCode(int exitCode)
    {
        var u = unchecked((uint)exitCode);
        if (u is 0 or 1)
            return false;
        return true;
    }

    /// <summary>安装器占用：安装期间守护不得拉起主程序。</summary>
    public static void WriteInstallHold()
    {
        try
        {
            WriteShared(InstallHoldPath, Environment.ProcessId.ToString());
        }
        catch { /* ignore */ }
    }

    public static void ClearInstallHold()
    {
        try
        {
            if (File.Exists(InstallHoldPath))
                File.Delete(InstallHoldPath);
        }
        catch { /* ignore */ }
    }

    /// <summary>安装器仍在跑则禁止守护拉起；安装器已死则清掉残留标记。</summary>
    public static bool IsInstallHoldActive()
    {
        try
        {
            if (!File.Exists(InstallHoldPath))
                return false;

            var text = File.ReadAllText(InstallHoldPath).Trim();
            if (int.TryParse(text, out var pid) && pid > 0)
            {
                try
                {
                    using var p = Process.GetProcessById(pid);
                    if (!p.HasExited)
                        return true;
                }
                catch { /* 安装器已退出 */ }
            }

            ClearInstallHold();
            return false;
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
