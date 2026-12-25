using System.Diagnostics;
using System.IO;
using System.Text;
using FlyScreen.Helpers;
using FlyScreen.LockInput;
using Microsoft.Win32;

namespace FlyScreen.Guard;

/// <summary>
/// 登录前宿主：开机（服务启动）后把主程序以 <c>--prelogon</c> 拉进控制台会话，
/// 保证「无人登录 / 刚重启」时端口已监听、画面可推登录界面。
/// <para>
/// 全程单实例：开机拉起后 <b>登录、注销、切换用户都不切换进程</b>，网络连接自始至终不重建
/// （切换必然导致远程连接断开，已明确不接受）。主程序自己感知登录状态并把界面/托盘放到用户桌面。
/// 同一会话内只允许一份实例，避免抢监听端口。
/// </para>
/// </summary>
internal static class PrelogonHost
{
    public const string PrelogonArg = "--prelogon";

    private static readonly object Gate = new();
    private static Process? _child;

    /// <summary>本班次是否已经启动过（用户主动退出后不复活，直到注销/切换用户或下次开机）。</summary>
    private static bool _started;

    /// <summary>
    /// 连续「拉起后立即退出」的次数。达到上限就停止本班次的自动拉起：
    /// 主程序启动即崩时（例如被单实例互斥踢出、依赖缺失），否则会 14 秒一轮无限重试。
    /// </summary>
    private static int _consecutiveFailures;
    private const int MaxConsecutiveFailures = 3;

    /// <summary>
    /// 本次运行期间「不自动启动程序」（安装器在完成页取消勾选「启动」时写入的 skiponce）。
    /// 与 <see cref="_started"/> 无关：只拦自动拉起，用户手动启动后立即解除。
    /// </summary>
    private static bool _skipAutoLaunch;
    private static string _lastNote = "";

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

    /// <summary>
    /// 用户登录：<b>不再切换实例</b>。已经由守护在登录前拉起的那个进程继续服务，
    /// 网络连接不重建，所以远程连接不会断；界面/托盘由主程序自己感知登录后接管。
    /// </summary>
    public static void OnLogon()
    {
        lock (Gate)
        {
            if (IsAlive(_child))
                Note("用户已登录：继续由同一实例服务（不切换进程，连接不断）");
            else
                TickCore();
        }
    }

    /// <summary>
    /// 注销/断开：<b>不再复活</b>已被用户主动退出的实例。
    /// 语义只有两个恢复点：用户主动启动程序，或下次开机（服务重启）；
    /// 注销不算「这次不算数」，否则用户刚退出就会被重新拉起。
    /// </summary>
    public static void OnLogoff()
    {
        lock (Gate)
        {
            TickCore();
        }
    }

    private static void TickCore()
    {
        if (GuardRuntimeState.IsInstallHoldActive())
            return; // 安装器占用期间不拉起、不监视，避免安装中途被守护抢跑

        if (!GuardRuntimeState.TryReadPrelogonLaunch(out var enabled, out var exe) || !enabled)
        {
            // 关闭自启 = 以后开机不再启动，不是「现在把这个正在用的程序关掉」：
            // 只脱管（下次不再拉起、不再监视），绝不 Kill。
            DetachCore("已关闭自启：脱管当前实例（不再开机启动）");
            return;
        }

        var session = SessionAgent.ActiveConsoleSessionId();
        if (session == 0xFFFFFFFF)
            return; // 控制台会话尚未建立（刚开机），下次再试

        // 安装器要求本次不要「自动拉起」（安装完成页取消勾选「启动」）：只抑制自动启动，
        // 不抑制守护本身——服务照常履职；用户随后自己启动程序即恢复监护。
        if (GuardRuntimeState.TryConsumePrelogonSkipOnce(session))
        {
            _skipAutoLaunch = true;
            Note("安装器要求本次不自动启动：守护继续运行，等用户手动启动后恢复监护");
        }

        if (_skipAutoLaunch)
        {
            if (!IsForeignInstanceRunning(session, exe))
                return; // 用户还没启动程序：守护不代为拉起

            // 用户手动启动了程序：结束「本次不自动启动」，之后按常规监护（不抢端口、不重复拉起）。
            // _started 记为本班次已有实例在服务：用户主动退出后不复活，异常退出由 AppRelaunchWatch 拉起。
            _skipAutoLaunch = false;
            _started = true;
            _consecutiveFailures = 0;
            Note("用户已手动启动：守护恢复监护（主动退出不复活，异常退出由 appwatch 拉起）");
            return;
        }

        // 本服务拉起的实例还活着：什么都不做。登录与否都继续用它，绝不重启换人。
        if (IsAlive(_child))
        {
            // 稳定运行满 1 分钟才算真正拉起成功，否则启动即退会被误判成健康
            try
            {
                if (_child!.StartTime < DateTime.Now.AddMinutes(-1))
                    _consecutiveFailures = 0;
            }
            catch { /* ignore */ }

            return;
        }

        // 已经退出：主动退出 / 结束进程不复活；崩溃才重试。
        if (_child != null)
        {
            var abnormal = IsAbnormalChildExit(_child);
            DisposeChild();
            if (GuardRuntimeState.IsAppWatchDisarmed() || !abnormal)
            {
                try { GuardRuntimeState.DisarmAppWatch(); } catch { /* ignore */ }
                GuardRuntimeState.ClearCrashMarker();
                _started = true;
                _consecutiveFailures = 0;
                Note("实例已由用户退出，本次登录期间不再自动拉起");
                return;
            }

            _consecutiveFailures++;
            if (_consecutiveFailures >= MaxConsecutiveFailures)
            {
                _started = true;
                Note($"连续 {_consecutiveFailures} 次启动后立即退出，本次登录期间不再自动拉起（请手动启动一次以排查）");
                return;
            }

            GuardRuntimeState.ClearCrashMarker();
            Note("实例异常退出，稍后重试");
            _started = false;
        }

        // 本次班次已经启动过（用户退出过），不复活
        if (_started)
            return;

        // 会话里已有同一程序的其它实例（用户手动双击，或换了另一前端在跑）：
        // 不抢端口，也不另起一份；说明环境正常，失败计数清零。
        if (IsForeignInstanceRunning(session, exe))
        {
            // 用户已手动拉起：记为本班次已有实例。之后主动退出不由这里复活，崩溃交给 appwatch。
            _started = true;
            _consecutiveFailures = 0;
            return;
        }

        if (string.IsNullOrWhiteSpace(exe) || !File.Exists(exe))
        {
            Note($"主程序路径无效，暂不启动：{exe}");
            return;
        }

        // 数据根指向「最后登录用户」的配置：否则 SYSTEM 会读 systemprofile 那套默认配置，
        // 登录前端口/密钥和自己设置的不一致，远端连不上
        var dataRoot = ResolveLastLoggedOnDataRoot();
        var args = string.IsNullOrWhiteSpace(dataRoot)
            ? PrelogonArg
            : $"{PrelogonArg} --data-root \"{dataRoot}\"";

        if (SessionAgent.TryLaunchInConsoleSession(exe, args, out var proc) && proc != null)
        {
            _child = proc;
            _started = true;
            Note(string.IsNullOrWhiteSpace(dataRoot)
                ? $"已登录前拉起（未找到用户配置，用默认根）：{exe} {PrelogonArg}（pid {proc.Id}）"
                : $"已登录前拉起（配置根 {dataRoot}）：{exe}（pid {proc.Id}）");
        }
        else
        {
            Note("登录前拉起失败（控制台会话/令牌未就绪），2 秒后重试");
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
        // 关闭自启后重新打开时要能再次拉起
        _started = false;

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

    /// <summary>主程序启动参数（不含 <see cref="PrelogonArg"/>）：数据根指向最后登录用户的配置根。</summary>
    internal static string BuildAppArgs()
    {
        var dataRoot = ResolveLastLoggedOnDataRoot();
        return string.IsNullOrWhiteSpace(dataRoot) ? "" : $"--data-root \"{dataRoot}\"";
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
