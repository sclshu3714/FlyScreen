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

    /// <summary>实例启动后多久内退出视为「启动即崩」，允许重试（超过则视为用户主动退出）。</summary>
    private const long StartupCrashWindowMs = 20_000;

    private static readonly object Gate = new();
    private static Process? _child;

    /// <summary>本班次是否已经启动过（用户主动退出后不复活，直到注销/切换用户或下次开机）。</summary>
    private static bool _started;

    /// <summary>
    /// 本次运行期间「不自动启动程序」（安装器在完成页取消勾选「启动」时写入的 skiponce）。
    /// 与 <see cref="_started"/> 无关：只拦自动拉起，用户手动启动后立即解除。
    /// </summary>
    private static bool _skipAutoLaunch;
    private static long _startedAtTick;
    private static string _lastNote = "";

    /// <summary>周期调用（2 秒一次）：读取登记 → 判断是否该由服务托管 → 拉起/让位。</summary>
    public static void Tick()
    {
        lock (Gate) TickCore();
    }

    /// <summary>停止本服务拉起的实例（不触碰用户身份实例）。</summary>
    public static void Stop()
    {
        lock (Gate) StopCore();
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
            Note("用户已手动启动：守护恢复监护（主动退出不复活，异常退出由 appwatch 拉起）");
            return;
        }

        // 本服务拉起的实例还活着：什么都不做。登录与否都继续用它，绝不重启换人。
        if (IsAlive(_child))
            return;

        // 已经退出：分清「启动即崩」和「用户主动退出」
        if (_child != null)
        {
            var lived = Environment.TickCount64 - _startedAtTick;
            StopCore();
            if (lived >= StartupCrashWindowMs)
            {
                // 跑了一段时间才退出 = 用户在托盘里退出了程序。本班次不再复活，
                // 直到注销/切换用户（届时需要无人值守在线）或下次开机。
                _started = true;
                Note("实例已由用户退出，本次登录期间不再自动拉起");
                return;
            }

            Note("实例启动后很快退出（疑似启动失败），稍后重试");
            _started = false;
        }

        // 本次班次已经启动过（用户退出过），不复活
        if (_started)
            return;

        // 会话里已有同一程序的其它实例（用户手动双击，单实例互斥会把它并回常驻实例）：
        // 不抢端口，也不另起一份。
        if (IsForeignInstanceRunning(session, exe))
            return;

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
            _startedAtTick = Environment.TickCount64;
            Note(string.IsNullOrWhiteSpace(dataRoot)
                ? $"已登录前拉起（未找到用户配置，用默认根）：{exe} {PrelogonArg}（pid {proc.Id}）"
                : $"已登录前拉起（配置根 {dataRoot}）：{exe}（pid {proc.Id}）");
        }
        else
        {
            Note("登录前拉起失败（控制台会话/令牌未就绪），2 秒后重试");
        }
    }

    private static void StopCore()
    {
        if (_child == null)
            return;

        try
        {
            if (_child is { HasExited: false })
            {
                _child.Kill(entireProcessTree: true);
                Note("已停止 prelogon 实例（登录后由用户实例接手）");
            }
        }
        catch { /* ignore */ }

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
    /// 控制台会话里是否已有同一程序的其它实例（登录后的用户身份实例 / 历史 prelogon）。
    /// 只看同名 exe + 同一会话，并排除本服务自己拉起的那个 pid。
    /// </summary>
    private static bool IsForeignInstanceRunning(uint session, string exePath)
    {
        var name = Path.GetFileNameWithoutExtension(exePath);
        if (string.IsNullOrWhiteSpace(name))
            return false;

        var ownPid = 0;
        try { ownPid = _child is { HasExited: false } c ? c.Id : 0; } catch { /* ignore */ }

        try
        {
            foreach (var p in Process.GetProcessesByName(name))
            {
                try
                {
                    if (p.Id != ownPid && (uint)p.SessionId == session)
                        return true;
                }
                catch { /* ignore */ }
                finally { p.Dispose(); }
            }
        }
        catch { /* ignore */ }

        return false;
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
