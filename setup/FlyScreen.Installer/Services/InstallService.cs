using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using FlyScreen.Setup.Common;
using Microsoft.Win32;

namespace FlyScreen.Installer.Services;

/// <summary>
/// 可取消、可回滚的安装：
/// 1) 解压到 staging
/// 2) 若已有安装：将原目录改名为 backup（卸载程序文件，不动 %AppData%\FlyScreen 个人数据）
/// 3) 捕获 backup 中 Tools 用户态（已装插件 / ToolData）
/// 4) staging → installDir（payload 仅 Bundled）
/// 5) 合并回 Tools 用户态
/// 6) 成功删 backup；取消/失败则恢复 backup、清理半成品
/// </summary>
public sealed class InstallService
{
    private const string UninstallKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\FlyScreen";

    public async Task InstallAsync(
        InstallerManifest manifest,
        string installDir,
        string payloadZip,
        bool reinstall,
        IProgress<ProgressReport>? progress = null,
        CancellationToken ct = default)
    {
        if (!File.Exists(payloadZip))
            throw new FileNotFoundException("未找到安装包数据 payload.zip", payloadZip);

        var session = Path.Combine(Path.GetTempPath(), "FlyScreenSetup_" + Guid.NewGuid().ToString("N"));
        var staging = Path.Combine(session, "staging");
        string? backupDir = null;
        string? toolsCapture = null;
        var committed = false;

        Directory.CreateDirectory(staging);

        try
        {
            ct.ThrowIfCancellationRequested();
            var zipPath = ResolvePayloadZip(payloadZip, session);
            // 0–35% 解压。zlib 读到坏数据时会报 unsupported compression method；
            // 失败后改用系统 tar，避开 Win10 上 .NET 解压这条路径。
            await Task.Run(() =>
            {
                try
                {
                    ExtractZipWithProgress(zipPath, staging, progress, 0, 35, ct);
                }
                catch (InvalidDataException)
                {
                    ct.ThrowIfCancellationRequested();
                    Report(progress, 2, "改用系统解压…");
                    DeleteDirectoryBestEffort(staging);
                    Directory.CreateDirectory(staging);
                    ExtractZipWithTar(zipPath, staging, progress, ct);
                }
            }, ct).ConfigureAwait(false);

            ct.ThrowIfCancellationRequested();
            // 守护服务会占用安装目录下的 Guard.exe / 相关 DLL，必须在搬移或覆盖旧目录前停稳
            await Task.Run(() => StopGuardServicesForUpgrade(progress, ct), ct).ConfigureAwait(false);

            ct.ThrowIfCancellationRequested();

            // 35–45% 备份/清理旧目录
            if (reinstall && Directory.Exists(installDir))
            {
                Report(progress, 38, "升级：移出旧版本（将保留已装工具与 ToolData）…");
                await Task.Run(() =>
                {
                    RemoveShortcuts(manifest.ProductName);
                    backupDir = Path.Combine(session, "backup");
                    if (Directory.Exists(backupDir))
                        DeleteDirectoryBestEffort(backupDir);
                    // 安装目录与 %TEMP% 不在同一盘时，Directory.Move 会失败。
                    RelocateDirectory(installDir, backupDir, ct);
                    toolsCapture = ToolsUserState.Capture(backupDir, session);
                }, ct).ConfigureAwait(false);
                Report(progress, 45,
                    toolsCapture != null ? "旧版本已移出，已捕获工具数据…" : "旧版本已移出…");
            }
            else if (Directory.Exists(installDir))
            {
                Report(progress, 38, "清理目标目录…");
                await Task.Run(() => DeleteDirectoryBestEffort(installDir), ct).ConfigureAwait(false);
                Report(progress, 45, "目标目录已就绪…");
            }
            else
            {
                Report(progress, 45, "准备写入…");
            }

            ct.ThrowIfCancellationRequested();
            // 45–88% 复制文件
            await Task.Run(() =>
            {
                // 安装包只交付 Bundled 源包；剥离可能混入的安装态
                StripToolsInstallState(staging);
                EnsureParentDirectory(installDir);
                CopyDirectory(staging, installDir, progress, 45, 85, ct);
                StripToolsInstallState(installDir);
                // 合并旧版已装插件 / ToolData（对宿主不透明，不解析具体工具）
                if (toolsCapture != null)
                {
                    Report(progress, 86, "恢复已装工具与数据…");
                    ToolsUserState.Restore(toolsCapture, installDir);
                }
            }, ct).ConfigureAwait(false);

            ct.ThrowIfCancellationRequested();

            var exePath = ResolveExePath(installDir, manifest.ExeName)
                          ?? throw new InvalidOperationException("安装后未找到主程序。");
            manifest.ExeName = Path.GetRelativePath(installDir, exePath);

            var workDir = Path.GetDirectoryName(exePath) ?? installDir;

            Report(progress, 90, "创建快捷方式…");
            if (manifest.CreateStartMenuShortcut)
            {
                var programs = Environment.GetFolderPath(Environment.SpecialFolder.StartMenu);
                var linkDir = Path.Combine(programs, "Programs", manifest.ProductName);
                Directory.CreateDirectory(linkDir);
                ShellShortcut.Create(
                    Path.Combine(linkDir, manifest.ProductName + ".lnk"),
                    exePath, workDir, manifest.ProductName);
            }

            if (manifest.CreateDesktopShortcut)
            {
                var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                ShellShortcut.Create(
                    Path.Combine(desktop, manifest.ProductName + ".lnk"),
                    exePath, workDir, manifest.ProductName);
            }

            RepairPinnedTaskbarShortcuts(exePath, workDir, manifest.ProductName);

            Report(progress, 94, "写入卸载信息…");
            WriteInstallMarker(installDir);
            WriteUninstallInfo(manifest, installDir, exePath);

            Report(progress, 96, "安装玄鸟·守护服务…");
            InstallGuardService(installDir, progress);
            RetargetPrelogonLaunch(installDir, exePath);

            if (!string.IsNullOrWhiteSpace(backupDir) && Directory.Exists(backupDir))
            {
                Report(progress, 98, "清理旧版本文件…");
                DeleteDirectoryBestEffort(backupDir);
            }

            committed = true;
            Report(progress, 100, "安装完成");
        }
        catch (OperationCanceledException)
        {
            Report(progress, 99, "正在回滚…");
            Rollback(installDir, backupDir);
            throw;
        }
        catch
        {
            Report(progress, 99, "安装失败，正在回滚…");
            Rollback(installDir, backupDir);
            throw;
        }
        finally
        {
            DeleteDirectoryBestEffort(session);
            if (!committed && !string.IsNullOrWhiteSpace(backupDir) && Directory.Exists(backupDir)
                && !Directory.Exists(installDir))
            {
                // finally 再兜底一次
                try { RelocateDirectory(backupDir, installDir, CancellationToken.None); } catch { /* ignore */ }
            }
        }
    }

    /// <summary>
    /// 卸载程序文件与快捷方式/注册表，不删除 %AppData%\FlyScreen 等个人配置。
    /// </summary>
    public static void UninstallProgramFiles(string installDir, string productName, IProgress<ProgressReport>? progress = null)
    {
        Report(progress, 10, "移除快捷方式…");
        RemoveShortcuts(productName);

        Report(progress, 30, "移除卸载信息…");
        try
        {
            Registry.CurrentUser.DeleteSubKeyTree(UninstallKeyPath, throwOnMissingSubKey: false);
        }
        catch { /* ignore */ }

        if (Directory.Exists(installDir))
        {
            Report(progress, 50, "移除程序文件…");
            DeleteDirectoryBestEffort(installDir);
        }

        Report(progress, 100, "完成");
    }

    private static void Report(IProgress<ProgressReport>? progress, double percent, string message)
        => progress?.Report(ProgressReport.Create(percent, message));

    /// <summary>
    /// 主程序安装只落地 <c>Tools/Bundled</c>；去掉 Installed / tools-install.json 等运行态，
    /// 避免升级合并或脏 payload 导致工具显示「已安装」却不可用。
    /// </summary>
    private static void StripToolsInstallState(string root)
    {
        if (!Directory.Exists(root)) return;

        foreach (var toolsRoot in Directory.EnumerateDirectories(root, "Tools", SearchOption.AllDirectories))
        {
            try
            {
                foreach (var name in new[]
                         {
                             "tools-install.json",
                             "tools-shortcuts.json",
                             "tools-local-programs.json",
                             "tools-index.cache.json"
                         })
                {
                    var f = Path.Combine(toolsRoot, name);
                    if (File.Exists(f))
                        File.Delete(f);
                }

                foreach (var sub in Directory.EnumerateDirectories(toolsRoot))
                {
                    if (Path.GetFileName(sub).Equals("Bundled", StringComparison.OrdinalIgnoreCase))
                        continue;
                    try { Directory.Delete(sub, recursive: true); }
                    catch { /* ignore */ }
                }
            }
            catch
            {
                // 清理失败不阻断安装；运行时仍按未安装展示残缺记录
            }
        }
    }

    /// <summary>
    /// 单文件 Setup 传入的可能是 Setup.exe 自身；安装时从 bundle 取出 payload.zip。
    /// 旁边已有可读 payload.zip 时（开发目录）直接使用。
    /// </summary>
    private static string ResolvePayloadZip(string payloadZip, string session)
    {
        if (SetupBundle.IsReadableZip(payloadZip))
            return payloadZip;

        var dest = Path.Combine(session, "payload.zip");
        var setupExe = Environment.ProcessPath;
        if (!string.IsNullOrWhiteSpace(setupExe)
            && SetupBundle.TryExtractPayload(setupExe, dest)
            && SetupBundle.IsReadableZip(dest))
            return dest;

        if (SetupBundle.TryExtractPayload(payloadZip, dest)
            && SetupBundle.IsReadableZip(dest))
            return dest;

        throw new InvalidDataException("安装包内未找到可解压的 payload.zip。");
    }

    private static void ExtractZipWithProgress(
        string zipPath,
        string destDir,
        IProgress<ProgressReport>? progress,
        double fromPercent,
        double toPercent,
        CancellationToken ct)
    {
        Directory.CreateDirectory(destDir);
        using var zip = ZipFile.OpenRead(zipPath);
        var entries = zip.Entries.Where(e => !string.IsNullOrEmpty(e.Name)).ToList();
        var total = Math.Max(1, entries.Count);
        var lastPct = fromPercent - 1;

        for (var i = 0; i < entries.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var entry = entries[i];
            var target = Path.Combine(destDir, entry.FullName.Replace('/', Path.DirectorySeparatorChar));
            var dir = Path.GetDirectoryName(target);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);
            try
            {
                entry.ExtractToFile(target, overwrite: true);
            }
            catch (Exception ex)
            {
                throw new InvalidDataException(
                    $"无法解压 {entry.FullName}（{ex.Message}）", ex);
            }

            var pct = fromPercent + (i + 1) / (double)total * (toPercent - fromPercent);
            if (pct - lastPct >= 0.5 || i + 1 == total)
            {
                lastPct = pct;
                Report(progress, pct, $"解压安装包… {i + 1}/{total}");
            }
        }

        Report(progress, toPercent, "解压完成");
    }

    /// <summary>
    /// Windows 10 自带 tar（bsdtar）使用独立的 inflate 实现。
    /// .NET zlib 报 DataError 时用它再解一次完整 payload。
    /// </summary>
    private static void ExtractZipWithTar(
        string zipPath,
        string destDir,
        IProgress<ProgressReport>? progress,
        CancellationToken ct)
    {
        var tar = Path.Combine(Environment.SystemDirectory, "tar.exe");
        if (!File.Exists(tar))
            throw new InvalidDataException("系统缺少 tar.exe，无法解压安装包。");

        Report(progress, 8, "正在用系统解压安装包…");
        var psi = new ProcessStartInfo
        {
            FileName = tar,
            Arguments = "-xf \"" + zipPath + "\" -C \"" + destDir + "\"",
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
            RedirectStandardOutput = true
        };

        using var proc = Process.Start(psi)
            ?? throw new InvalidDataException("无法启动系统解压程序。");
        using (ct.Register(() =>
        {
            try { if (!proc.HasExited) proc.Kill(entireProcessTree: true); } catch { /* ignore */ }
        }))
        {
            proc.WaitForExit();
        }

        ct.ThrowIfCancellationRequested();
        var err = proc.StandardError.ReadToEnd();
        if (proc.ExitCode != 0)
            throw new InvalidDataException("系统解压失败：" + (string.IsNullOrWhiteSpace(err) ? proc.ExitCode.ToString() : err.Trim()));

        var extracted = Directory.EnumerateFiles(destDir, "*", SearchOption.AllDirectories).Any();
        if (!extracted)
            throw new InvalidDataException("系统解压后没有得到任何文件。");

        Report(progress, 35, "解压完成");
    }

    private static void Rollback(string installDir, string? backupDir)
    {
        // 半成品安装目录
        if (Directory.Exists(installDir))
            DeleteDirectoryBestEffort(installDir);

        // 恢复旧版
        if (!string.IsNullOrWhiteSpace(backupDir) && Directory.Exists(backupDir))
        {
            try
            {
                if (!Directory.Exists(installDir))
                    RelocateDirectory(backupDir, installDir, CancellationToken.None);
            }
            catch
            {
                // 保留 backup 供用户手工恢复
            }
        }
    }

    public static void Launch(string installDir, string exeName)
    {
        var exe = ResolveExePath(installDir, exeName);
        if (exe == null || !File.Exists(exe)) return;
        Process.Start(new ProcessStartInfo
        {
            FileName = exe,
            WorkingDirectory = Path.GetDirectoryName(exe) ?? installDir,
            UseShellExecute = true
        });
    }

    private static string? ResolveExePath(string installDir, string exeName)
    {
        var preferred = Path.Combine(installDir, exeName);
        if (File.Exists(preferred)) return preferred;
        try
        {
            return Directory.EnumerateFiles(installDir, "*.exe", SearchOption.TopDirectoryOnly)
                .FirstOrDefault(f =>
                {
                    var n = Path.GetFileNameWithoutExtension(f);
                    return n.Equals("FlyScreen", StringComparison.OrdinalIgnoreCase)
                           || n.Contains("FlyScreen", StringComparison.OrdinalIgnoreCase);
                });
        }
        catch { return null; }
    }

    /// <summary>同一磁盘用移动；跨盘则复制后再删除源目录。</summary>
    private static void RelocateDirectory(string source, string dest, CancellationToken ct)
    {
        if (SameVolume(source, dest))
        {
            Directory.Move(source, dest);
            return;
        }

        CopyDirectory(source, dest, null, 0, 0, ct);
        try
        {
            foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
            {
                try { File.SetAttributes(file, FileAttributes.Normal); } catch { /* ignore */ }
            }

            Directory.Delete(source, recursive: true);
        }
        catch (Exception ex)
        {
            throw new IOException(
                "旧版本与临时目录不在同一磁盘，已复制备份，但无法删除原目录。请关闭正在运行的玄鸟后重试。",
                ex);
        }
    }

    private static bool SameVolume(string a, string b)
    {
        var left = Path.GetPathRoot(Path.GetFullPath(a));
        var right = Path.GetPathRoot(Path.GetFullPath(b));
        return !string.IsNullOrEmpty(left)
               && string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
    }

    private static void EnsureParentDirectory(string installDir)
    {
        var parent = Path.GetDirectoryName(installDir);
        if (!string.IsNullOrWhiteSpace(parent))
            Directory.CreateDirectory(parent);
    }

    private static void CopyDirectory(
        string source,
        string dest,
        IProgress<ProgressReport>? progress,
        double fromPercent,
        double toPercent,
        CancellationToken ct)
    {
        Directory.CreateDirectory(dest);
        foreach (var dir in Directory.EnumerateDirectories(source, "*", SearchOption.AllDirectories))
        {
            ct.ThrowIfCancellationRequested();
            var rel = Path.GetRelativePath(source, dir);
            Directory.CreateDirectory(Path.Combine(dest, rel));
        }

        var files = Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories).ToList();
        var total = Math.Max(1, files.Count);
        var lastPct = fromPercent - 1;

        for (var i = 0; i < files.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var file = files[i];
            var rel = Path.GetRelativePath(source, file);
            var target = Path.Combine(dest, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target, overwrite: true);

            var pct = fromPercent + (i + 1) / (double)total * (toPercent - fromPercent);
            if (pct - lastPct >= 0.5 || i + 1 == total)
            {
                lastPct = pct;
                Report(progress, pct, $"写入程序文件… {i + 1}/{total}");
            }
        }

        Report(progress, toPercent, "程序文件已写入");
    }

    private static void DeleteDirectoryBestEffort(string path)
    {
        if (!Directory.Exists(path) && !File.Exists(path)) return;
        try
        {
            if (File.Exists(path))
            {
                File.SetAttributes(path, FileAttributes.Normal);
                File.Delete(path);
                return;
            }

            foreach (var f in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
            {
                try { File.SetAttributes(f, FileAttributes.Normal); } catch { /* ignore */ }
            }
            Directory.Delete(path, recursive: true);
        }
        catch
        {
            // ignore
        }
    }

    private static void RemoveShortcuts(string productName)
    {
        try
        {
            var desktop = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                productName + ".lnk");
            if (File.Exists(desktop)) File.Delete(desktop);
            var bat = Path.ChangeExtension(desktop, ".bat");
            if (File.Exists(bat)) File.Delete(bat);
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

    public const string UninstallExeName = "Uninstall.exe";

    private static void WriteInstallMarker(string installDir)
    {
        try
        {
            Directory.CreateDirectory(installDir);
            File.WriteAllText(
                Path.Combine(installDir, ".flyscreen-install"),
                "setup\n",
                Encoding.UTF8);
        }
        catch
        {
            /* ignore */
        }
    }

    private static void WriteUninstallInfo(InstallerManifest manifest, string installDir, string exePath)
    {
        using var key = Registry.CurrentUser.CreateSubKey(UninstallKeyPath);
        if (key == null) return;

        var uninstallExe = Path.Combine(installDir, UninstallExeName);
        key.SetValue("DisplayName", manifest.ProductName);
        key.SetValue("DisplayVersion", manifest.Version);
        key.SetValue("Publisher", manifest.PublisherName);
        key.SetValue("InstallLocation", installDir);
        key.SetValue("DisplayIcon", exePath);
        key.SetValue("EstimatedSize", (int)Math.Min(int.MaxValue, manifest.RequiredBytes / 1024));
        // 启用「修改」：指向卸载器维护模式
        key.SetValue("NoModify", 0);
        key.SetValue("NoRepair", 1);

        if (File.Exists(uninstallExe))
        {
            key.SetValue("UninstallString", $"\"{uninstallExe}\"");
            key.SetValue("QuietUninstallString", $"\"{uninstallExe}\" /S");
            key.SetValue("ModifyPath", $"\"{uninstallExe}\" /modify");
        }
        else
        {
            // 兜底：无卸载器时仍可删目录（不推荐）
            var uninstallCmd = $"cmd.exe /C rmdir /S /Q \"{installDir}\" & reg delete \"HKCU\\{UninstallKeyPath}\" /f";
            key.SetValue("UninstallString", uninstallCmd);
            try { key.DeleteValue("ModifyPath", throwOnMissingValue: false); } catch { /* ignore */ }
            key.SetValue("NoModify", 1);
        }
    }

    private static void RepairPinnedTaskbarShortcuts(string exePath, string workDir, string productName)
    {
        try
        {
            var taskBar = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                @"Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar");
            if (!Directory.Exists(taskBar)) return;

            foreach (var lnk in Directory.EnumerateFiles(taskBar, "*.lnk"))
            {
                if (!IsFlyScreenRelatedShortcut(lnk, productName, exePath))
                    continue;
                ShellShortcut.Create(lnk, exePath, workDir, productName);
            }
        }
        catch
        {
            /* ignore */
        }
    }

    /// <summary>
    /// 升级前停止守护服务并等待其真正退出，释放安装目录 / %AppData%\FlyScreen\guard 下被占用的文件。
    /// 只 stop 不 delete：安装失败回滚时服务定义仍在；装完由 <see cref="InstallGuardService"/> 重建并启动。
    /// </summary>
    private static void StopGuardServicesForUpgrade(IProgress<ProgressReport>? progress, CancellationToken ct)
    {
        foreach (var serviceName in new[] { "FlyScreenGuard", "FlyScreenLockInputHelper" })
        {
            ct.ThrowIfCancellationRequested();
            if (!GuardServiceExists(serviceName)) continue;
            if (IsGuardServiceStopped(serviceName) && !GuardProcessAlive())
                continue;

            Report(progress, 36, $"正在停止玄鸟·守护服务 {serviceName}…");
            RunSc($"stop {serviceName}");
            // sc stop 只是发起停止；必须等 STATE 变 STOPPED，否则文件句柄仍被占用
            WaitForGuardServiceStopped(serviceName, TimeSpan.FromSeconds(12), ct);
        }
    }

    private static bool GuardServiceExists(string serviceName)
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(
                @"SYSTEM\CurrentControlSet\Services\" + serviceName);
            return key != null;
        }
        catch { return false; }
    }

    private static bool IsGuardServiceStopped(string serviceName)
    {
        var output = RunScCapture($"query {serviceName}");
        if (string.IsNullOrWhiteSpace(output)) return true;
        // 服务不存在 / 无权限查询时不再阻塞安装
        if (output.Contains("1060")
            || output.Contains("OpenService FAILED", StringComparison.OrdinalIgnoreCase))
            return true;
        foreach (var line in output.Split('\n'))
        {
            if (line.Contains("STATE", StringComparison.OrdinalIgnoreCase))
                return line.Contains("STOPPED", StringComparison.OrdinalIgnoreCase);
        }
        // 输出被本地化 / 格式异常时，退回进程级判断
        return !GuardProcessAlive();
    }

    /// <summary>服务进入 STOPPED 后进程可能仍在退出并持有文件句柄，需一并等待。</summary>
    private static bool GuardProcessAlive()
    {
        try
        {
            foreach (var name in new[] { "FlyScreen.Guard", "FlyScreen.Guard.Agent", "FlyScreen.Guard.Topology" })
            {
                if (Process.GetProcessesByName(name).Length > 0)
                    return true;
            }
            return false;
        }
        catch { return false; }
    }

    private static void WaitForGuardServiceStopped(string serviceName, TimeSpan timeout, CancellationToken ct)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            ct.ThrowIfCancellationRequested();
            if (IsGuardServiceStopped(serviceName) && !GuardProcessAlive()) return;
            Thread.Sleep(200);
        }
        // 超时兜底：标记删除，服务停止后由 SCM 移除并释放句柄
        RunSc($"delete {serviceName}");
        Thread.Sleep(400);
    }

    private static string RunScCapture(string arguments)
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
            if (p == null) return "";
            var output = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
            p.WaitForExit(5_000);
            return output;
        }
        catch { return ""; }
    }

    /// <summary>强制安装「玄鸟·守护」服务（LocalSystem，auto）。失败记进度但不回滚主安装。</summary>
    private static void InstallGuardService(string installDir, IProgress<ProgressReport>? progress)
    {
        const string serviceName = "FlyScreenGuard";
        const string legacyName = "FlyScreenLockInputHelper";
        try
        {
            // 清理旧服务名
            RunSc($"stop {legacyName}");
            RunSc($"delete {legacyName}");

            var guardExe = FindGuardExe(installDir);
            if (string.IsNullOrWhiteSpace(guardExe) || !File.Exists(guardExe))
            {
                Report(progress, 96.5, "未找到玄鸟·守护组件，将在首次启动时补装");
                return;
            }

            // 先停服务再覆盖 AppData 下的 guard.exe：否则 File.Copy 会因文件被占用而失败，
            // 回退到安装目录后服务会一直锁住安装目录，升级时整目录无法搬移/覆盖
            RunSc($"stop {serviceName}");
            WaitForGuardServiceStopped(serviceName, TimeSpan.FromSeconds(12), CancellationToken.None);
            RunSc($"delete {serviceName}");
            Thread.Sleep(400);

            // 固化到 ProgramData：服务以 SYSTEM 运行、主程序也要读同一份守护组件与状态，
            // 用 %APPDATA% 会与服务看到的 systemprofile 目录不一致
            var guardRoot = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                "FlyScreen", "guard");
            Directory.CreateDirectory(guardRoot);
            var dest = Path.Combine(guardRoot, "FlyScreen.Guard.exe");
            try
            {
                DeployGuardPayload(guardExe, guardRoot);
                if (!File.Exists(dest))
                    dest = guardExe;
            }
            catch
            {
                dest = guardExe; // 回退直接用安装目录
            }

            var hasSpace = dest.IndexOfAny([' ', '\t']) >= 0;
            var binInner = hasSpace ? $"\\\"{dest}\\\" --service" : $"{dest} --service";
            var create =
                $"create {serviceName} binPath= \"{binInner}\" start= auto obj= LocalSystem " +
                "DisplayName= \"玄鸟·守护\"";
            RunSc(create);
            RunSc($"description {serviceName} \"玄鸟·守护：锁屏/UAC 控制增强、扩展拓扑收拢、主程序异常退出拉起\"");
            // 必须是 auto 而非 delayed-auto：开机后登录界面出现前就要把主程序拉起来。
            RunSc($"config {serviceName} start= auto");
            RunSc($"failure {serviceName} reset= 86400 actions= restart/5000/restart/10000/restart/30000");
            // 不在这里 start：安装期间由安装器决定是否启动程序，守护不得抢跑。
            // 收尾由 <see cref="StartGuardService"/> 在「程序已起（或用户选择不启动）」之后调用。
            Report(progress, 97, "玄鸟·守护服务已安装");
        }
        catch (Exception ex)
        {
            Report(progress, 96.5, "玄鸟·守护服务安装失败：" + ex.Message);
        }
    }

    /// <summary>
    /// 启动「玄鸟·守护」服务。安装期间不启动（避免守护抢在安装器决定之前拉起主程序），
    /// 由安装器在收尾时按用户选择调用：先起程序 → 再起服务；用户不启动时先落「本次不拉起」标记。
    /// </summary>
    public static void StartGuardService()
    {
        try
        {
            if (!GuardServiceExists("FlyScreenGuard"))
                return;
            RunSc("config FlyScreenGuard start= auto");
            RunSc("start FlyScreenGuard");
        }
        catch { /* 服务起不来不影响安装结果，下次开机仍会自启 */ }
    }

    /// <summary>安装一开始就停守护，避免解压/关进程期间被拉起主程序。</summary>
    public static void StopGuardServices()
        => StopGuardServicesForUpgrade(progress: null, CancellationToken.None);

    public static void WriteInstallHold()
    {
        try
        {
            var dir = GuardStateDir();
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "install.hold"), Environment.ProcessId.ToString());
        }
        catch { /* ignore */ }
    }

    public static void ClearInstallHold()
    {
        try
        {
            var path = Path.Combine(GuardStateDir(), "install.hold");
            if (File.Exists(path))
                File.Delete(path);
        }
        catch { /* ignore */ }
    }

    private static string GuardStateDir()
        => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "FlyScreen", "guard");

    /// <summary>
    /// 升级安装后，若登录前登记仍指向安装目录之外的旧 exe（例如源码 Debug），
    /// 改到本次安装的主程序。否则重启后守护会拉起旧程序，投影停在等待画面。
    /// 登记已指向本安装目录时不改，避免 WPF 与 MAUI 互相覆盖。
    /// </summary>
    private static void RetargetPrelogonLaunch(string installDir, string exePath)
    {
        try
        {
            var path = Path.Combine(GuardStateDir(), "prelogon.launch");
            if (!File.Exists(path) || string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath))
                return;

            var lines = File.ReadAllLines(path);
            var enabled = lines.Length > 0 && lines[0].Trim() is "1" or "true" or "True";
            if (!enabled)
                return;

            var registered = lines.Length > 1 ? lines[1].Trim() : "";
            var installRoot = Path.GetFullPath(installDir)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                + Path.DirectorySeparatorChar;
            if (!string.IsNullOrWhiteSpace(registered) && File.Exists(registered))
            {
                var registeredFull = Path.GetFullPath(registered);
                if (registeredFull.StartsWith(installRoot, StringComparison.OrdinalIgnoreCase))
                    return;
            }

            File.WriteAllText(path, "1\n" + Path.GetFullPath(exePath) + "\n");

            var tr = $"\\\"{exePath}\\\" --autostart";
            RunSchTasksCreate(tr);
        }
        catch
        {
            // 登记失败不阻断安装；主程序下次启动仍会对齐
        }
    }

    private static void RunSchTasksCreate(string tr)
    {
        try
        {
            var psi = new System.Diagnostics.ProcessStartInfo
            {
                FileName = "schtasks.exe",
                Arguments = $"/Create /TN \"FlyScreen Autostart\" /TR \"{tr}\" /SC ONLOGON /DELAY 0000:05 /RL HIGHEST /F",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            using var p = System.Diagnostics.Process.Start(psi);
            p?.WaitForExit(15000);
        }
        catch
        {
            // ignore
        }
    }

    /// <summary>写入「本次控制台会话不要由守护拉起」标记（用户在安装完成页取消勾选「启动」）。</summary>
    public static void WriteGuardSkipOnce()
    {
        try
        {
            var dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                "FlyScreen", "guard");
            Directory.CreateDirectory(dir);
            var sessionId = Process.GetCurrentProcess().SessionId;
            File.WriteAllText(Path.Combine(dir, "prelogon.skiponce"), sessionId.ToString());
        }
        catch { /* ignore */ }
    }

    private static string? FindGuardExe(string installDir)
    {
        try
        {
            var folderExe = Path.Combine(installDir, "FlyScreen.Guard", "FlyScreen.Guard.exe");
            if (File.Exists(folderExe))
                return folderExe;

            foreach (var path in Directory.EnumerateFiles(installDir, "FlyScreen.Guard.exe", SearchOption.AllDirectories))
                return path;
        }
        catch { /* fall through */ }

        foreach (var name in new[] { "FlyScreen.Guard.bin", "FlyScreen.LockInputHelper.bin" })
        {
            try
            {
                foreach (var path in Directory.EnumerateFiles(installDir, name, SearchOption.AllDirectories))
                {
                    var extracted = TryMaterializeGuardBin(path);
                    if (!string.IsNullOrWhiteSpace(extracted) && File.Exists(extracted))
                        return extracted;
                }
            }
            catch { /* next */ }
        }

        return null;
    }

    /// <summary>把安装目录中的守护运行包落到 ProgramData，兼容多文件目录与旧版单文件 exe/bin。</summary>
    private static void DeployGuardPayload(string guardExe, string guardRoot)
    {
        Directory.CreateDirectory(guardRoot);
        var srcDir = Path.GetDirectoryName(guardExe);
        if (!string.IsNullOrWhiteSpace(srcDir)
            && File.Exists(Path.Combine(srcDir, "FlyScreen.Guard.dll")))
        {
            foreach (var file in Directory.EnumerateFiles(srcDir))
            {
                var name = Path.GetFileName(file);
                if (name.EndsWith(".pdb", StringComparison.OrdinalIgnoreCase)
                    || name.EndsWith(".bin", StringComparison.OrdinalIgnoreCase))
                    continue;
                File.Copy(file, Path.Combine(guardRoot, name), overwrite: true);
            }
            return;
        }

        File.Copy(guardExe, Path.Combine(guardRoot, "FlyScreen.Guard.exe"), overwrite: true);
    }

    private static string? TryMaterializeGuardBin(string binPath)
    {
        try
        {
            using var fs = File.OpenRead(binPath);
            var b0 = fs.ReadByte();
            var b1 = fs.ReadByte();
            fs.Position = 0;
            var destDir = Path.Combine(Path.GetDirectoryName(binPath)!, "FlyScreen.Guard");
            if (b0 == 'P' && b1 == 'K')
            {
                Directory.CreateDirectory(destDir);
                System.IO.Compression.ZipFile.ExtractToDirectory(fs, destDir, overwriteFiles: true);
                var exe = Path.Combine(destDir, "FlyScreen.Guard.exe");
                return File.Exists(exe) ? exe : null;
            }

            var legacyExe = Path.Combine(Path.GetDirectoryName(binPath)!, "FlyScreen.Guard.exe");
            using (var output = File.Create(legacyExe))
                fs.CopyTo(output);
            return legacyExe;
        }
        catch
        {
            return null;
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
            p?.WaitForExit(15_000);
        }
        catch { /* ignore */ }
    }

    private static bool IsFlyScreenRelatedShortcut(string lnkPath, string productName, string installedExe)
    {
        var name = Path.GetFileNameWithoutExtension(lnkPath);
        if (name.Equals(productName, StringComparison.OrdinalIgnoreCase)
            || name.Contains("玄鸟", StringComparison.OrdinalIgnoreCase)
            || name.Contains("FlyScreen", StringComparison.OrdinalIgnoreCase))
            return true;

        try
        {
            var shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType == null) return false;
            dynamic shell = Activator.CreateInstance(shellType)!;
            var shortcut = shell.CreateShortcut(lnkPath);
            string target = shortcut.TargetPath as string ?? "";
            Marshal.FinalReleaseComObject(shortcut);
            Marshal.FinalReleaseComObject(shell);

            if (string.IsNullOrWhiteSpace(target)) return false;
            if (target.Equals(installedExe, StringComparison.OrdinalIgnoreCase)) return true;

            var fileName = Path.GetFileName(target);
            return fileName.Equals("FlyScreen.exe", StringComparison.OrdinalIgnoreCase)
                   || fileName.Equals("FlyScreen.App.Maui.exe", StringComparison.OrdinalIgnoreCase)
                   || fileName.Equals("FlyScreen.App.Windows.exe", StringComparison.OrdinalIgnoreCase)
                   || target.Contains(@"\FlyScreen\", StringComparison.OrdinalIgnoreCase)
                   || target.Contains(@"\玄鸟\", StringComparison.OrdinalIgnoreCase)
                   || target.Contains(@"\XuanNiao\", StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }
}
