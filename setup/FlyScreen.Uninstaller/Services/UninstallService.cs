using System.Diagnostics;
using System.IO;
using System.Threading;
using FlyScreen.ToolSdk;
using Microsoft.Win32;

namespace FlyScreen.Uninstaller.Services;

public sealed class UninstallService
{
    public async Task UninstallAsync(
        UninstallContext ctx,
        UninstallMode mode,
        ToolUninstallBatchFile? toolBatch,
        bool keepUserData,
        IProgress<ProgressReport>? progress = null,
        CancellationToken ct = default)
    {
        Report(progress, 0, "正在检查运行中的程序…");
        await StopAppAsync(ctx, progress, ct).ConfigureAwait(false);
        Report(progress, 12, "已结束相关进程");

        if (toolBatch is { Tools.Count: > 0 })
        {
            await ToolUninstallRunner.RunBatchAsync(
                ctx.InstallDir, ctx.ExeName, toolBatch, progress, ct).ConfigureAwait(false);
        }

        if (mode == UninstallMode.ToolsOnly)
        {
            Report(progress, 100, "插件卸载完成（主程序已保留）");
            return;
        }

        Report(progress, 40, "检查玄鸟·守护服务…");
        TryRemoveGuardServices(progress);
        Report(progress, 42, "玄鸟·守护服务已处理");

        Report(progress, 44, "移除快捷方式…");
        RemoveShortcuts(ctx.ProductName);
        Report(progress, 48, "快捷方式已移除");

        await Task.Run(() => DeleteProgramFiles(ctx.InstallDir, progress, 48, 85, ct), ct)
            .ConfigureAwait(false);

        if (!keepUserData)
        {
            Report(progress, 88, "删除个人配置…");
            await Task.Run(() => DeleteUserData(), ct).ConfigureAwait(false);
            Report(progress, 94, "个人配置已删除");
        }
        else
        {
            Report(progress, 92, "已保留个人配置");
        }

        Report(progress, 96, "清理注册表…");
        try
        {
            Registry.CurrentUser.DeleteSubKeyTree(UninstallContext.UninstallKeyPath, throwOnMissingSubKey: false);
        }
        catch { /* ignore */ }

        // 安装目录里可能仍留着正在运行的 Uninstall.exe：退出后再删干净
        ScheduleDeleteDirectory(ctx.InstallDir);

        Report(progress, 100, "卸载完成");
    }

    /// <summary>延迟删除目录（供卸载收尾；当前进程若在目录内也可在退出后清掉）。</summary>
    public static void ScheduleDeleteDirectory(string dir)
    {
        if (string.IsNullOrWhiteSpace(dir)) return;
        try
        {
            var full = Path.GetFullPath(dir).TrimEnd('\\', '/');
            if (!Directory.Exists(full)) return;
            var cmd = $"ping 127.0.0.1 -n 3 >nul & rmdir /s /q \"{full}\"";
            Process.Start(new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = "/C " + cmd,
                CreateNoWindow = true,
                UseShellExecute = false,
                WindowStyle = ProcessWindowStyle.Hidden
            });
        }
        catch { /* ignore */ }
    }

    private static void Report(IProgress<ProgressReport>? progress, double percent, string message)
        => progress?.Report(ProgressReport.Create(percent, message));

    /// <summary>
    /// 若当前进程在安装目录内，复制到临时目录再启动，以便删除自身。
    /// 返回 true 表示已转交临时进程并应立即退出。
    /// </summary>
    public static bool TryRelaunchFromTemp(string[] args, string installDir)
    {
        var self = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(self) || !File.Exists(self))
            return false;

        var fullInstall = Path.GetFullPath(installDir).TrimEnd('\\', '/');
        var selfDir = Path.GetFullPath(Path.GetDirectoryName(self)!);
        if (!selfDir.StartsWith(fullInstall, StringComparison.OrdinalIgnoreCase))
            return false;

        if (args.Any(a => a is "--from-temp" or "/from-temp"))
            return false;

        var tempExe = Path.Combine(Path.GetTempPath(), "FlyScreen-Uninstall-" + Guid.NewGuid().ToString("N")[..8] + ".exe");
        File.Copy(self, tempExe, overwrite: true);

        var argList = new List<string>
        {
            "--from-temp",
            "--install-dir",
            $"\"{fullInstall}\""
        };
        foreach (var a in args)
        {
            if (a is "--from-temp" or "/from-temp") continue;
            if (a is "--install-dir" or "/install-dir") continue;
            argList.Add(a);
        }

        Process.Start(new ProcessStartInfo
        {
            FileName = tempExe,
            Arguments = string.Join(' ', argList),
            UseShellExecute = false
        });
        return true;
    }

    public static void ScheduleSelfDelete(string? exePath = null)
    {
        exePath ??= Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath)) return;

        var cmd = $"ping 127.0.0.1 -n 2 >nul & del /f /q \"{exePath}\"";
        Process.Start(new ProcessStartInfo
        {
            FileName = "cmd.exe",
            Arguments = "/C " + cmd,
            CreateNoWindow = true,
            UseShellExecute = false,
            WindowStyle = ProcessWindowStyle.Hidden
        });
    }

    private static async Task StopAppAsync(UninstallContext ctx, IProgress<ProgressReport>? progress, CancellationToken ct)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "FlyScreen",
            "FlyScreen.App.Maui",
            "FlyScreen.Guard",
            "FlyScreen.Guard.Agent",
            "FlyScreen.Guard.Topology",
            "FlyScreen.TopologyGuard",
            "FlyScreen.LockInputHelper",
            Path.GetFileNameWithoutExtension(ctx.ExeName)
        };
        names.RemoveWhere(string.IsNullOrWhiteSpace);
        var selfId = Environment.ProcessId;
        var procs = new List<Process>();

        foreach (var name in names)
        {
            Process[] list;
            try { list = Process.GetProcessesByName(name); }
            catch { continue; }
            foreach (var p in list)
            {
                try
                {
                    if (p.Id == selfId || p.HasExited) { p.Dispose(); continue; }
                    if (p.ProcessName.Equals("Uninstall", StringComparison.OrdinalIgnoreCase)
                        || p.ProcessName.StartsWith("FlyScreen-Uninstall", StringComparison.OrdinalIgnoreCase))
                    {
                        p.Dispose();
                        continue;
                    }
                    procs.Add(p);
                }
                catch { try { p.Dispose(); } catch { /* ignore */ } }
            }
        }

        // 卸载前禁止守护拉起主程序（状态在 ProgramData，与 SYSTEM 服务同一份）
        try
        {
            var guardDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                "FlyScreen", "guard");
            Directory.CreateDirectory(guardDir);
            File.WriteAllText(Path.Combine(guardDir, "appwatch.disarm"), DateTime.UtcNow.ToString("O"));
            var arm = Path.Combine(guardDir, "appwatch.arm");
            if (File.Exists(arm)) File.Delete(arm);
            using var ev = new EventWaitHandle(true, EventResetMode.ManualReset,
                @"Local\FlyScreen.Guard.DisarmRelaunch");
            ev.Set();
        }
        catch { /* ignore */ }

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "sc.exe",
                Arguments = "stop FlyScreenGuard",
                UseShellExecute = false,
                CreateNoWindow = true
            })?.WaitForExit(8000);
        }
        catch { /* ignore */ }

        if (procs.Count == 0) return;
        Report(progress, 4, "正在退出运行中的程序…");

        foreach (var p in procs)
        {
            try { if (!p.HasExited) p.CloseMainWindow(); } catch { /* ignore */ }
        }

        var deadline = DateTime.UtcNow.AddSeconds(8);
        while (DateTime.UtcNow < deadline)
        {
            ct.ThrowIfCancellationRequested();
            if (procs.All(p => { try { return p.HasExited; } catch { return true; } }))
                break;
            await Task.Delay(200, ct).ConfigureAwait(false);
        }

        foreach (var p in procs)
        {
            try
            {
                if (!p.HasExited)
                {
                    Report(progress, 8, $"强制结束 {p.ProcessName}…");
                    p.Kill(entireProcessTree: true);
                    await p.WaitForExitAsync(ct).ConfigureAwait(false);
                }
            }
            catch { /* ignore */ }
            finally { p.Dispose(); }
        }
    }

    private static void DeleteProgramFiles(
        string installDir,
        IProgress<ProgressReport>? progress,
        double fromPercent,
        double toPercent,
        CancellationToken ct)
    {
        if (!Directory.Exists(installDir))
        {
            Report(progress, toPercent, "安装目录不存在");
            return;
        }

        var self = Path.GetFullPath(Environment.ProcessPath ?? "");
        var files = Directory.EnumerateFiles(installDir, "*", SearchOption.AllDirectories).ToList();
        var total = Math.Max(1, files.Count);
        var lastPct = fromPercent - 1;
        var deleted = 0;

        foreach (var file in files)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var full = Path.GetFullPath(file);
                if (full.Equals(self, StringComparison.OrdinalIgnoreCase))
                    continue;
                File.SetAttributes(full, FileAttributes.Normal);
                File.Delete(full);
            }
            catch { /* ignore locked */ }

            deleted++;
            var pct = fromPercent + deleted / (double)total * (toPercent - fromPercent) * 0.9;
            if (pct - lastPct >= 0.5 || deleted == files.Count)
            {
                lastPct = pct;
                Report(progress, pct, $"移除程序文件… {deleted}/{total}");
            }
        }

        foreach (var dir in Directory.EnumerateDirectories(installDir, "*", SearchOption.AllDirectories)
                     .OrderByDescending(d => d.Length))
        {
            ct.ThrowIfCancellationRequested();
            try { Directory.Delete(dir, recursive: false); } catch { /* ignore */ }
        }

        try
        {
            if (!Directory.EnumerateFileSystemEntries(installDir).Any())
                Directory.Delete(installDir, recursive: false);
            else
            {
                foreach (var f in Directory.EnumerateFiles(installDir))
                {
                    try
                    {
                        File.SetAttributes(f, FileAttributes.Normal);
                        File.Delete(f);
                    }
                    catch { /* ignore */ }
                }
                try { Directory.Delete(installDir, recursive: true); } catch { /* ignore */ }
            }
        }
        catch { /* ignore */ }

        Report(progress, toPercent, "程序文件已移除");
    }

    private static void DeleteUserData()
    {
        // 个人配置：%AppData%\Roaming\FlyScreen（SpecialFolder.ApplicationData）
        var appData = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "FlyScreen");
        TryDeleteDir(appData);
    }

    private static void TryDeleteDir(string path)
    {
        if (!Directory.Exists(path)) return;
        try
        {
            foreach (var f in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
            {
                try { File.SetAttributes(f, FileAttributes.Normal); } catch { /* ignore */ }
            }
            Directory.Delete(path, recursive: true);
        }
        catch { /* ignore */ }
    }

    private static void RemoveShortcuts(string productName)
    {
        try
        {
            var desktop = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                productName + ".lnk");
            if (File.Exists(desktop)) File.Delete(desktop);
        }
        catch { /* ignore */ }

        try
        {
            var linkDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.StartMenu),
                "Programs", productName);
            if (Directory.Exists(linkDir))
                Directory.Delete(linkDir, recursive: true);
        }
        catch { /* ignore */ }
    }

    /// <summary>停止并删除玄鸟·守护（新服务名）及旧控制增强服务名。</summary>
    private static void TryRemoveGuardServices(IProgress<ProgressReport>? progress)
    {
        foreach (var serviceName in new[] { "FlyScreenGuard", "FlyScreenLockInputHelper" })
        {
            try
            {
                using var key = Registry.LocalMachine.OpenSubKey(
                    @"SYSTEM\CurrentControlSet\Services\" + serviceName);
                if (key == null)
                    continue;
            }
            catch
            {
                continue;
            }

            Report(progress, 13.5, $"正在停止服务 {serviceName}…");
            RunSc($"stop {serviceName}");
            try { Thread.Sleep(800); } catch { /* ignore */ }
            Report(progress, 14.5, $"正在卸载服务 {serviceName}…");
            RunSc($"delete {serviceName}");
        }
    }

    private static void RunSc(string arguments)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo
            {
                FileName = "sc.exe",
                Arguments = arguments,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            });
            p?.WaitForExit(8_000);
        }
        catch
        {
            // ignore
        }
    }
}
