using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using FlyScreen.Helpers;
using FlyScreen.LockInput;
using Microsoft.Win32;

namespace FlyScreen.Guard;

/// <summary>
/// 登录前会话宿主：开机后把主程序以 <c>--prelogon</c> 拉进控制台会话，
/// 保证重启/唤醒后、用户登录前就能连上并投影登录界面。
/// <para>
/// 用户登录后必须让位，改由当前用户身份的主程序接管托盘和穿边。
/// 登录前那份是 SYSTEM 会话宿主，不能继续冒充登录后的主程序。
/// </para>
/// </summary>
internal static class PrelogonHost
{
    public const string PrelogonArg = "--prelogon";

    private static readonly object Gate = new();
    private static Process? _child;
    private static bool _started;
    private static bool _childIsPrelogon;
    private static bool _awaitingUserInstance;
    private static long _logonTick;
    private static int _consecutiveFailures;
    private const int MaxConsecutiveFailures = 3;
    private static bool _skipAutoLaunch;
    private static string _lastNote = "";
    /// <summary>本控制台会话是否经历过未登录。用于区分「刚登录、应等计划任务」和「服务启动时已经登录」。</summary>
    private static bool _sawLoggedOff;
    /// <summary>登录计划任务超时后，是否已做过一次独立补启动。</summary>
    private static bool _logonTaskRun;
    private static long _logonTaskTick;
    /// <summary>登录后等待计划任务独立启动的时限。任务本身延迟 5 秒，需留出启动时间。</summary>
    private const int LogonTaskWaitMs = 25000;

    /// <summary>周期调用（2 秒一次）：读取登记 → 判断是否该由服务托管 → 拉起/让位。</summary>
    public static void Tick()
    {
        lock (Gate) TickCore();
    }

    /// <summary>服务停止时脱管：不杀主程序，只丢掉对本服务拉起实例的跟踪。</summary>
    public static void Detach()
    {
        lock (Gate) DetachCore("守护服务已停止：脱管当前实例（不结束主程序）");
    }

    /// <summary>兼容旧调用：停服务不再结束主程序。</summary>
    public static void Stop() => Detach();

    /// <summary>当前是否正在跟踪这份 pid（由本服务登录前拉起）。</summary>
    public static bool IsTracking(int pid)
    {
        lock (Gate)
        {
            try { return _child is { HasExited: false } c && c.Id == pid; }
            catch { return false; }
        }
    }

    /// <summary>用户登录：登录前会话宿主让位，随后由登录计划任务独立启动主程序。</summary>
    public static void OnLogon()
    {
        lock (Gate)
        {
            _awaitingUserInstance = true;
            _logonTick = Environment.TickCount64;
            _logonTaskRun = false;
            _logonTaskTick = 0;
            _started = false;
            if (IsAlive(_child) && _childIsPrelogon)
                Note("用户已登录：等待登录前会话宿主退出，随后启动当前用户身份的主程序");
            TickCore();
        }
    }

    /// <summary>注销：不把用户主动退出的实例重新拉起。</summary>
    public static void OnLogoff()
    {
        lock (Gate) TickCore();
    }

    private static void TickCore()
    {
        if (GuardRuntimeState.IsInstallHoldActive())
            return;

        if (!GuardRuntimeState.TryReadPrelogonLaunch(out var enabled, out var exe) || !enabled)
        {
            DetachCore("已关闭自启：脱管当前实例（不再开机启动）");
            return;
        }

        var session = SessionAgent.ActiveConsoleSessionId();
        if (session == 0xFFFFFFFF)
            return;

        if (GuardRuntimeState.TryConsumePrelogonSkipOnce(session))
        {
            _skipAutoLaunch = true;
            Note("安装器要求本次不自动启动：守护继续运行，等用户手动启动后恢复监护");
        }

        if (_skipAutoLaunch)
        {
            if (!IsForeignInstanceRunning(session, exe))
                return;

            _skipAutoLaunch = false;
            _started = true;
            _consecutiveFailures = 0;
            Note("用户已手动启动：守护恢复监护");
            return;
        }

        var loggedOn = ConsoleSessionWatcher.IsSessionLoggedOn(session);
        if (!loggedOn)
            _sawLoggedOff = true;

        // 登录后登录前宿主必须让位。不能只等 OnLogon：服务漏事件、或子进程标记丢失时，
        // SYSTEM 宿主会一直留着，用户桌面没有托盘，登录页投影也对不上。
        // 让位后由登录计划任务独立启动用户主程序，守护不再代为拉起。
        if (loggedOn && HasPrelogonApp(session, exe))
        {
            if (!_awaitingUserInstance || _logonTick == 0)
            {
                _awaitingUserInstance = true;
                _logonTick = Environment.TickCount64;
                _logonTaskRun = false;
                _logonTaskTick = 0;
                Note("用户已登录：等待登录前会话宿主退出，随后启动当前用户身份的主程序");
            }

            if (HasUserApp(session, exe))
            {
                KillPrelogonApps(session, exe);
                Note("用户主程序已在线：已结束残留的登录前会话宿主");
                _awaitingUserInstance = false;
                return;
            }

            // 必须赶在登录计划任务（延迟 5 秒）之前让出单实例，否则任务拉起的主程序会因已有实例立刻退出。
            if (Environment.TickCount64 - _logonTick < 2000)
                return;

            // 先结束 SYSTEM 宿主释放单实例互斥，随后由登录计划任务独立启动用户主程序。
            KillPrelogonApps(session, exe);
            DisposeChild();
            _childIsPrelogon = false;
            _started = false;
            _logonTaskRun = false;
            _logonTaskTick = 0;
            Note("登录前会话宿主未及时退出，已结束以便启动用户主程序");
            return;
        }

        if (IsAlive(_child))
        {
            try
            {
                if (_child!.StartTime < DateTime.Now.AddMinutes(-1))
                    _consecutiveFailures = 0;
            }
            catch { /* ignore */ }

            if (loggedOn)
                _awaitingUserInstance = false;
            return;
        }

        if (_child != null)
        {
            var handoff = _childIsPrelogon && loggedOn;
            var abnormal = IsAbnormalChildExit(_child);
            DisposeChild();
            _childIsPrelogon = false;
            if (handoff)
            {
                GuardRuntimeState.ClearCrashMarker();
                _started = false;
                _consecutiveFailures = 0;
                _awaitingUserInstance = true;
                if (_logonTick == 0)
                    _logonTick = Environment.TickCount64;
                Note("登录前会话宿主已让位，准备启动当前用户身份的主程序");
            }
            else if (GuardRuntimeState.IsAppWatchDisarmed() || !abnormal)
            {
                try { GuardRuntimeState.DisarmAppWatch(); } catch { /* ignore */ }
                GuardRuntimeState.ClearCrashMarker();
                _started = true;
                _awaitingUserInstance = false;
                _consecutiveFailures = 0;
                Note("实例已由用户退出，本次登录期间不再自动拉起");
                return;
            }
            else
            {
                _consecutiveFailures++;
                if (_consecutiveFailures >= MaxConsecutiveFailures)
                {
                    _started = true;
                    Note($"连续 {_consecutiveFailures} 次启动后立即退出，本次登录期间不再自动拉起");
                    return;
                }

                GuardRuntimeState.ClearCrashMarker();
                Note("实例异常退出，稍后重试");
                _started = false;
            }
        }

        if (_started)
            return;

        if (IsForeignInstanceRunning(session, exe))
        {
            _started = true;
            _awaitingUserInstance = false;
            _logonTaskRun = false;
            _consecutiveFailures = 0;
            return;
        }

        if (string.IsNullOrWhiteSpace(exe) || !File.Exists(exe))
        {
            Note($"主程序路径无效，暂不启动：{exe}");
            return;
        }

        // 登录后主程序必须独立启动：由登录计划任务拉起，守护不得抢先 CreateProcess。
        if (loggedOn)
        {
            if (!_awaitingUserInstance || _logonTick == 0)
            {
                _awaitingUserInstance = true;
                _logonTick = Environment.TickCount64;
            }

            var waited = Environment.TickCount64 - _logonTick;
            if (_sawLoggedOff && waited < LogonTaskWaitMs)
            {
                Note("用户已登录：等待登录计划任务独立启动主程序");
                return;
            }

            if (!_logonTaskRun)
            {
                if (AutoStartHelper.TryRunLogonTask(out var runError))
                {
                    _logonTaskRun = true;
                    _logonTaskTick = Environment.TickCount64;
                    Note(_sawLoggedOff
                        ? "登录计划任务超时，已再触发一次独立启动"
                        : "服务启动时用户已登录，已触发登录计划任务独立启动主程序");
                    return;
                }

                Note("登录计划任务未能启动：" + runError);
                return;
            }

            if (Environment.TickCount64 - _logonTaskTick < 12000)
                return;

            _logonTaskRun = false;
            Note("登录计划任务仍未独立启动主程序，准备再触发一次");
            return;
        }

        var dataRoot = ResolveLastLoggedOnDataRoot();
        var launchArg = loggedOn ? AutoStartHelper.AutostartArg : PrelogonArg;
        var args = string.IsNullOrWhiteSpace(dataRoot)
            ? launchArg
            : $"{launchArg} --data-root \"{dataRoot}\"";

        if (SessionAgent.TryLaunchInConsoleSession(exe, args, out var proc) && proc != null)
        {
            _child = proc;
            _childIsPrelogon = !loggedOn;
            _started = true;
            _awaitingUserInstance = false;
            Note(string.IsNullOrWhiteSpace(dataRoot)
                ? $"已拉起：{exe} {launchArg}（pid {proc.Id}）"
                : $"已拉起（配置根 {dataRoot}）：{exe} {launchArg}（pid {proc.Id}）");
        }
        else
        {
            Note("拉起失败（控制台会话/令牌未就绪），2 秒后重试");
        }
    }

    private static bool IsAbnormalChildExit(Process child)
    {
        if (GuardRuntimeState.HasCrashMarker())
            return true;

        try
        {
            if (child.HasExited)
                return GuardRuntimeState.IsAbnormalExitCode(child.ExitCode);
        }
        catch { /* ignore */ }

        return false;
    }

    private static void DisposeChild()
    {
        try { _child?.Dispose(); } catch { /* ignore */ }
        _child = null;
    }

    /// <summary>放开对本服务拉起的实例的监护：不杀进程，只是不再由守护重启它。</summary>
    private static void DetachCore(string note)
    {
        _started = false;
        _awaitingUserInstance = false;
        _childIsPrelogon = false;
        _logonTaskRun = false;
        _logonTaskTick = 0;

        if (_child == null)
            return;

        try { _child.Dispose(); } catch { /* ignore */ }
        _child = null;
        Note(note);
    }

    private static bool IsAlive(Process? p)
    {
        try { return p != null && !p.HasExited; }
        catch { return false; }
    }

    /// <summary>控制台会话里是否还留着登录前拉起的 SYSTEM 主程序。</summary>
    private static bool HasPrelogonApp(uint session, string exePath)
    {
        if (IsAlive(_child) && (_childIsPrelogon || IsSystemProcess(_child!)))
            return true;
        return FindPrelogonPid(session, exePath) != 0;
    }

    private static void KillPrelogonApps(uint session, string exePath)
    {
        try
        {
            if (IsAlive(_child) && (_childIsPrelogon || IsSystemProcess(_child!)))
                _child!.Kill(entireProcessTree: true);
        }
        catch { /* ignore */ }

        foreach (var pid in EnumAppPids(session, exePath))
        {
            try
            {
                using var p = Process.GetProcessById(pid);
                if (!p.HasExited && IsSystemProcess(p))
                    p.Kill(entireProcessTree: true);
            }
            catch { /* ignore */ }
        }
    }

    private static int FindPrelogonPid(uint session, string exePath)
    {
        foreach (var pid in EnumAppPids(session, exePath))
        {
            try
            {
                using var p = Process.GetProcessById(pid);
                if (!p.HasExited && IsSystemProcess(p))
                    return pid;
            }
            catch { /* ignore */ }
        }

        return 0;
    }

    /// <summary>控制台会话里是否已有当前用户身份的主程序（提升后的管理员进程也算用户，不算 SYSTEM）。</summary>
    private static bool HasUserApp(uint session, string exePath)
    {
        foreach (var pid in EnumAppPids(session, exePath))
        {
            try
            {
                using var p = Process.GetProcessById(pid);
                if (!p.HasExited && !IsSystemProcess(p))
                    return true;
            }
            catch { /* ignore */ }
        }

        return false;
    }

    private static List<int> EnumAppPids(uint session, string exePath)
    {
        var ids = new List<int>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "FlyScreen", "FlyScreen.App.Maui" };
        var self = Path.GetFileNameWithoutExtension(exePath);
        if (!string.IsNullOrWhiteSpace(self))
            names.Add(self);

        foreach (var name in names)
        {
            Process[] list;
            try { list = Process.GetProcessesByName(name); }
            catch { continue; }

            foreach (var p in list)
            {
                try
                {
                    if ((uint)p.SessionId == session)
                        ids.Add(p.Id);
                }
                catch { /* ignore */ }
                finally { p.Dispose(); }
            }
        }

        return ids;
    }

    private static bool IsSystemProcess(Process process)
    {
        var handle = IntPtr.Zero;
        var token = IntPtr.Zero;
        var info = IntPtr.Zero;
        try
        {
            handle = OpenProcess(ProcessQueryLimitedInformation, false, process.Id);
            if (handle == IntPtr.Zero) return false;
            if (!OpenProcessToken(handle, TokenQuery, out token) || token == IntPtr.Zero)
                return false;

            var size = 0;
            GetTokenInformation(token, TokenUser, IntPtr.Zero, 0, out size);
            if (size <= 0) return false;
            info = Marshal.AllocHGlobal(size);
            if (!GetTokenInformation(token, TokenUser, info, size, out _))
                return false;

            var sidPtr = Marshal.ReadIntPtr(info);
            var sid = new System.Security.Principal.SecurityIdentifier(sidPtr);
            return sid.IsWellKnown(System.Security.Principal.WellKnownSidType.LocalSystemSid);
        }
        catch
        {
            return false;
        }
        finally
        {
            if (info != IntPtr.Zero) Marshal.FreeHGlobal(info);
            if (token != IntPtr.Zero) CloseHandle(token);
            if (handle != IntPtr.Zero) CloseHandle(handle);
        }
    }

    private const uint ProcessQueryLimitedInformation = 0x1000;
    private const uint TokenQuery = 0x0008;
    private const int TokenUser = 1;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint access, bool inherit, int pid);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool GetTokenInformation(
        IntPtr token, int infoClass, IntPtr info, int infoLength, out int returnLength);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);

    /// <summary>异常拉起参数：已登录用 --autostart，否则用 --prelogon。</summary>
    internal static string BuildAppArgs()
    {
        var dataRoot = ResolveLastLoggedOnDataRoot();
        var session = SessionAgent.ActiveConsoleSessionId();
        var loggedOn = session != 0xFFFFFFFF && ConsoleSessionWatcher.IsSessionLoggedOn(session);
        var launchArg = loggedOn ? AutoStartHelper.AutostartArg : PrelogonArg;
        return string.IsNullOrWhiteSpace(dataRoot) ? launchArg : $"{launchArg} --data-root \"{dataRoot}\"";
    }

    /// <summary>
    /// 「最后登录用户」的数据根（<c>%APPDATA%\FlyScreen</c>）。
    /// 服务以 SYSTEM 运行，拿不到别人会话的环境变量，只能按剖面目录找：
    /// 枚举 ProfileList（含迁移过的用户目录）→ 挑带 FlyScreen 配置且最近写过的那份。
    /// 找不到返回 null，主程序退回自己的默认根。
    /// </summary>
    private static string? ResolveLastLoggedOnDataRoot()
        => ResolveLastLoggedOnDataRootPublic();

    /// <summary>供 <see cref="KernelHost"/> 复用同一套「最后登录用户配置根」解析。</summary>
    internal static string? ResolveLastLoggedOnDataRootPublic()
    {
        (string Root, DateTime Stamp)? best = null;

        foreach (var profile in EnumerateUserProfiles())
        {
            try
            {
                var root = Path.Combine(profile, "AppData", "Roaming", "FlyScreen");
                if (!Directory.Exists(root))
                    continue;

                var stamp = Directory.GetLastWriteTimeUtc(root);
                if (best == null || stamp > best.Value.Stamp)
                    best = (root, stamp);
            }
            catch { /* ignore */ }
        }

        return best?.Root;
    }

    private static IEnumerable<string> EnumerateUserProfiles()
    {
        var list = new List<string>();

        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(
                @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList");
            if (key != null)
            {
                foreach (var sub in key.GetSubKeyNames())
                {
                    try
                    {
                        using var item = key.OpenSubKey(sub);
                        if (item?.GetValue("ProfileImagePath") is string path
                            && path.Length > 0)
                            list.Add(path);
                    }
                    catch { /* ignore */ }
                }
            }
        }
        catch { /* ignore */ }

        if (list.Count == 0)
        {
            try
            {
                var users = Path.Combine(
                    Path.GetPathRoot(Environment.SystemDirectory) ?? @"C:\", "Users");
                if (Directory.Exists(users))
                    list.AddRange(Directory.GetDirectories(users));
            }
            catch { /* ignore */ }
        }

        return list.Where(p =>
            !p.Contains("systemprofile", StringComparison.OrdinalIgnoreCase)
            && !p.Contains("LocalService", StringComparison.OrdinalIgnoreCase)
            && !p.Contains("NetworkService", StringComparison.OrdinalIgnoreCase)
            && !p.TrimEnd('\\').EndsWith(@"\Default", StringComparison.OrdinalIgnoreCase)
            && !p.TrimEnd('\\').EndsWith(@"\Public", StringComparison.OrdinalIgnoreCase)
            && Directory.Exists(p));
    }

    /// <summary>
    /// 同机同产品的主程序进程名：WPF 端 <c>FlyScreen.exe</c>、MAUI 端 <c>FlyScreen.App.Maui.exe</c>。
    /// 两者共用同一份单实例互斥，任一在跑就代表「玄鸟已在运行」，守护不得再拉另一版
    /// （否则拉起的实例会被互斥立即踢出，表现为「托盘退出后又被拉起」的死循环）。
    /// 守护自身 FlyScreen.Guard.exe 与发布工具 FlyScreen.Setup.exe 不在其列。
    /// </summary>
    private static readonly string[] AppProcessNames = ["FlyScreen", "FlyScreen.App.Maui"];

    /// <summary>
    /// 控制台会话里是否已有玄鸟主程序（任一前端）。<paramref name="excludePid"/> 用于排除本服务自己拉起的那个。
    /// </summary>
    internal static bool IsAppInstanceRunning(string exePath, int excludePid = 0)
    {
        var session = SessionAgent.ActiveConsoleSessionId();
        if (session == 0xFFFFFFFF)
            return false; // 控制台会话尚未建立（刚开机）

        if (ScanProcesses(Path.GetFileNameWithoutExtension(exePath), session, excludePid))
            return true;

        foreach (var candidate in AppProcessNames)
            if (ScanProcesses(candidate, session, excludePid))
                return true;

        return false;
    }

    private static bool ScanProcesses(string name, uint session, int excludePid)
    {
        if (string.IsNullOrWhiteSpace(name))
            return false;

        try
        {
            foreach (var p in Process.GetProcessesByName(name))
            {
                try
                {
                    if (p.Id != excludePid && (uint)p.SessionId == session)
                        return true;
                }
                catch { /* ignore */ }
                finally { p.Dispose(); }
            }
        }
        catch { /* ignore */ }

        return false;
    }

    /// <summary>
    /// 控制台会话里是否已有同一程序的其它实例（登录后的用户身份实例 / 历史 prelogon）。
    /// 只看玄鸟家族 exe + 同一会话，并排除本服务自己拉起的那个 pid。
    /// </summary>
    private static bool IsForeignInstanceRunning(uint session, string exePath)
    {
        var name = Path.GetFileNameWithoutExtension(exePath);
        if (string.IsNullOrWhiteSpace(name))
            return false;

        var ownPid = 0;
        try { ownPid = _child is { HasExited: false } c ? c.Id : 0; } catch { /* ignore */ }

        if (ScanProcesses(name, session, ownPid))
            return true;

        return AppProcessNames.Any(candidate => ScanProcesses(candidate, session, ownPid));
    }

    /// <summary>只在状态变化时写一行，避免 2 秒一次的日志噪音。</summary>
    private static void Note(string message)
    {
        if (string.Equals(_lastNote, message, StringComparison.Ordinal))
            return;

        _lastNote = message;
        try
        {
            var path = Path.Combine(GuardRuntimeState.GuardDirectory, "prelogon.log");
            var info = new FileInfo(path);
            if (info.Exists && info.Length > 256 * 1024)
                File.Delete(path);

            File.AppendAllText(
                path,
                $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {message}{Environment.NewLine}",
                Encoding.UTF8);
        }
        catch { /* ignore */ }
    }
}
