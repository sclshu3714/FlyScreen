using System.Diagnostics;
using System.IO;
using System.Text;
using FlyScreen.LockInput;
using FlyScreen.Services;
using Microsoft.Win32;

namespace FlyScreen.Helpers;

/// <summary>
/// 开机自启分两段，职责不混：
/// 1. 登录前：守护拉起会话宿主（<c>--prelogon</c>），保证重启/唤醒后、登录前就能连上并投影登录界面；
/// 2. 登录后：让出会话宿主，改由当前用户身份启动主程序自身（<c>--autostart</c>），托盘和穿边走正常路径。
/// 守护本身仍只做服务：锁屏协助、登录前拉起会话宿主、异常拉起。
/// </summary>
public static class AutoStartHelper
{
    public const string AutostartArg = "--autostart";
    public const string PrelogonArg = "--prelogon";

    private const string TaskName = "FlyScreen Autostart";
    private const string LegacyRunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string LegacyValueName = "FlyScreen";

    private static bool _legacyMigrated;

    /// <summary>最近一次 TrySetEnabled 失败原因；成功时为空。</summary>
    public static string LastError { get; private set; } = "";

    public static void ClearLastError() => LastError = "";

    public static bool IsEnabled()
    {
        try
        {
            MigrateLegacyOnce();
            var taskOn = TaskExists() && !IsTaskDisabled();
            var prelogonOn = GuardRuntimeState.TryReadPrelogonLaunch(out var enabled, out _) && enabled;
            return taskOn || prelogonOn;
        }
        catch
        {
            return false;
        }
    }

    public static bool SetEnabled(bool enabled) => TrySetEnabled(enabled, out _);

    /// <summary>对齐登录前托管与登录后任务。守护启动时也可调用。</summary>
    public static void MigrateToLogonTask() => MigrateLegacyOnce();

    /// <summary>
    /// 启动期一致性检查（不抢占登记）：
    /// 计划任务只有一份，而 WPF / MAUI 两个桌面版本每次启动都会走到这里。
    /// 若启动期无条件按「当前进程 exe」重写，最后启动的那个版本就会把另一个版本的自启抢走。
    /// 规则：任务已在且目标 exe 还在 → 不改指向；只有任务缺失时才补登记为当前程序。
    /// 用户主动切换开关仍走 <see cref="TrySetEnabled"/>，那里才允许把登记改成当前程序。
    /// </summary>
    public static bool EnsureRegistered(bool enabled)
    {
        try
        {
            MigrateLegacyOnce();

            if (!enabled)
            {
                // 已经关掉就不要每次启动都再跑一遍删除，避免日志里反复出现「已关闭」
                if (!IsEnabled())
                    return true;
                return TrySetEnabled(false, out _);
            }

            var taskOn = TaskExists() && !IsTaskDisabled();
            var prelogonOn = GuardRuntimeState.TryReadPrelogonLaunch(out var on, out var exe) && on
                             && !string.IsNullOrWhiteSpace(exe) && File.Exists(exe);
            if (taskOn && prelogonOn)
            {
                // 安装版启动时，若登录前登记仍指向源码 Debug 等目录，重启后会拉起旧程序，投影没有画面。
                // 已登记的另一份安装目录主程序不抢（WPF / MAUI 各装各的）。
                if (ShouldRetargetRegisteredExe(exe, ResolveExecutablePath()))
                    return TrySetEnabled(true, out _);
                return true;
            }

            return TrySetEnabled(true, out _);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>设置开机自启；失败时通过 <paramref name="error"/> 返回真实原因，供界面与日志定位。</summary>
    public static bool TrySetEnabled(bool enabled, out string error)
    {
        error = "";
        LastError = "";

        try
        {
            // 旧版 HKCU Run 项一律清掉：提权程序用普通 Run 项会被 UAC 丢掉
            RemoveLegacyRunKey();
            _legacyMigrated = true;

            if (!enabled)
            {
                var preOk = GuardRuntimeState.SetPrelogonLaunch(false, null);
                var taskOk = DisableAndDeleteTask(out var taskError);
                var preStillOn = GuardRuntimeState.TryReadPrelogonLaunch(out var preOn, out _) && preOn;
                var taskStillOn = TaskExists() && !IsTaskDisabled();
                if (!preOk || preStillOn || !taskOk || taskStillOn)
                {
                    error = !preOk || preStillOn
                        ? "登录前启动登记未能清除"
                        : (string.IsNullOrWhiteSpace(taskError) ? "登录计划任务仍在启用" : taskError);
                    LastError = error;
                    AppLog.Warn($"开机自启：关闭失败 → {error}");
                    return false;
                }

                AppLog.Info("开机自启：已关闭");
                return true;
            }

            var exe = ResolveExecutablePath();
            if (string.IsNullOrWhiteSpace(exe) || !File.Exists(exe))
            {
                error = $"找不到当前程序文件（{exe}）";
                LastError = error;
                AppLog.Warn($"开机自启：{error}");
                return false;
            }

            // 登录前必须在线：远程重启/唤醒后要能投影登录界面
            if (!GuardRuntimeState.SetPrelogonLaunch(true, exe))
            {
                error = "无法写入登录前启动登记";
                LastError = error;
                AppLog.Warn($"开机自启：{error}");
                return false;
            }

            AppLog.Info($"开机自启：已登记登录前会话宿主 → {exe} {PrelogonArg}");

            if (!TryCreateLogonTask(exe, out error))
            {
                // 登录后必须走计划任务；只写登录前登记不算开启成功
                LastError = error;
                AppLog.Warn($"开机自启：创建登录计划任务失败（{error}），登录后无法独立启动主程序");
                return false;
            }

            AppLog.Info($"开机自启：已登记登录后启动主程序 → {exe} {AutostartArg}");
            if (!IsEnabled())
            {
                error = "登记后回读仍为关闭";
                LastError = error;
                AppLog.Warn($"开机自启：{error}");
                return false;
            }

            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            LastError = error;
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
    /// 对齐两段登记：登录前要有守护会话宿主，登录后要有用户身份主程序。
    /// 缺哪段补哪段。安装版发现登记仍指向安装目录外的旧 exe 时，改到当前安装程序。
    /// </summary>
    private static void MigrateLegacyOnce()
    {
        if (_legacyMigrated)
            return;

        _legacyMigrated = true;

        try
        {
            var legacyRun = ReadLegacyRunKey();
            RemoveLegacyRunKey();

            var prelogonOn = GuardRuntimeState.TryReadPrelogonLaunch(out var on, out var registeredExe) && on;
            var taskOn = TaskExists() && !IsTaskDisabled();
            if (!prelogonOn && !taskOn && string.IsNullOrWhiteSpace(legacyRun))
                return;

            var current = ResolveExecutablePath();
            var exe = !string.IsNullOrWhiteSpace(registeredExe) && File.Exists(registeredExe)
                ? registeredExe
                : current;
            if (ShouldRetargetRegisteredExe(exe, current))
                exe = current;
            if (string.IsNullOrWhiteSpace(exe) || !File.Exists(exe))
                return;
            if (!string.Equals(exe, registeredExe, StringComparison.OrdinalIgnoreCase))
            {
                GuardRuntimeState.SetPrelogonLaunch(true, exe);
                TryCreateLogonTask(exe, out _);
            }

            if (!prelogonOn)
                GuardRuntimeState.SetPrelogonLaunch(true, exe);
            if (!taskOn)
                TryCreateLogonTask(exe, out _);

            AppLog.Info($"开机自启：已对齐登录前会话宿主 + 登录后主程序 → {exe}");
        }
        catch
        {
            // ignore
        }
    }

    /// <summary>
    /// 登录计划任务未能按时启动时的补救：仍由任务计划服务拉起主程序，保持独立启动。
    /// 正常路径应等待系统在用户登录时自行触发该任务，守护不得抢先拉起。
    /// </summary>
    public static bool TryRunLogonTask(out string error)
    {
        error = "";
        try
        {
            if (!TaskExists() || IsTaskDisabled())
            {
                error = "登录计划任务不存在或已禁用";
                return false;
            }

            var (ok, output) = RunSchTasks($"/Run /TN \"{TaskName}\"");
            if (ok)
                return true;

            error = Describe(ok, output);
            return false;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    /// <summary>登录后以当前用户身份启动主程序（最高权限，避免 UAC 把普通启动项拦掉）。</summary>
    private static bool TryCreateLogonTask(string exe, out string error)
    {
        error = "";
        var tr = $"\\\"{exe}\\\" {AutostartArg}";
        var (ok, output) = RunSchTasks(
            $"/Create /TN \"{TaskName}\" /TR \"{tr}\" /SC ONLOGON /DELAY 0000:05 /RL HIGHEST /F");
        if (ok)
            return true;

        error = Describe(ok, output);
        return false;
    }

    private static string Describe(bool ok, string output)
    {
        var text = (output ?? "").Trim().Replace("\r", " ").Replace("\n", " ");
        if (text.Length > 300) text = text[..300];
        if (text.Length == 0) text = ok ? "无输出" : "无输出（可能是权限不足）";
        return text;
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
        // XML 不依赖系统语言：缺省 Enabled 视为启用；显式 false 才算禁用
        var (xmlOk, xml) = RunSchTasks($"/Query /TN \"{TaskName}\" /XML");
        if (xmlOk && !string.IsNullOrWhiteSpace(xml))
        {
            if (xml.Contains("<Enabled>false</Enabled>", StringComparison.OrdinalIgnoreCase))
                return true;
            if (xml.Contains("<Enabled>true</Enabled>", StringComparison.OrdinalIgnoreCase)
                || xml.Contains("<Settings>", StringComparison.OrdinalIgnoreCase))
                return false;
        }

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
            if (idx < 0) idx = t.IndexOf('：');
            var value = idx >= 0 ? t[(idx + 1)..].Trim() : t;
            return value.Contains("Disabled", StringComparison.OrdinalIgnoreCase)
                   || value.Contains("已禁用", StringComparison.Ordinal)
                   || value.Equals("停用", StringComparison.Ordinal);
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
                    StandardOutputEncoding = SchtasksEncoding,
                    StandardErrorEncoding = SchtasksEncoding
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

    /// <summary>
    /// 当前进程来自安装目录，而已登记 exe 在安装目录之外（例如 bin\Debug）时，应改登记到当前安装版。
    /// 两边都在安装目录时不改，避免 WPF 与 MAUI 互相抢自启。
    /// </summary>
    internal static bool ShouldRetargetRegisteredExe(string? registeredExe, string? currentExe)
    {
        if (string.IsNullOrWhiteSpace(currentExe) || !File.Exists(currentExe))
            return false;
        if (string.IsNullOrWhiteSpace(registeredExe) || !File.Exists(registeredExe))
            return true;
        if (PathsEqual(registeredExe, currentExe))
            return false;
        return IsInstalledAppPath(currentExe) && !IsInstalledAppPath(registeredExe);
    }

    private static bool IsInstalledAppPath(string path)
    {
        try
        {
            var full = Path.GetFullPath(path);
            return full.Contains(@"\XuanNiao\", StringComparison.OrdinalIgnoreCase)
                   || full.Contains(@"\Program Files\FlyScreen\", StringComparison.OrdinalIgnoreCase)
                   || full.Contains(@"\Program Files (x86)\FlyScreen\", StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    private static bool PathsEqual(string a, string b)
    {
        try
        {
            return string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>
    /// schtasks 走控制台代码页。NET 的 Encoding.Default 是 UTF-8，中文系统下列表会乱码，
    /// 「计划任务状态」解析失败就会把已禁用任务仍判成开启。
    /// </summary>
    private static Encoding SchtasksEncoding
    {
        get
        {
            try
            {
                Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
                var oem = System.Globalization.CultureInfo.CurrentCulture.TextInfo.OEMCodePage;
                if (oem > 0)
                    return Encoding.GetEncoding(oem);
            }
            catch
            {
                // 无代码页包时退回系统 ANSI
            }

            try
            {
                var ansi = System.Globalization.CultureInfo.CurrentCulture.TextInfo.ANSICodePage;
                if (ansi > 0 && ansi != 65001)
                    return Encoding.GetEncoding(ansi);
            }
            catch
            {
                // ignore
            }

            return Encoding.Default;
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
