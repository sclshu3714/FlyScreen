using System.Diagnostics;
using System.IO;
using System.Security.Principal;
using System.Text;
using FlyScreen.LockInput;
using FlyScreen.Services;
using Microsoft.Win32;

namespace FlyScreen.Helpers;

/// <summary>
/// 开机自启（两段式）：
/// <list type="number">
/// <item>登录前：登记到 <see cref="GuardRuntimeState.SetPrelogonLaunch"/>（ProgramData），
/// 由「玄鸟·守护」服务（LocalSystem，随开机启动）把主程序以 <c>--prelogon</c> 拉进控制台会话，
/// 保证没人登录、刚重启时也已在线。</item>
/// <item>登录后：由登录触发的计划任务以「最高权限」拉起用户身份实例（<c>--autostart</c>），守护随即让位。
/// 这一步不能省：本程序清单是 requireAdministrator，服务的 CreateProcessAsUser 只能拿到普通令牌，
/// 直接拉会失败，必须经任务计划程序取到提权令牌。</item>
/// </list>
/// </summary>
public static class AutoStartHelper
{
    public const string AutostartArg = "--autostart";
    public const string PrelogonArg = "--prelogon";

    private const string TaskName = "FlyScreen Autostart";
    private const string LegacyRunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string LegacyValueName = "FlyScreen";

    private static bool _legacyMigrated;

    public static bool IsEnabled()
    {
        try
        {
            MigrateLegacyOnce();
            return GuardRuntimeState.TryReadPrelogonLaunch(out var enabled, out _) && enabled;
        }
        catch
        {
            return false;
        }
    }

    public static bool SetEnabled(bool enabled) => TrySetEnabled(enabled, out _);

    /// <summary>
    /// 启动期一致性检查（不抢占登记）：
    /// 登记只有一份（prelogon.launch + 计划任务），而 WPF / MAUI 两个桌面版本每次启动都会走到这里。
    /// 若启动期无条件按「当前进程 exe」重写，最后启动的那个版本就会把另一个版本的自启抢走
    /// （表现为「在 WPF 里开了开机自启，重启后起来的是 MAUI」）。
    /// 规则：已启用且登记的 exe 还在 → 一个字都不改；只有登记缺失、被关掉、或 exe 已不存在时才补登记为当前程序。
    /// 用户主动切换开关仍走 <see cref="TrySetEnabled"/>，那里才允许把登记改成当前程序。
    /// </summary>
    public static bool EnsureRegistered(bool enabled)
    {
        try
        {
            MigrateLegacyOnce();

            var registered = GuardRuntimeState.TryReadPrelogonLaunch(out var on, out var exe) && on;
            if (!enabled)
            {
                // 设置里已关：真正落盘关掉（含清残留任务），否则下次开机又被拉起
                return registered ? TrySetEnabled(false, out _) : true;
            }

            if (registered && !string.IsNullOrWhiteSpace(exe) && File.Exists(exe))
                return true;

            return TrySetEnabled(true, out _);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// 由「玄鸟·守护」在用户登录时立即触发一次登录任务。
    /// 计划任务的 LogonTrigger 只在「任务已存在」之后的登录才会触发；服务先于任务创建、
    /// 或用户先登录后建任务时，就会漏掉本次登录（表现为界面一直是 SYSTEM 的登录前实例）。
    /// </summary>
    public static bool RunLogonTaskNow(out string detail)
    {
        detail = "";
        try
        {
            if (!TaskExists())
            {
                detail = "登录任务不存在";
                return false;
            }

            var (ok, output) = RunSchTasks($"/Run /TN \"{TaskName}\"");
            detail = Describe(ok, output);
            return ok;
        }
        catch (Exception ex)
        {
            detail = ex.Message;
            return false;
        }
    }

    /// <summary>设置开机自启；失败时通过 <paramref name="error"/> 返回真实原因，供界面与日志定位。</summary>
    public static bool TrySetEnabled(bool enabled, out string error)
    {
        error = "";

        // 登录前实例（SYSTEM）同样接受开关改动：--data-root 已把它指向用户自己的配置，
        // 界面上点开关的人就是用户本人。这里若"静默返回成功"，会变成点了没反应却报失败。
        // 权限上不成问题：SYSTEM 对 ProgramData\FlyScreen\guard 有完全控制。
        try
        {
            // 旧版 HKCU Run 项一律清掉：既无效，也会让用户误以为已自启
            RemoveLegacyRunKey();
            _legacyMigrated = true;

            if (!enabled)
            {
                GuardRuntimeState.SetPrelogonLaunch(false, null);
                DisableAndDeleteTask(out _);
                AppLog.Info("开机自启：已关闭（登录前托管 + 登录后启动项）");
                return true;
            }

            var exe = ResolveExecutablePath();
            if (string.IsNullOrWhiteSpace(exe) || !File.Exists(exe))
            {
                error = $"找不到当前程序文件（{exe}）";
                AppLog.Warn($"开机自启：{error}");
                return false;
            }

            // ① 登录前：交给守护服务（服务以 SYSTEM 读取同一份 ProgramData 状态）
            GuardRuntimeState.SetPrelogonLaunch(true, exe);
            AppLog.Info($"开机自启：登录前托管已登记 → {exe} {PrelogonArg}");

            // ② 登录后：用户身份实例。已指向当前 exe 且启用时跳过删建，避免反复 schtasks 卡 UI/钩子
            if (TaskRunsExecutable(exe) && !IsTaskDisabled())
                return true;

            if (CreateElevatedLogonTask(exe, out var createError))
            {
                AppLog.Info($"开机自启：登录后启动项已就绪「{TaskName}」→ {exe} {AutostartArg}");
                return true;
            }

            // 启动项失败不推翻登录前托管：守护在没有用户实例时会继续托管，这里只记录真实原因
            AppLog.Warn($"开机自启：登录后启动项创建失败（{createError}），暂由守护持续托管");
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            AppLog.Error(ex, "开机自启设置异常");
            return false;
        }
    }

    /// <summary>是否由自启/登录前托管发起的静默启动（两者的界面行为一致：隐藏到托盘）。</summary>
    public static bool IsAutostartLaunch(IEnumerable<string>? args)
        => args != null && args.Any(a =>
            string.Equals(a, AutostartArg, StringComparison.OrdinalIgnoreCase)
            || string.Equals(a, PrelogonArg, StringComparison.OrdinalIgnoreCase));

    /// <summary>是否为守护服务在登录前拉起（用于日志/状态文案）。</summary>
    public static bool IsPrelogonLaunch(IEnumerable<string>? args)
        => args != null && args.Any(a =>
            string.Equals(a, PrelogonArg, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// 老版本只写计划任务、没有 ProgramData 登记：首次读取时把「任务存在」迁成登录前托管，
    /// 否则升级后用户会被静默关掉自启。
    /// </summary>
    private static void MigrateLegacyOnce()
    {
        if (_legacyMigrated)
            return;

        _legacyMigrated = true;

        try
        {
            if (File.Exists(Path.Combine(GuardRuntimeState.GuardDirectory, "prelogon.launch")))
                return;

            var legacy = !string.IsNullOrWhiteSpace(ReadLegacyRunKey()) || TaskExists();
            if (!legacy)
                return;

            var exe = ResolveExecutablePath();
            if (string.IsNullOrWhiteSpace(exe))
                return;

            GuardRuntimeState.SetPrelogonLaunch(true, exe);
            RemoveLegacyRunKey();
            AppLog.Info($"开机自启：已从旧版启动项迁移为守护托管 → {exe}");
        }
        catch
        {
            // ignore
        }
    }

    /// <summary>
    /// 建登录触发任务（登录后的用户身份实例）：先按 XML（可控延迟/最高权限）创建；
    /// XML 被拒（编码、策略、项模板差异）时退回纯命令行形式，两者都是 schtasks，不引入额外依赖。
    /// </summary>
    private static bool CreateElevatedLogonTask(string exePath, out string error)
    {
        error = "";
        var workDir = Path.GetDirectoryName(exePath) ?? "";
        var xml = BuildTaskXml(exePath, workDir);
        var xmlPath = Path.Combine(Path.GetTempPath(), $"FlyScreen-autostart-{Guid.NewGuid():N}.xml");

        try
        {
            // schtasks /Create /XML 需要 Unicode (UTF-16 LE)
            File.WriteAllText(xmlPath, xml, Encoding.Unicode);

            // 先删旧任务再创建，保证路径更新（发布新目录后重开自启）
            DisableAndDeleteTask(out _);

            var (ok, output) = RunSchTasks($"/Create /TN \"{TaskName}\" /XML \"{xmlPath}\" /F");
            if (ok && TaskRunsExecutable(exePath))
                return true;

            var xmlError = Describe(ok, output);
            AppLog.Warn($"开机自启：/XML 方式失败（{xmlError}），改用命令行方式重试");

            var (ok2, output2) = RunSchTasks(
                $"/Create /TN \"{TaskName}\" /TR \"\\\"{exePath}\\\" {AutostartArg}\" "
                + "/SC ONLOGON /RL HIGHEST /DELAY 0000:03 /F");
            if (ok2 && TaskRunsExecutable(exePath))
                return true;

            error = $"{xmlError}；命令行方式：{Describe(ok2, output2)}";
            return false;
        }
        finally
        {
            try { File.Delete(xmlPath); } catch { /* ignore */ }
        }
    }

    private static string Describe(bool ok, string output)
    {
        var text = (output ?? "").Trim().Replace("\r", " ").Replace("\n", " ");
        if (text.Length > 300) text = text[..300];
        if (text.Length == 0) text = ok ? "无输出" : "无输出（可能是权限不足）";
        return text;
    }

    private static string BuildTaskXml(string exePath, string workDir)
    {
        static string Esc(string s) =>
            s.Replace("&", "&amp;", StringComparison.Ordinal)
             .Replace("<", "&lt;", StringComparison.Ordinal)
             .Replace(">", "&gt;", StringComparison.Ordinal)
             .Replace("\"", "&quot;", StringComparison.Ordinal);

        // 显式绑定当前登录用户：不带 UserId 的任务在某些账户/策略下会被登记成别的运行身份，
        // 登录触发看似存在却永不触发（表现为「设置了开机启动但没生效」）。
        var userId = Esc(CurrentUserName());
        var hasUser = userId.Length > 0;

        // 延迟 3 秒：等桌面/shell 就绪即可；登录前那段时间已由守护托管，无需再等 15 秒
        return $"""
            <?xml version="1.0" encoding="UTF-16"?>
            <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
              <RegistrationInfo>
                <Description>玄鸟登录后启动并连接（登录前由玄鸟·守护托管）</Description>
              </RegistrationInfo>
              <Triggers>
                <LogonTrigger>
                  <Enabled>true</Enabled>
                  {(hasUser ? $"<UserId>{userId}</UserId>" : "")}
                  <Delay>PT3S</Delay>
                </LogonTrigger>
              </Triggers>
              <Principals>
                <Principal id="Author">
                  {(hasUser ? $"<UserId>{userId}</UserId>" : "")}
                  <LogonType>InteractiveToken</LogonType>
                  <RunLevel>HighestAvailable</RunLevel>
                </Principal>
              </Principals>
              <Settings>
                <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
                <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
                <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
                <AllowHardTerminate>true</AllowHardTerminate>
                <StartWhenAvailable>true</StartWhenAvailable>
                <AllowStartOnDemand>true</AllowStartOnDemand>
                <Enabled>true</Enabled>
                <Hidden>false</Hidden>
                <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
                <Priority>7</Priority>
              </Settings>
              <Actions Context="Author">
                <Exec>
                  <Command>{Esc(exePath)}</Command>
                  <Arguments>{AutostartArg}</Arguments>
                  <WorkingDirectory>{Esc(workDir)}</WorkingDirectory>
                </Exec>
              </Actions>
            </Task>
            """;
    }

    private static string CurrentUserName()
    {
        try
        {
            return (WindowsIdentity.GetCurrent().Name ?? "").Trim();
        }
        catch
        {
            return "";
        }
    }

    private static bool TaskExists()
    {
        var (ok, _) = RunSchTasks($"/Query /TN \"{TaskName}\"");
        return ok;
    }

    /// <summary>关闭自启：先禁用再删除，降低「删不掉但仍会跑」的概率。</summary>
    private static bool DisableAndDeleteTask(out string error)
    {
        error = "";
        if (!TaskExists())
            return true;

        // 禁用：即便删除因权限失败，登录后也不会再拉起
        RunSchTasks($"/Change /TN \"{TaskName}\" /DISABLE");

        var (ok, output) = RunSchTasks($"/Delete /TN \"{TaskName}\" /F");
        if (ok || IsTaskMissingOutput(output))
        {
            var gone = !TaskExists() || IsTaskDisabled();
            if (gone) return true;
            error = $"删除后任务仍存在：{Describe(ok, output)}";
            return false;
        }

        // 删除失败但已禁用 → 仍视为关闭成功
        if (IsTaskDisabled())
            return true;

        error = Describe(ok, output);
        AppLog.Warn($"开机自启：删除计划任务失败 → {error}");
        return !TaskExists();
    }

    private static bool IsTaskDisabled()
    {
        if (!TryReadTaskListVerbose(out var output))
            return false;

        // 只看「计划任务状态」行；勿匹配其它字段里的 Disabled（如 Delete Task If Not Rescheduled）
        foreach (var line in output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var t = line.Trim();
            var isStateLine =
                t.StartsWith("Scheduled Task State", StringComparison.OrdinalIgnoreCase)
                || t.StartsWith("计划任务状态", StringComparison.Ordinal)
                || t.StartsWith("工作狀態", StringComparison.Ordinal) // 部分繁中
                || t.StartsWith("工作状态", StringComparison.Ordinal);
            if (!isStateLine) continue;

            var idx = t.IndexOf(':');
            var value = idx >= 0 ? t[(idx + 1)..].Trim() : t;
            return value.Contains("Disabled", StringComparison.OrdinalIgnoreCase)
                   || value.Contains("已禁用", StringComparison.Ordinal)
                   || value.Equals("停用", StringComparison.Ordinal);
        }

        return false;
    }

    /// <summary>计划任务「要运行的任务」是否已是当前 exe（含 --autostart）。</summary>
    private static bool TaskRunsExecutable(string exePath)
    {
        if (!TryReadTaskListVerbose(out var output))
            return false;

        var full = Path.GetFullPath(exePath).Trim().Trim('"');
        foreach (var line in output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var t = line.Trim();
            var isRunLine =
                t.StartsWith("Task To Run", StringComparison.OrdinalIgnoreCase)
                || t.StartsWith("要运行的任务", StringComparison.Ordinal)
                || t.StartsWith("要執行的工作", StringComparison.Ordinal);
            if (!isRunLine) continue;

            var idx = t.IndexOf(':');
            var value = idx >= 0 ? t[(idx + 1)..].Trim() : t;
            if (value.Contains(full, StringComparison.OrdinalIgnoreCase))
                return true;

            // 兼容短路径 / 大小写
            try
            {
                var cmd = value.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries)[0].Trim('"');
                if (File.Exists(cmd)
                    && string.Equals(Path.GetFullPath(cmd), full, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            catch
            {
                // ignore
            }
        }

        return false;
    }

    private static bool TryReadTaskListVerbose(out string output)
    {
        var (ok, text) = RunSchTasks($"/Query /TN \"{TaskName}\" /FO LIST /V");
        output = text;
        return ok && !string.IsNullOrWhiteSpace(text);
    }

    private static bool IsTaskMissingOutput(string output)
        => output.Contains("cannot find", StringComparison.OrdinalIgnoreCase)
           || output.Contains("找不到", StringComparison.Ordinal)
           || output.Contains("ERROR: The system cannot find", StringComparison.OrdinalIgnoreCase)
           || output.Contains("系统找不到指定的文件", StringComparison.Ordinal);

    private static string ReadLegacyRunKey()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(LegacyRunKeyPath, writable: false);
            return key?.GetValue(LegacyValueName) as string ?? "";
        }
        catch
        {
            return "";
        }
    }

    private static void RemoveLegacyRunKey()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(LegacyRunKeyPath, writable: true);
            key?.DeleteValue(LegacyValueName, throwOnMissingValue: false);
        }
        catch
        {
            // ignore
        }
    }

    private static (bool ok, string output) RunSchTasks(string arguments)
    {
        try
        {
            using var p = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = "schtasks.exe",
                    Arguments = arguments,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true,
                    StandardOutputEncoding = Encoding.Default,
                    StandardErrorEncoding = Encoding.Default
                }
            };
            p.Start();
            var stdout = p.StandardOutput.ReadToEnd();
            var stderr = p.StandardError.ReadToEnd();
            if (!p.WaitForExit(15000))
            {
                try { p.Kill(entireProcessTree: true); } catch { /* ignore */ }
                return (false, "timeout");
            }

            var output = (stdout + Environment.NewLine + stderr).Trim();
            return (p.ExitCode == 0, output);
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }

    private static string? ResolveExecutablePath()
    {
        var path = Environment.ProcessPath;
        if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
            return Path.GetFullPath(path);

        try
        {
            var mod = Process.GetCurrentProcess().MainModule?.FileName;
            if (!string.IsNullOrWhiteSpace(mod) && File.Exists(mod))
                return Path.GetFullPath(mod);
        }
        catch
        {
            // ignore
        }

        return null;
    }
}
