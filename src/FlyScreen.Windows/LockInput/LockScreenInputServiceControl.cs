using System.Diagnostics;
using System.Security.Principal;
using System.ServiceProcess;
using FlyScreen.Services;
using Microsoft.Win32;

namespace FlyScreen.LockInput;

/// <summary>
/// 玄鸟·守护 Windows 服务控制：强制安装组件；能力开关不删服务；勾选路径走修复重装重启。
/// </summary>
public static class LockScreenInputServiceControl
{
    /// <summary>最近一次操作失败原因（供状态栏展示）。</summary>
    public static string LastError { get; private set; } = "";

    private static string ServiceRegistryPath
        => @"SYSTEM\CurrentControlSet\Services\" + LockScreenInputProtocol.ServiceName;

    private static string LegacyServiceRegistryPath
        => @"SYSTEM\CurrentControlSet\Services\" + LockScreenInputProtocol.LegacyServiceName;

    public static bool IsServiceInstalled()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(ServiceRegistryPath);
            return key != null;
        }
        catch
        {
            return false;
        }
    }

    public static bool IsServiceRunning()
    {
        if (!IsServiceInstalled())
            return false;
        try
        {
            using var sc = new ServiceController(LockScreenInputProtocol.ServiceName);
            return sc.Status is ServiceControllerStatus.Running or ServiceControllerStatus.StartPending;
        }
        catch
        {
            return false;
        }
    }

    public static bool IsProcessElevated()
    {
        try
        {
            using var id = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// 确保守护服务已安装并运行（安装器/启动时调用）。不因能力关闭而删除服务。
    /// </summary>
    public static bool EnsureInstalled()
    {
        LastError = "";
        try
        {
            if (!IsProcessElevated())
            {
                LastError = "需要管理员权限才能安装玄鸟·守护";
                return IsServiceRunning();
            }

            MigrateLegacyServiceIfNeeded();

            // 多文件守护升级时要覆盖被占用的宿主，先停服务再落地
            if (!IsDeployedExeCurrent() && IsServiceRunning())
                StopServiceOnly();

            var exe = EnsureDeployedExe();
            if (string.IsNullOrWhiteSpace(exe) || !File.Exists(exe))
            {
                LastError = "找不到守护组件（FlyScreen.Guard.bin）";
                return false;
            }

            // 组件已改落 ProgramData（服务要能读、用户态也要能写），旧安装仍指向 %APPDATA%：
            // 先记住旧路径，配置完成后再决定是否需要重启服务换 exe
            var previousBinPath = CurrentImagePath();

            if (!IsServiceInstalled())
            {
                if (!CreateService(exe))
                    return false;
            }
            else
            {
                // 校正 binPath / 显示名
                try
                {
                    var hasSpace = exe.IndexOfAny([' ', '\t']) >= 0;
                    var binInner = hasSpace ? $"\\\"{exe}\\\" --service" : $"{exe} --service";
                    RunSc($"config {LockScreenInputProtocol.ServiceName} binPath= \"{binInner}\"");
                }
                catch { /* ignore */ }

                ApplyServiceIdentity();
                ApplyFailureActions();
            }

            // 旧路径仍在跑：停掉，让后面的 StartService 用新路径起来（否则新代码要等下次重启才生效）
            if (!previousBinPath.Contains(exe.Trim('"'), StringComparison.OrdinalIgnoreCase))
                StopServiceOnly();

            if (!StartService())
            {
                if (string.IsNullOrWhiteSpace(LastError))
                    LastError = "服务已创建但启动失败";
                return false;
            }

            LastError = "";
            return true;
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            return false;
        }
    }

    /// <summary>
    /// 能力开关：开启则确保服务+写 capability=1；关闭则 capability=0（保留服务）。
    /// </summary>
    public static bool SetCapability(bool enabled)
    {
        LastError = "";
        try
        {
            GuardRuntimeState.SetLockInputCapability(enabled);
            if (!enabled)
            {
                LockScreenInputClient.Reset();
                LastError = "";
                return true;
            }

            if (!EnsureInstalled())
                return false;

            LastError = "";
            return IsServiceRunning();
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            return false;
        }
    }

    /// <summary>覆盖部署 exe 并重启服务（行为勾选「修复并重启」）。</summary>
    public static bool RepairAndRestart()
    {
        LastError = "";
        try
        {
            if (!IsProcessElevated())
            {
                LastError = "需要管理员权限才能修复玄鸟·守护";
                return false;
            }

            StopServiceOnly();
            var exe = EnsureDeployedExe(forceRewrite: true);
            if (string.IsNullOrWhiteSpace(exe) || !File.Exists(exe))
            {
                LastError = "找不到守护组件（FlyScreen.Guard.bin）";
                return false;
            }

            if (!IsServiceInstalled())
            {
                if (!CreateService(exe))
                    return false;
            }
            else
            {
                var hasSpace = exe.IndexOfAny([' ', '\t']) >= 0;
                var binInner = hasSpace ? $"\\\"{exe}\\\" --service" : $"{exe} --service";
                RunSc($"config {LockScreenInputProtocol.ServiceName} binPath= \"{binInner}\"");
                ApplyServiceIdentity();
                ApplyFailureActions();
            }

            if (!StartService())
                return false;

            LastError = "";
            return true;
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            return false;
        }
    }

    /// <summary>兼容旧调用：开启=Ensure+Capability；关闭=仅关能力（不删服务）。</summary>
    public static bool SetEnabled(bool enabled)
    {
        if (!enabled)
            return SetCapability(false);

        if (!SetCapability(true))
            return false;
        return RepairAndRestart() || IsServiceRunning();
    }

    /// <summary>卸载器用：停止并删除新旧服务名。</summary>
    public static void UninstallAllServices()
    {
        StopAndDeleteNamed(LockScreenInputProtocol.ServiceName);
        StopAndDeleteNamed(LockScreenInputProtocol.LegacyServiceName);
        LockScreenInputClient.Reset();
    }

    /// <summary>已部署守护 exe 路径。</summary>
    public static string DeployedExePath
        => GuardPayload.DeployedServiceExePath;

    /// <summary>
    /// 已部署组件是否就是当前程序要用的那份。用于「应用」时跳过重复重写 exe 与服务重启。
    /// 老版本没有标记文件时返回 false，只会多修复一次，之后即有标记。
    /// </summary>
    public static bool IsDeployedExeCurrent()
        => GuardPayload.IsDeployedCurrent();

    public static string? EnsureDeployedExe(bool forceRewrite = false)
        => GuardPayload.EnsureDeployed(forceRewrite);

    private static void MigrateLegacyServiceIfNeeded()
    {
        try
        {
            using var legacy = Registry.LocalMachine.OpenSubKey(LegacyServiceRegistryPath);
            if (legacy == null) return;
        }
        catch
        {
            return;
        }

        // 有旧服务：停删，改由新服务接管
        StopAndDeleteNamed(LockScreenInputProtocol.LegacyServiceName);
    }

    private static bool CreateService(string exePath)
    {
        var hasSpace = exePath.IndexOfAny([' ', '\t']) >= 0;
        var binInner = hasSpace ? $"\\\"{exePath}\\\" --service" : $"{exePath} --service";
        var args =
            $"create {LockScreenInputProtocol.ServiceName} " +
            $"binPath= \"{binInner}\" " +
            "start= auto obj= LocalSystem " +
            $"DisplayName= \"{LockScreenInputProtocol.ServiceDisplayName}\"";

        var (ok, output) = RunSc(args);
        if (!ok)
        {
            LastError = SummarizeScError(output, "创建服务失败");
            return false;
        }

        ApplyServiceIdentity();
        ApplyFailureActions();
        return true;
    }

    public static void ApplyServiceIdentity()
    {
        if (!IsServiceInstalled()) return;
        try
        {
            RunSc($"config {LockScreenInputProtocol.ServiceName} start= auto");
            RunSc(
                $"config {LockScreenInputProtocol.ServiceName} " +
                $"DisplayName= \"{LockScreenInputProtocol.ServiceDisplayName}\"");
            RunSc(
                $"description {LockScreenInputProtocol.ServiceName} " +
                $"\"{LockScreenInputProtocol.ServiceDescription}\"");
        }
        catch { /* ignore */ }
    }

    /// <summary>
    /// 失败恢复：服务崩溃后由 SCM 自动重启（5s/10s/30s，日重置计数）。
    /// 不配这个，守护崩一次就躺到下次开机——「重启后一定起得来」靠它兜底。
    /// </summary>
    public static void ApplyFailureActions()
    {
        if (!IsServiceInstalled()) return;
        try
        {
            var (ok, output) = RunSc(
                $"failure {LockScreenInputProtocol.ServiceName} reset= 86400 " +
                "actions= restart/5000/restart/10000/restart/30000");
            if (!ok)
                AppLog.Warn($"玄鸟·守护：设置失败恢复策略失败 → {output.Trim()}");
        }
        catch { /* ignore */ }
    }

    /// <summary>服务当前登记的 ImagePath（用于判断是否还在跑旧目录的组件）。</summary>
    private static string CurrentImagePath()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(ServiceRegistryPath);
            return (key?.GetValue("ImagePath") as string ?? "").Trim();
        }
        catch
        {
            return "";
        }
    }

    private static bool StartService()
    {
        if (!IsServiceInstalled())
        {
            LastError = "服务未安装";
            return false;
        }

        try
        {
            using var sc = new ServiceController(LockScreenInputProtocol.ServiceName);
            if (sc.Status is ServiceControllerStatus.Running or ServiceControllerStatus.StartPending)
                return true;
            sc.Start();
            sc.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(20));
            if (sc.Status == ServiceControllerStatus.Running)
                return true;
            LastError = $"服务状态异常：{sc.Status}";
            return false;
        }
        catch (Exception ex)
        {
            var (ok, output) = RunSc($"start {LockScreenInputProtocol.ServiceName}");
            if (ok && IsServiceRunning())
                return true;
            LastError = SummarizeScError(
                string.IsNullOrWhiteSpace(output) ? ex.Message : output,
                "启动服务失败");
            return false;
        }
    }

    private static void StopServiceOnly()
    {
        if (!IsServiceInstalled()) return;
        try
        {
            using var sc = new ServiceController(LockScreenInputProtocol.ServiceName);
            if (sc.Status is ServiceControllerStatus.Running or ServiceControllerStatus.StartPending)
            {
                try
                {
                    sc.Stop();
                    sc.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(12));
                }
                catch { /* ignore */ }
            }
        }
        catch { /* ignore */ }
    }

    private static void StopAndDeleteNamed(string serviceName)
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(
                @"SYSTEM\CurrentControlSet\Services\" + serviceName);
            if (key == null) return;
        }
        catch
        {
            return;
        }

        try
        {
            using var sc = new ServiceController(serviceName);
            if (sc.Status is ServiceControllerStatus.Running or ServiceControllerStatus.StartPending)
            {
                try
                {
                    sc.Stop();
                    sc.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(12));
                }
                catch { /* ignore */ }
            }
        }
        catch { /* ignore */ }

        RunSc($"delete {serviceName}");
        Thread.Sleep(400);
    }

    private static string SummarizeScError(string output, string fallback)
    {
        var text = (output ?? "").Replace("\r", " ").Replace("\n", " ").Trim();
        if (text.Contains("Access is denied", StringComparison.OrdinalIgnoreCase)
            || text.Contains("拒绝访问", StringComparison.Ordinal)
            || text.Contains("FAILED 5", StringComparison.OrdinalIgnoreCase))
            return "需要管理员权限才能安装玄鸟·守护";
        if (text.Contains("already exists", StringComparison.OrdinalIgnoreCase)
            || text.Contains("已存在", StringComparison.Ordinal))
            return "服务已存在但无法重建，请稍后重试";
        if (string.IsNullOrWhiteSpace(text))
            return fallback;
        if (text.Length > 160)
            text = text[..160] + "…";
        return text;
    }

    private static (bool Ok, string Output) RunSc(string args)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo
            {
                FileName = "sc.exe",
                Arguments = args,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            });
            if (p == null) return (false, "无法启动 sc.exe");
            var stdout = p.StandardOutput.ReadToEnd();
            var stderr = p.StandardError.ReadToEnd();
            p.WaitForExit(20000);
            return (p.ExitCode == 0, stdout + stderr);
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }
}
