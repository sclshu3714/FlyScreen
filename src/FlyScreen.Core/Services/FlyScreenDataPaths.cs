namespace FlyScreen.Services;

/// <summary>
/// 本机数据根目录。默认 <c>{ApplicationData}/FlyScreen</c>；
/// Android 启动时 <see cref="SetRoot"/> 为
/// <c>…/Android/data/com.xuanniao.flyscreen/files</c>（无需所有文件访问，卸载随应用清理）。
/// 工具插件目录默认在程序旁 <c>BaseDirectory/Tools</c>，不写入 Roaming。
/// </summary>
public static class FlyScreenDataPaths
{
    private static string? _rootOverride;
    private static string? _inboxOverride;
    private static string? _toolsRootOverride;
    private static bool _toolsMigrated;

    /// <summary>数据根（日志 / 程序 / 设置等）。收件箱可单独覆盖到公共下载目录。</summary>
    public static string Root
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(_rootOverride))
                return _rootOverride!;

            var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            if (!string.IsNullOrWhiteSpace(appData))
                return Path.Combine(appData, "FlyScreen");

            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                ".flyscreen");
        }
    }

    /// <summary>是否已由宿主覆盖根目录。</summary>
    public static bool HasOverride => !string.IsNullOrWhiteSpace(_rootOverride);

    /// <summary>
    /// 工具根目录。桌面<strong>仅</strong> <c>{BaseDirectory}/Tools</c>（安装目录 / exe 旁），
    /// MUST NOT 再回退到 <c>%AppData%/FlyScreen/Tools</c>。
    /// 移动端（已 <see cref="SetRoot"/>）跟应用私有 files 下的 Tools。
    /// </summary>
    public static string ToolsRoot
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(_toolsRootOverride))
                return _toolsRootOverride!;

            // 已 SetRoot（典型 Android）：工具跟应用私有 files，仍非 Roaming
            if (!string.IsNullOrWhiteSpace(_rootOverride))
                return Path.Combine(_rootOverride!, "Tools");

            return Path.Combine(AppContext.BaseDirectory.TrimEnd(
                Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar), "Tools");
        }
    }

    public static string LogsDirectory => Path.Combine(Root, "Logs");
    public static string ProgramsDirectory => Path.Combine(Root, "Programs");

    /// <summary>已安装工具目录：Tools/Installed/&lt;id&gt;/&lt;version&gt;/</summary>
    public static string ToolsDirectory => ToolsInstalledDirectory;

    /// <summary>工具源包目录：内置 + 导入/远程下载的 .flytool（不再单独设 Cache）。</summary>
    public static string ToolsBundledDirectory => Path.Combine(ToolsRoot, "Bundled");

    /// <summary>已废弃：与 <see cref="ToolsBundledDirectory"/> 同一路径，仅兼容旧调用。</summary>
    [Obsolete("已合并到 ToolsBundledDirectory")]
    public static string ToolsCacheDirectory => ToolsBundledDirectory;

    public static string ToolsInstalledDirectory => Path.Combine(ToolsRoot, "Installed");

    /// <summary>
    /// 工具共享原生库缓存（如 LibVLC）。与 Installed 版本目录解耦，避免 LoadLibrary 锁死卸载路径。
    /// </summary>
    public static string ToolsNativeDirectory => Path.Combine(ToolsRoot, "_native");

    /// <summary>工具安装记录（不进 BehaviorSync；位于 Tools 根下）。</summary>
    public static string ToolsInstallStateFile => Path.Combine(ToolsRoot, "tools-install.json");

    /// <summary>工具页快捷栏槽位。</summary>
    public static string ToolsShortcutsFile => Path.Combine(ToolsRoot, "tools-shortcuts.json");

    /// <summary>工具页本地运行程序登记（无安装态）。</summary>
    public static string ToolsLocalProgramsFile => Path.Combine(ToolsRoot, "tools-local-programs.json");

    /// <summary>远程 tools-index 本地缓存。</summary>
    public static string ToolsIndexCacheFile => Path.Combine(ToolsRoot, "tools-index.cache.json");

    /// <summary>共享设备「记住适配」：仅 Tools/ToolData（不得写 AppData）。</summary>
    public static string SharedDevicesRememberFile
        => Path.Combine(ToolsRoot, "ToolData", "shared-devices", "shared-devices-remember.json");

    /// <summary>共享设备提供方本机选用：仅 Tools/ToolData（不得写 AppData）。</summary>
    public static string SharedDevicesSelectionFile
        => Path.Combine(ToolsRoot, "ToolData", "shared-devices", "shared-devices-selection.json");
    public static string InboxDirectory
        => !string.IsNullOrWhiteSpace(_inboxOverride)
            ? _inboxOverride!
            : Path.Combine(Root, "Inbox");
    public static string PasteStagingDirectory => Path.Combine(Root, "PasteStaging");
    public static string OcrSamplesDirectory => Path.Combine(Root, "ocr_samples");
    public static string SettingsFile => Path.Combine(Root, "settings.json");
    public static string TransferHistoryFile => Path.Combine(Root, "transfer-history.json");

    /// <summary>设备管理「全历史设备」台账：发现过的设备只增不删，只有用户显式删除才移除。</summary>
    public static string DeviceLedgerFile => Path.Combine(Root, "device-ledger.json");

    /// <summary>
    /// 工具专属数据目录：仅 <c>{ToolsRoot}/ToolData/{toolId}/</c>
    /// （桌面=exe 旁 Tools；MUST NOT 写 %AppData%/FlyScreen）。
    /// </summary>
    public static string GetToolDataDirectory(string toolId)
    {
        if (string.IsNullOrWhiteSpace(toolId))
            throw new ArgumentException("toolId 不能为空", nameof(toolId));
        EnsureToolsLayout();
        var dir = Path.Combine(ToolsRoot, "ToolData", toolId.Trim());
        ThrowIfForbiddenToolsPath(dir, nameof(GetToolDataDirectory));
        Directory.CreateDirectory(dir);
        return dir;
    }

    /// <summary>覆盖工具根。传 null 恢复默认。禁止 AppData / 源码树路径。</summary>
    public static void SetToolsRoot(string? absolutePath)
    {
        if (string.IsNullOrWhiteSpace(absolutePath))
        {
            _toolsRootOverride = null;
            return;
        }

        var path = Path.GetFullPath(absolutePath.Trim());
        ThrowIfForbiddenToolsPath(path, nameof(SetToolsRoot));
        EnsureToolsTree(path);
        _toolsRootOverride = path;
    }

    /// <summary>
    /// 工具路径禁区：%AppData%/FlyScreen、以及仓库 <c>src/FlyScreen.App.*/Tools</c>
    /// （不含 bin/obj 输出目录）。
    /// </summary>
    public static bool IsForbiddenToolsPath(string? absolutePath)
    {
        if (string.IsNullOrWhiteSpace(absolutePath))
            return true;

        string norm;
        try { norm = Path.GetFullPath(absolutePath).Replace('/', '\\'); }
        catch { return true; }

        var lower = norm.ToLowerInvariant();

        if (lower.Contains("\\appdata\\roaming\\flyscreen", StringComparison.Ordinal)
            || lower.Contains("\\appdata\\local\\flyscreen", StringComparison.Ordinal))
            return true;

        // 源码树 App 工程下的 Tools（误把包写进项目目录）
        if (lower.Contains("\\src\\flyscreen.app.", StringComparison.Ordinal)
            && lower.Contains("\\tools", StringComparison.Ordinal)
            && !lower.Contains("\\bin\\", StringComparison.Ordinal)
            && !lower.Contains("\\obj\\", StringComparison.Ordinal))
            return true;

        return false;
    }

    private static void ThrowIfForbiddenToolsPath(string path, string caller)
    {
        if (!IsForbiddenToolsPath(path)) return;
        throw new InvalidOperationException(
            $"{caller}: 禁止将工具数据写到 AppData 或源码树。路径={path}；仅允许安装目录/exe 旁 Tools。");
    }

    /// <summary>
    /// 仅覆盖数据根（桌面 <c>--data-root</c> 用，典型场景：登录前宿主以 SYSTEM 运行，
    /// 需要读/写「最后登录用户」的那份配置）。
    /// <para>
    /// 与 <see cref="SetRoot"/> 的区别：不做 Android 那套 Root 内私有布局，<b>Tools 仍固定在程序目录</b>
    /// （否则插件会去 <c>&lt;root&gt;\Tools</c> 找不到）。
    /// </para>
    /// </summary>
    public static void SetDataRoot(string? absolutePath)
    {
        if (string.IsNullOrWhiteSpace(absolutePath))
        {
            _rootOverride = null;
            _toolsRootOverride = null;
            return;
        }

        var path = Path.GetFullPath(absolutePath.Trim());
        Directory.CreateDirectory(path);
        _rootOverride = path;

        // 显式钉住 Tools：抵消 HasOverride 时「Root/Tools」的移动端语义
        _toolsRootOverride ??= Path.Combine(
            AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
            "Tools");
    }

    /// <summary>
    /// 覆盖数据根。传 null 恢复默认。成功时会创建目录。
    /// </summary>
    public static void SetRoot(string? absolutePath)
    {
        if (string.IsNullOrWhiteSpace(absolutePath))
        {
            _rootOverride = null;
            return;
        }

        var path = absolutePath.Trim();
        Directory.CreateDirectory(path);
        Directory.CreateDirectory(Path.Combine(path, "Logs"));
        Directory.CreateDirectory(Path.Combine(path, "Programs"));
        EnsureToolsTree(Path.Combine(path, "Tools"));
        Directory.CreateDirectory(Path.Combine(path, "PasteStaging"));
        // Inbox：若未单独覆盖，仍在 Root/Inbox
        if (string.IsNullOrWhiteSpace(_inboxOverride))
            Directory.CreateDirectory(Path.Combine(path, "Inbox"));
        Directory.CreateDirectory(Path.Combine(path, "ocr_samples"));
        _rootOverride = path;
    }

    /// <summary>
    /// 单独指定收件箱（如 Android <c>Download/XuanNiao/Inbox</c>，便于文件管理直接查看）。
    /// </summary>
    public static void SetInboxDirectory(string? absolutePath)
    {
        if (string.IsNullOrWhiteSpace(absolutePath))
        {
            _inboxOverride = null;
            return;
        }

        var path = absolutePath.Trim();
        Directory.CreateDirectory(path);
        _inboxOverride = path;
    }

    /// <summary>确保 Tools 子树存在；并尝试从 Roaming 旧路径迁移一次。</summary>
    public static void EnsureToolsLayout()
    {
        var root = ToolsRoot;
        ThrowIfForbiddenToolsPath(root, nameof(EnsureToolsLayout));
        EnsureToolsTree(root);
        TryMigrateLegacyToolsFromAppData();
    }

    /// <summary>
    /// 若新根尚无 <c>settings.json</c>，而旧的 ApplicationData/FlyScreen 有数据，则拷贝过去（仅一次迁移）。
    /// </summary>
    public static void TryMigrateFromLegacyAppData()
    {
        if (string.IsNullOrWhiteSpace(_rootOverride))
            return;

        try
        {
            if (File.Exists(SettingsFile))
                return;

            var legacy = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "FlyScreen");
            if (string.IsNullOrWhiteSpace(legacy)
                || string.Equals(Path.GetFullPath(legacy), Path.GetFullPath(_rootOverride), StringComparison.OrdinalIgnoreCase)
                || !Directory.Exists(legacy))
                return;

            CopyDirectoryRecursive(legacy, _rootOverride);
        }
        catch
        {
            // 迁移失败不阻断启动；新目录从空开始
        }
    }

    private static void TryMigrateLegacyToolsFromAppData()
    {
        if (_toolsMigrated) return;
        _toolsMigrated = true;

        try
        {
            var legacyRoot = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "FlyScreen");
            var legacyTools = Path.Combine(legacyRoot, "Tools");
            var legacyState = Path.Combine(legacyRoot, "tools-install.json");
            var destRoot = ToolsRoot;

            if (!Directory.Exists(legacyTools) && !File.Exists(legacyState))
                return;

            if (string.Equals(
                    Path.GetFullPath(legacyTools),
                    Path.GetFullPath(destRoot),
                    StringComparison.OrdinalIgnoreCase))
                return;

            var destState = ToolsInstallStateFile;
            if (!File.Exists(destState) && File.Exists(legacyState))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(destState)!);
                File.Copy(legacyState, destState, overwrite: false);
            }

            if (Directory.Exists(legacyTools))
            {
                // 旧 Bundled / Cache → 程序旁 Tools/Bundled
                var legacyBundled = Path.Combine(legacyTools, "Bundled");
                if (Directory.Exists(legacyBundled))
                {
                    Directory.CreateDirectory(ToolsBundledDirectory);
                    foreach (var file in Directory.EnumerateFiles(legacyBundled, "*.flytool", SearchOption.TopDirectoryOnly))
                    {
                        var dest = Path.Combine(ToolsBundledDirectory, Path.GetFileName(file));
                        if (!File.Exists(dest))
                            File.Copy(file, dest, overwrite: false);
                    }
                }

                var legacyCache = Path.Combine(legacyTools, "Cache");
                if (Directory.Exists(legacyCache))
                {
                    Directory.CreateDirectory(ToolsBundledDirectory);
                    foreach (var file in Directory.EnumerateFiles(legacyCache, "*.flytool", SearchOption.TopDirectoryOnly))
                    {
                        var dest = Path.Combine(ToolsBundledDirectory, Path.GetFileName(file));
                        if (!File.Exists(dest))
                            File.Copy(file, dest, overwrite: false);
                    }
                }

                // 旧布局：Tools/<id>/<ver>/ 或 Tools/Installed/<id>/<ver>/ → Installed/
                foreach (var idDir in Directory.EnumerateDirectories(legacyTools))
                {
                    var id = Path.GetFileName(idDir);
                    if (string.IsNullOrEmpty(id)
                        || id.Equals("Bundled", StringComparison.OrdinalIgnoreCase)
                        || id.Equals("Cache", StringComparison.OrdinalIgnoreCase))
                        continue;

                    if (id.Equals("Installed", StringComparison.OrdinalIgnoreCase))
                    {
                        foreach (var installedIdDir in Directory.EnumerateDirectories(idDir))
                        {
                            var toolId = Path.GetFileName(installedIdDir);
                            if (string.IsNullOrEmpty(toolId)) continue;
                            foreach (var verDir in Directory.EnumerateDirectories(installedIdDir))
                            {
                                var ver = Path.GetFileName(verDir);
                                if (string.IsNullOrEmpty(ver)) continue;
                                var dest = Path.Combine(ToolsInstalledDirectory, toolId, ver);
                                if (Directory.Exists(dest)) continue;
                                CopyDirectoryRecursive(verDir, dest);
                            }
                        }

                        continue;
                    }

                    foreach (var verDir in Directory.EnumerateDirectories(idDir))
                    {
                        var ver = Path.GetFileName(verDir);
                        if (string.IsNullOrEmpty(ver)) continue;
                        var dest = Path.Combine(ToolsInstalledDirectory, id, ver);
                        if (Directory.Exists(dest)) continue;
                        CopyDirectoryRecursive(verDir, dest);
                    }
                }
            }

            // 修正安装记录 Path 指向新目录
            if (File.Exists(destState))
            {
                var text = File.ReadAllText(destState);
                if (text.Contains(legacyTools.Replace('\\', '/'), StringComparison.OrdinalIgnoreCase)
                    || text.Contains(legacyTools, StringComparison.OrdinalIgnoreCase))
                {
                    text = text.Replace(legacyTools.Replace('\\', '/'), ToolsInstalledDirectory.Replace('\\', '/'));
                    text = text.Replace(legacyTools, ToolsInstalledDirectory);
                    File.WriteAllText(destState, text);
                }
            }

            // 旧版误落在 AppData Root 的工具偏好 → ToolData
            TryMigrateFile(
                Path.Combine(legacyRoot, "shared-devices-remember.json"),
                SharedDevicesRememberFile);
            TryMigrateFile(
                Path.Combine(legacyRoot, "shared-devices-selection.json"),
                SharedDevicesSelectionFile);

            // 迁移完成后删掉 Roaming 下错误的 Tools（个人配置 Root 其它文件不动）
            try
            {
                if (Directory.Exists(legacyTools))
                    Directory.Delete(legacyTools, recursive: true);
                if (File.Exists(legacyState))
                    File.Delete(legacyState);
            }
            catch
            {
                // 占用时下次启动再试
            }
        }
        catch
        {
            // 迁移失败不阻断
        }
    }

    private static void EnsureToolsTree(string toolsRoot)
    {
        ThrowIfForbiddenToolsPath(toolsRoot, nameof(EnsureToolsTree));
        Directory.CreateDirectory(toolsRoot);
        Directory.CreateDirectory(Path.Combine(toolsRoot, "Bundled"));
        Directory.CreateDirectory(Path.Combine(toolsRoot, "Installed"));
        Directory.CreateDirectory(Path.Combine(toolsRoot, "_native"));
        Directory.CreateDirectory(Path.Combine(toolsRoot, "ToolData"));
        TryMergeLegacyToolsCache(toolsRoot);
        TryCleanupOrphanedToolDirs(Path.Combine(toolsRoot, "Installed"));
    }

    private static void TryMigrateFile(string source, string dest)
    {
        try
        {
            if (!File.Exists(source) || File.Exists(dest)) return;
            var dir = Path.GetDirectoryName(dest);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);
            File.Copy(source, dest, overwrite: false);
            try { File.Delete(source); }
            catch { /* 占用则保留源，下次再迁 */ }
        }
        catch
        {
            // 迁移失败不阻断
        }
    }

    /// <summary>启动时尽力清理卸载/重装留下的 <c>.orphaned-*</c> 目录。</summary>
    private static void TryCleanupOrphanedToolDirs(string installedRoot)
    {
        try
        {
            if (!Directory.Exists(installedRoot)) return;
            foreach (var dir in Directory.EnumerateDirectories(installedRoot, ".orphaned-*", SearchOption.AllDirectories))
            {
                try { Directory.Delete(dir, recursive: true); }
                catch { /* 仍被占用则下次再试 */ }
            }
        }
        catch { /* ignore */ }
    }

    /// <summary>旧版 Tools/Cache/*.flytool 并入 Bundled 后删除 Cache 目录。</summary>
    private static void TryMergeLegacyToolsCache(string toolsRoot)
    {
        try
        {
            var cache = Path.Combine(toolsRoot, "Cache");
            if (!Directory.Exists(cache)) return;

            var bundled = Path.Combine(toolsRoot, "Bundled");
            Directory.CreateDirectory(bundled);
            foreach (var file in Directory.EnumerateFiles(cache, "*.flytool", SearchOption.TopDirectoryOnly))
            {
                var dest = Path.Combine(bundled, Path.GetFileName(file));
                if (!File.Exists(dest))
                    File.Copy(file, dest, overwrite: false);
            }

            try { Directory.Delete(cache, recursive: true); }
            catch
            {
                // 若删不净，至少不再依赖该目录
            }
        }
        catch
        {
            // 迁移失败不阻断
        }
    }

    private static void CopyDirectoryRecursive(string sourceDir, string destDir)
    {
        Directory.CreateDirectory(destDir);
        foreach (var file in Directory.EnumerateFiles(sourceDir))
        {
            var name = Path.GetFileName(file);
            var dest = Path.Combine(destDir, name);
            if (!File.Exists(dest))
                File.Copy(file, dest, overwrite: false);
        }

        foreach (var sub in Directory.EnumerateDirectories(sourceDir))
        {
            var name = Path.GetFileName(sub);
            if (string.IsNullOrEmpty(name)) continue;
            CopyDirectoryRecursive(sub, Path.Combine(destDir, name));
        }
    }
}
