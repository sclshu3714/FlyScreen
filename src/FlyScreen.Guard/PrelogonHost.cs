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
/// 三态仲裁：未登录 → 保证 prelogon 实例在跑；用户登录 → 交回用户身份实例（登录触发的计划任务）；
/// 注销/切换用户 → 重新拉起 prelogon。同一会话内只允许一份实例，避免抢监听端口。
/// </para>
/// </summary>
internal static class PrelogonHost
{
    public const string PrelogonArg = "--prelogon";

    /// <summary>登录后留给用户身份实例启动的静默窗口（秒）：期间不再抢拉起 prelogon。</summary>
    private const long LogonGraceMs = 30_000;

    private static readonly object Gate = new();
    private static Process? _child;
    private static long _suppressUntilTick;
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
    /// 用户登录：先让出监听端口（用户身份实例随后要抢同一个端口，不能并存），
    /// 再主动触发一次登录任务补上被错过的 LogonTrigger；
    /// 若用户实例始终没起来，宽限期过后 Tick 会重新接管，界面不会没人撑。
    /// </summary>
    public static void OnLogon()
    {
        lock (Gate)
        {
            StopCore();
            _suppressUntilTick = Environment.TickCount64 + LogonGraceMs;
            TriggerUserInstance();
        }
    }

    /// <summary>通知计划任务立刻跑一次登录后实例（服务以 SYSTEM 身份有权限触发）。</summary>
    private static void TriggerUserInstance()
    {
        try
        {
            if (AutoStartHelper.RunLogonTaskNow(out var detail))
                Note("已触发登录后实例（计划任务已启动）");
            else
                Note($"触发登录后实例未成功：{detail}");
        }
        catch (Exception ex)
        {
            Note($"触发登录后实例异常：{ex.Message}");
        }
    }

    /// <summary>注销/断开：解除静默，立刻回到 prelogon 托管。</summary>
    public static void OnLogoff()
    {
        lock (Gate)
        {
            _suppressUntilTick = 0;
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

        // 会话里已有「不是本服务拉起」的实例（登录后的用户身份实例、或上一次服务留下的 prelogon）：
        // 一律让位，绝不抢同一份监听端口。
        if (IsForeignInstanceRunning(session, exe))
        {
            StopCore();
            return;
        }

        if (Environment.TickCount64 < _suppressUntilTick)
            return; // 刚登录，给用户身份实例留出启动时间

        if (IsAlive(_child))
            return;

        StopCore();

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
