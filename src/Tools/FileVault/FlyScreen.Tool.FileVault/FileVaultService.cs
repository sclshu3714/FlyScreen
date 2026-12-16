using System.Diagnostics;
using System.Reflection;
using FlyScreen.Helpers.Localization;
using FlyScreen.Models;
using FlyScreen.Tool.FileVault.Crypto;
using FlyScreen.Tool.FileVault.Mount;
using FlyScreen.Tool.FileVault.Open;
using FlyScreen.Tool.FileVault.Store;
using FlyScreen.ToolSdk;

namespace FlyScreen.Tool.FileVault;

public sealed class FileVaultService : IFileVaultService
{
    private readonly VaultRepository _repo = new();
    private readonly MaterializedVaultMount _mount;
    private readonly TempOpenGuard _tempOpen = new();
    private VaultSettingsStore? _settingsStore;
    private VaultSettingsDto _settings = new();
    private IToolHostServices? _host;
    private string? _currentFolderId;
    private bool _running;
    private CancellationTokenSource? _idleCts;
    private readonly List<string> _clipboard = new();
    private bool _clipboardCut;
    private VaultRecoveryMaterial? _pendingRecovery;
    private bool _sessionHooksAttached;
    private bool _deviceMissing;

    public FileVaultService()
    {
        _mount = new MaterializedVaultMount(_repo);
    }

    public bool IsRunning => _running;
    public bool HasVault => !string.IsNullOrEmpty(_settings.ActiveVaultRoot)
                            && VaultRepository.LooksLikeVault(_settings.ActiveVaultRoot!);
    public bool IsUnlocked => _repo.IsUnlocked;
    public bool LikelyHasEntries
    {
        get
        {
            if (IsUnlocked)
                return _repo.Entries.Values.Any(e => !e.IsDir);
            var n = _repo.Manifest?.EntryCount ?? 0;
            if (n > 0) return true;
            var root = VaultRoot;
            if (string.IsNullOrWhiteSpace(root) || !VaultRepository.LooksLikeVault(root))
                return false;
            try
            {
                if (string.IsNullOrEmpty(_repo.Root))
                    _repo.OpenLocked(root);
                return (_repo.Manifest?.EntryCount ?? 0) > 0;
            }
            catch
            {
                return false;
            }
        }
    }
    public string? VaultRoot => string.IsNullOrEmpty(_repo.Root) ? _settings.ActiveVaultRoot : _repo.Root;
    public string? MountPath => _mount.MountPath;
    public bool IsMounted => _mount.IsMounted;
    public bool HasClipboard => _clipboard.Count > 0;
    public string? CurrentFolderId => _currentFolderId;
    public string CurrentPathLabel
    {
        get
        {
            if (!IsUnlocked) return "/";
            if (string.IsNullOrEmpty(_currentFolderId)) return "/";
            try { return _repo.GetVirtualPath(_currentFolderId); }
            catch { return "/"; }
        }
    }
    public VaultSettingsDto Settings => _settings;
    public int FailedUnlockCount => _settings.UnlockFailCount;
    public bool CanOfferRecovery =>
        (_settings.UnlockFailCount >= 3 || _deviceMissing)
        && (_repo.Manifest?.IsV2 == true);
    public bool NeedsDeviceRebind => _repo.NeedsDeviceRebind;
    public VaultRecoveryMaterial? PendingRecoveryKey => _pendingRecovery;

    public event Action? SessionChanged;
    public event Action<VaultProgress>? ProgressChanged;

    public void AttachHost(IToolHostServices host)
    {
        _host = host;
        var data = host.GetToolDataDirectory(Services.Tools.ToolIds.FileVault);
        _settingsStore = new VaultSettingsStore(data);
        _settings = _settingsStore.Load();
        // 设备密钥走稳定 LocalAppData 路径；并把旧 Tools/ToolData/devices 迁过去
        var deviceStore = new DeviceKeyStore(data);
        TryImportDeviceKeysFromCommonBins(deviceStore);
        _repo.SetDeviceKeyStore(deviceStore);

        SweepPlaintextResidues();
        HookSessionEvents();

        if (!string.IsNullOrWhiteSpace(_settings.ActiveVaultRoot)
            && VaultRepository.LooksLikeVault(_settings.ActiveVaultRoot))
        {
            try { _repo.OpenLocked(_settings.ActiveVaultRoot); }
            catch { /* ignore */ }
        }
        else if (string.IsNullOrWhiteSpace(_settings.ActiveVaultRoot))
        {
            var legacy = Path.Combine(data, "vault");
            _settings.ActiveVaultRoot = VaultRepository.LooksLikeVault(legacy)
                ? legacy
                : Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "FlyScreen", "Vaults", "default");
            _settingsStore.Save(_settings);
        }
        Raise();
    }

    public void Start()
    {
        _running = true;
        SweepPlaintextResidues();
        _ = LockAsync();
    }

    public void Stop()
    {
        UnhookSessionEvents();
        _ = LockAsync();
        _running = false;
        Raise();
    }

    public string EnsureDefaultRoot()
    {
        if (string.IsNullOrWhiteSpace(_settings.ActiveVaultRoot))
        {
            _settings.ActiveVaultRoot = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "FlyScreen", "Vaults", "default");
            PersistSettings();
        }
        return _settings.ActiveVaultRoot!;
    }

    public async Task<VaultRecoveryMaterial> CreateVaultAsync(string root, string password, CancellationToken ct = default)
    {
        if (!VaultPasswordPolicy.TryValidate(password, out var errorKey))
            throw new ArgumentException(Loc.T(errorKey));

        await LockAsync(ct).ConfigureAwait(false);
        Directory.CreateDirectory(root);
        var material = _repo.Create(root, password);
        _settings.ActiveVaultRoot = Path.GetFullPath(root);
        _settings.UnlockFailCount = 0;
        _settings.UnlockBackoffUntilUtc = null;
        _settings.V2UnlockSuccessCount = 1;
        PersistSettings();
        _currentFolderId = null;
        _pendingRecovery = material;
        TouchIdle();
        if (_settings.AutoMount)
            await MountAsync(ct).ConfigureAwait(false);
        Raise();
        return material;
    }

    public Task<VaultRecoveryMaterial> CreateDefaultVaultAsync(string password, CancellationToken ct = default)
        => CreateVaultAsync(EnsureDefaultRoot(), password, ct);

    public void RollbackCreate()
    {
        try
        {
            if (_repo.IsUnlocked || !string.IsNullOrEmpty(_repo.Root))
                _repo.DestroyVault();
        }
        catch { /* ignore */ }
        _pendingRecovery = null;
        _settings.ActiveVaultRoot = null;
        PersistSettings();
        Raise();
    }

    public void ClearPendingRecoveryKey() => _pendingRecovery = null;

    /// <summary>仓库层用固定文本表示「口令/设备密钥不正确」；其它 UnauthorizedAccessException 来自文件系统。</summary>
    private static bool IsCredentialRejection(UnauthorizedAccessException ex) =>
        string.Equals(ex.Message, "解锁失败", StringComparison.Ordinal)
        || string.Equals(ex.Message, "device-missing", StringComparison.Ordinal);

    public Task OpenVaultAsync(string root, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        _repo.OpenLocked(root);
        _settings.ActiveVaultRoot = Path.GetFullPath(root);
        PersistSettings();
        _currentFolderId = null;
        Raise();
        return Task.CompletedTask;
    }

    public async Task UnlockAsync(string password, CancellationToken ct = default)
    {
        await EnforceUnlockBackoffAsync(ct).ConfigureAwait(false);

        if (string.IsNullOrEmpty(_repo.Root) && !string.IsNullOrWhiteSpace(_settings.ActiveVaultRoot))
            _repo.OpenLocked(_settings.ActiveVaultRoot!);

        var sw = Stopwatch.StartNew();
        try
        {
            _deviceMissing = false;
            _repo.Unlock(password);
            OnUnlockSucceeded();
            if (_repo.LastRecoveryMaterial != null)
                _pendingRecovery = _repo.LastRecoveryMaterial;

            _currentFolderId = null;
            TouchIdle();
            if (_settings.AutoMount)
                await MountAsync(ct).ConfigureAwait(false);
            Raise();
        }
        catch (UnauthorizedAccessException ex)
        {
            // 只有口令/密钥校验失败才算「解锁失败」；文件被占用、目录无权限等 IO 错误要暴露真实原因，
            // 否则用户只会反复看到「请稍后重试」，永远不知道是权限问题。
            if (!IsCredentialRejection(ex))
            {
                throw new UnauthorizedAccessException(
                    $"{Loc.T("Tool.FileVault.UnlockFailed")} {ex.Message}", ex);
            }

            await PadUnlockFailureDelayAsync(sw).ConfigureAwait(false);
            OnUnlockFailed();
            if (string.Equals(ex.Message, "device-missing", StringComparison.Ordinal))
            {
                _deviceMissing = true;
                Raise();
                throw new UnauthorizedAccessException(Loc.T("Tool.FileVault.DeviceMissing"));
            }
            throw new UnauthorizedAccessException(Loc.T("Tool.FileVault.UnlockFailed"));
        }
    }

    public async Task UnlockWithRecoveryAsync(string recoveryKey, CancellationToken ct = default)
    {
        await EnforceUnlockBackoffAsync(ct).ConfigureAwait(false);

        if (string.IsNullOrEmpty(_repo.Root) && !string.IsNullOrWhiteSpace(_settings.ActiveVaultRoot))
            _repo.OpenLocked(_settings.ActiveVaultRoot!);

        var sw = Stopwatch.StartNew();
        try
        {
            _repo.UnlockWithRecoveryKey(recoveryKey);
            OnUnlockSucceeded();
            _currentFolderId = null;
            TouchIdle();
            Raise();
        }
        catch (UnauthorizedAccessException ex)
        {
            if (!IsCredentialRejection(ex))
                throw new UnauthorizedAccessException(
                    $"{Loc.T("Tool.FileVault.UnlockFailed")} {ex.Message}", ex);

            await PadUnlockFailureDelayAsync(sw).ConfigureAwait(false);
            OnUnlockFailed();
            throw new UnauthorizedAccessException(Loc.T("Tool.FileVault.UnlockFailed"));
        }
    }

    public Task<VaultRecoveryMaterial> CompleteRebindAsync(string password, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (!VaultPasswordPolicy.TryValidate(password, out var errorKey))
            throw new ArgumentException(Loc.T(errorKey));
        var material = _repo.RebindDeviceAfterRecovery(password);
        _pendingRecovery = material;
        Raise();
        return Task.FromResult(material);
    }

    public async Task LockAsync(CancellationToken ct = default)
    {
        CancelIdle();
        await _mount.UnmountAsync().ConfigureAwait(false);
        _tempOpen.CleanupAll();
        _repo.Lock();
        _currentFolderId = null;
        Raise();
        await Task.CompletedTask.ConfigureAwait(false);
    }

    public IReadOnlyList<VaultEntryView> ListCurrent()
    {
        if (!IsUnlocked) return [];
        TouchIdle();
        return _repo.ListChildren(_currentFolderId);
    }

    public IReadOnlyList<PathBreadcrumbItem> GetPathSegments()
    {
        var root = new PathBreadcrumbItem
        {
            Id = null,
            Title = Loc.T("Tool.FileVault.BreadcrumbRoot"),
            ParentId = null
        };
        if (!IsUnlocked || string.IsNullOrEmpty(_currentFolderId))
            return [root];

        var chain = new List<PathBreadcrumbItem>();
        var cur = _currentFolderId;
        var guard = 0;
        while (!string.IsNullOrEmpty(cur) && guard++ < 256)
        {
            var e = _repo.Get(cur);
            if (e == null) break;
            chain.Add(new PathBreadcrumbItem
            {
                Id = e.Id,
                Title = e.Name,
                ParentId = e.ParentId
            });
            cur = e.ParentId;
        }
        chain.Reverse();
        chain.Insert(0, root);
        return chain;
    }

    public IReadOnlyList<VaultEntryView> ListFolders(string? parentId)
    {
        if (!IsUnlocked) return [];
        TouchIdle();
        return _repo.ListChildren(parentId).Where(e => e.IsDir).ToList();
    }

    public bool TryNavigatePath(string virtualPath)
    {
        if (!IsUnlocked) return false;
        if (!_repo.TryResolveVirtualPath(virtualPath, out var folderId))
            return false;
        NavigateTo(folderId);
        return true;
    }

    public void NavigateTo(string? folderId)
    {
        if (!IsUnlocked) return;
        if (folderId != null && _repo.Get(folderId) is not { IsDir: true })
            return;
        _currentFolderId = folderId;
        TouchIdle();
        Raise();
    }

    public void NavigateUp()
    {
        if (!IsUnlocked || string.IsNullOrEmpty(_currentFolderId)) return;
        var cur = _repo.Get(_currentFolderId);
        _currentFolderId = cur?.ParentId;
        TouchIdle();
        Raise();
    }

    public Task ImportPathsAsync(IEnumerable<string> paths, CancellationToken ct = default)
        => ImportPathsAsync(paths, _settings.SecureDeleteSource, ct);

    public async Task ImportPathsAsync(IEnumerable<string> paths, bool removeSource, CancellationToken ct = default)
    {
        EnsureUnlocked();
        var progress = new Progress<VaultProgress>(p => ProgressChanged?.Invoke(p));
        foreach (var path in paths)
        {
            ct.ThrowIfCancellationRequested();
            if (Directory.Exists(path))
                await ImportDirectoryAsync(path, _currentFolderId, removeSource, progress, ct).ConfigureAwait(false);
            else if (File.Exists(path))
                _repo.ImportFile(_currentFolderId, path, removeSource, progress, ct);
        }
        TouchIdle();
        if (_settings.AutoMount && IsMounted)
            await MountAsync(ct).ConfigureAwait(false);
        Raise();
    }

    public Task CreateNewAsync(VaultNewEntry entry, string? shortcutTarget = null, CancellationToken ct = default)
    {
        EnsureUnlocked();
        ct.ThrowIfCancellationRequested();
        if (entry.Kind == VaultNewKind.Folder)
        {
            var name = string.IsNullOrWhiteSpace(entry.SuggestedName) ? "新建文件夹" : entry.SuggestedName;
            _repo.CreateUniqueDirectory(_currentFolderId, name);
            TouchIdle();
            Raise();
            return Task.CompletedTask;
        }

        string? tempDir = null;
        try
        {
            tempDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "FlyScreen", "Vaults", ".tmp-new", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            var fileName = entry.Kind == VaultNewKind.Shortcut
                ? SanitizeFileName(Path.GetFileNameWithoutExtension(shortcutTarget ?? "") + ".lnk")
                : SanitizeFileName(entry.SuggestedName);
            if (string.IsNullOrWhiteSpace(fileName) || fileName == ".lnk")
                throw new InvalidOperationException("没有快捷方式目标");
            var path = Path.Combine(tempDir, fileName);
            if (entry.Kind == VaultNewKind.Shortcut)
                WriteShortcut(path, shortcutTarget ?? throw new InvalidOperationException("没有快捷方式目标"));
            else if (!string.IsNullOrEmpty(entry.TemplatePath) && File.Exists(entry.TemplatePath))
                File.Copy(entry.TemplatePath, path, overwrite: false);
            else
                File.WriteAllBytes(path, entry.TemplateBytes ?? []);
            var progress = new Progress<VaultProgress>(p => ProgressChanged?.Invoke(p));
            _repo.ImportFile(_currentFolderId, path, secureDeleteSource: false, progress, ct);
        }
        finally
        {
            if (tempDir != null)
                SecureDelete.DirectoryTree(tempDir);
        }
        TouchIdle();
        Raise();
        return Task.CompletedTask;
    }

    private static void WriteShortcut(string path, string target)
    {
        var shellType = Type.GetTypeFromProgID("WScript.Shell")
            ?? throw new InvalidOperationException("无法创建快捷方式");
        var shell = Activator.CreateInstance(shellType)!;
        var shortcut = shellType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, [path]);
        shortcut?.GetType().InvokeMember("TargetPath", BindingFlags.SetProperty, null, shortcut, [target]);
        shortcut?.GetType().InvokeMember("Save", BindingFlags.InvokeMethod, null, shortcut, null);
    }

    private static string SanitizeFileName(string name)
    {
        name = Path.GetFileName(name.Trim());
        foreach (var c in Path.GetInvalidFileNameChars())
            name = name.Replace(c, '_');
        return name;
    }

    public Task ExportSelectedAsync(string entryId, string destPath, CancellationToken ct = default)
    {
        EnsureUnlocked();
        var progress = new Progress<VaultProgress>(p => ProgressChanged?.Invoke(p));
        var entry = _repo.Get(entryId) ?? throw new InvalidOperationException("条目不存在");
        if (entry.IsDir)
            _repo.ExportTree(entryId, destPath, progress, ct);
        else
            _repo.ExportFile(entryId, destPath, progress, ct);
        TouchIdle();
        return Task.CompletedTask;
    }

    public Task DeleteAsync(string entryId, CancellationToken ct = default)
    {
        EnsureUnlocked();
        ct.ThrowIfCancellationRequested();
        _repo.DeleteEntry(entryId, recursive: true);
        TouchIdle();
        Raise();
        return Task.CompletedTask;
    }

    public Task RenameAsync(string entryId, string newName, CancellationToken ct = default)
    {
        EnsureUnlocked();
        ct.ThrowIfCancellationRequested();
        _repo.RenameEntry(entryId, newName);
        TouchIdle();
        Raise();
        return Task.CompletedTask;
    }

    public void StageClipboard(IReadOnlyList<string> entryIds, bool cut)
    {
        _clipboard.Clear();
        _clipboardCut = cut;
        if (entryIds == null) return;
        foreach (var id in entryIds)
        {
            if (!string.IsNullOrWhiteSpace(id))
                _clipboard.Add(id);
        }
    }

    public Task PasteAsync(CancellationToken ct = default)
    {
        EnsureUnlocked();
        if (_clipboard.Count == 0)
            return Task.CompletedTask;
        var ids = _clipboard.ToList();
        foreach (var id in ids)
        {
            ct.ThrowIfCancellationRequested();
            if (_clipboardCut)
                _repo.MoveEntry(id, _currentFolderId);
            else
                _repo.CopyEntry(id, _currentFolderId);
        }
        if (_clipboardCut)
            _clipboard.Clear();
        TouchIdle();
        Raise();
        return Task.CompletedTask;
    }

    public Task NewFolderAsync(string name, CancellationToken ct = default)
    {
        EnsureUnlocked();
        ct.ThrowIfCancellationRequested();
        _repo.EnsureDirectory(_currentFolderId, name);
        TouchIdle();
        Raise();
        return Task.CompletedTask;
    }

    public async Task OpenEntryAsync(string entryId, CancellationToken ct = default)
    {
        EnsureUnlocked();
        var entry = _repo.Get(entryId) ?? throw new InvalidOperationException("条目不存在");
        if (entry.IsDir)
        {
            NavigateTo(entryId);
            return;
        }

        var mounted = _mount.ResolveMountedPath(entryId);
        if (!string.IsNullOrEmpty(mounted) && File.Exists(mounted))
        {
            Process.Start(new ProcessStartInfo { FileName = mounted, UseShellExecute = true });
        }
        else
        {
            _tempOpen.OpenFile(_repo, entryId);
        }
        TouchIdle();
        await Task.CompletedTask.ConfigureAwait(false);
    }

    public async Task MountAsync(CancellationToken ct = default)
    {
        EnsureUnlocked();
        var progress = new Progress<VaultProgress>(p => ProgressChanged?.Invoke(p));
        await _mount.MountAsync(progress, ct).ConfigureAwait(false);
        TouchIdle();
        Raise();
    }

    public async Task UnmountAsync(CancellationToken ct = default)
    {
        await _mount.UnmountAsync().ConfigureAwait(false);
        Raise();
        await Task.CompletedTask.ConfigureAwait(false);
    }

    public Task OpenMountInExplorerAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (!IsMounted || string.IsNullOrEmpty(MountPath))
            throw new InvalidOperationException("尚未挂载");
        Process.Start(new ProcessStartInfo
        {
            FileName = MountPath,
            UseShellExecute = true
        });
        return Task.CompletedTask;
    }

    public async Task MigrateAsync(string destRoot, CancellationToken ct = default)
    {
        if (IsUnlocked)
            await LockAsync(ct).ConfigureAwait(false);
        var src = _settings.ActiveVaultRoot
                  ?? throw new InvalidOperationException("无活动保险箱");
        var progress = new Progress<VaultProgress>(p => ProgressChanged?.Invoke(p));
        await VaultMigrator.MigrateAsync(src, destRoot, progress, ct).ConfigureAwait(false);
        _settings.ActiveVaultRoot = Path.GetFullPath(destRoot);
        PersistSettings();
        _repo.OpenLocked(destRoot);
        Raise();
    }

    public async Task ExportBackupAsync(string flyVaultPath, CancellationToken ct = default)
    {
        if (IsUnlocked)
            await LockAsync(ct).ConfigureAwait(false);
        if (string.IsNullOrEmpty(_repo.Root))
        {
            if (string.IsNullOrWhiteSpace(_settings.ActiveVaultRoot))
                throw new InvalidOperationException("无活动保险箱");
            _repo.OpenLocked(_settings.ActiveVaultRoot!);
        }
        _repo.ExportArchive(flyVaultPath, ct);
        Raise();
        await Task.CompletedTask.ConfigureAwait(false);
    }

    public Task ImportBackupAsync(string flyVaultPath, string destRoot, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        VaultRepository.ImportArchive(flyVaultPath, destRoot);
        _settings.ActiveVaultRoot = Path.GetFullPath(destRoot);
        PersistSettings();
        _repo.OpenLocked(destRoot);
        Raise();
        return Task.CompletedTask;
    }

    public async Task ApplyUninstallActionAsync(
        VaultUninstallAction action,
        string? decryptDestDir,
        string? password,
        CancellationToken ct = default)
    {
        switch (action)
        {
            case VaultUninstallAction.Cancel:
                return;
            case VaultUninstallAction.KeepEncryptedUninstallTool:
                await LockAsync(ct).ConfigureAwait(false);
                return;
            case VaultUninstallAction.Destroy:
            {
                if (string.IsNullOrWhiteSpace(_settings.ActiveVaultRoot)
                    || !VaultRepository.LooksLikeVault(_settings.ActiveVaultRoot))
                {
                    _settings.ActiveVaultRoot = null;
                    PersistSettings();
                    return;
                }

                if (string.IsNullOrEmpty(_repo.Root)
                    || !string.Equals(
                        Path.GetFullPath(_repo.Root),
                        Path.GetFullPath(_settings.ActiveVaultRoot!),
                        StringComparison.OrdinalIgnoreCase))
                    _repo.OpenLocked(_settings.ActiveVaultRoot!);

                // 必须口令校验通过后才允许销毁（会话已解锁也要再验一次）
                if (string.IsNullOrEmpty(password))
                    throw new ArgumentException(Loc.T("Tool.FileVault.DestroyNeedPassword"));
                await Task.Run(() =>
                {
                    _repo.Unlock(password, migrateToV2: false);
                }, ct).ConfigureAwait(false);

                await LockAsync(ct).ConfigureAwait(false);
                _repo.OpenLocked(_settings.ActiveVaultRoot!);
                _repo.DestroyVault();
                _settings.ActiveVaultRoot = null;
                PersistSettings();
                return;
            }
            case VaultUninstallAction.DecryptAndKeep:
            {
                if (string.IsNullOrEmpty(_repo.Root))
                {
                    var root = _settings.ActiveVaultRoot;
                    if (string.IsNullOrWhiteSpace(root) || !VaultRepository.LooksLikeVault(root))
                        throw new InvalidOperationException("未找到有效的保险箱数据");
                    _repo.OpenLocked(root);
                }

                // 口令 KDF / 导出放到线程池，避免堵死 Maui/WPF UI
                await Task.Run(() =>
                {
                    if (!_repo.IsUnlocked)
                    {
                        if (string.IsNullOrEmpty(password))
                            throw new ArgumentException("需要密码以解密保留");
                        // 卸载导出勿触发 V1→V2 迁移
                        _repo.Unlock(password, migrateToV2: false);
                    }

                    var hasFiles = _repo.Entries.Values.Any(e => !e.IsDir);
                    if (!hasFiles)
                        return;

                    if (string.IsNullOrWhiteSpace(decryptDestDir))
                        throw new ArgumentException("保险箱内有文件，请指定解密输出目录（可粘贴路径）");
                    var dest = Path.GetFullPath(decryptDestDir);

                    var vaultRoot = Path.GetFullPath(_repo.Root);
                    if (dest.Equals(vaultRoot, StringComparison.OrdinalIgnoreCase)
                        || dest.StartsWith(
                            vaultRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                            + Path.DirectorySeparatorChar,
                            StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException("请选择保险箱目录以外的输出文件夹");

                    Directory.CreateDirectory(dest);
                    var progress = new Progress<VaultProgress>(p => ProgressChanged?.Invoke(p));
                    _repo.ExportTree(null, dest, progress, ct);
                }, ct).ConfigureAwait(false);

                _currentFolderId = null;
                await LockAsync(ct).ConfigureAwait(false);
                var destroyRoot = _settings.ActiveVaultRoot;
                if (!string.IsNullOrWhiteSpace(destroyRoot) && VaultRepository.LooksLikeVault(destroyRoot))
                {
                    try
                    {
                        _repo.OpenLocked(destroyRoot);
                        _repo.DestroyVault();
                    }
                    catch
                    {
                        // 明文已导出（或本为空库）；销毁失败不阻断卸载
                    }
                }

                _settings.ActiveVaultRoot = null;
                PersistSettings();
                return;
            }
            default:
                throw new ArgumentOutOfRangeException(nameof(action));
        }
    }

    public void UpdateSettings(Action<VaultSettingsDto> mutate)
    {
        mutate(_settings);
        PersistSettings();
        Raise();
    }

    private async Task ImportDirectoryAsync(
        string dirPath,
        string? parentId,
        bool removeSource,
        IProgress<VaultProgress> progress,
        CancellationToken ct)
    {
        var name = Path.GetFileName(dirPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        var folder = _repo.EnsureDirectory(parentId, name);
        foreach (var file in Directory.EnumerateFiles(dirPath))
        {
            ct.ThrowIfCancellationRequested();
            _repo.ImportFile(folder.Id, file, removeSource, progress, ct);
        }
        foreach (var sub in Directory.EnumerateDirectories(dirPath))
        {
            ct.ThrowIfCancellationRequested();
            await ImportDirectoryAsync(sub, folder.Id, removeSource, progress, ct).ConfigureAwait(false);
        }
        if (removeSource)
            SecureDelete.DirectoryTree(dirPath);
    }

    private void EnsureUnlocked()
    {
        if (!_repo.IsUnlocked)
            throw new InvalidOperationException("请先解锁保险箱");
    }

    private void PersistSettings() => _settingsStore?.Save(_settings);

    private void Raise() => SessionChanged?.Invoke();

    private void OnUnlockSucceeded()
    {
        _settings.UnlockFailCount = 0;
        _settings.UnlockBackoffUntilUtc = null;
        if (_repo.Manifest?.IsV2 == true)
        {
            _settings.V2UnlockSuccessCount = Math.Min(100, _settings.V2UnlockSuccessCount + 1);
            if (_settings.V2UnlockSuccessCount >= 2)
            {
                try { _repo.RemoveLegacySlot(); } catch { /* ignore */ }
            }
        }
        PersistSettings();
    }

    private void OnUnlockFailed()
    {
        _settings.UnlockFailCount = Math.Min(100, _settings.UnlockFailCount + 1);
        var delaySec = Math.Min(60, 1 << Math.Min(5, _settings.UnlockFailCount - 1));
        _settings.UnlockBackoffUntilUtc = DateTimeOffset.UtcNow.AddSeconds(delaySec).ToString("O");
        PersistSettings();
        Raise();
    }

    private async Task EnforceUnlockBackoffAsync(CancellationToken ct)
    {
        if (string.IsNullOrEmpty(_settings.UnlockBackoffUntilUtc)) return;
        if (!DateTimeOffset.TryParse(_settings.UnlockBackoffUntilUtc, out var until)) return;
        var wait = until - DateTimeOffset.UtcNow;
        if (wait > TimeSpan.Zero)
            await Task.Delay(wait, ct).ConfigureAwait(false);
    }

    private static async Task PadUnlockFailureDelayAsync(Stopwatch sw)
    {
        const int minMs = 150;
        const int maxMs = 200;
        var target = Random.Shared.Next(minMs, maxMs + 1);
        var remain = target - (int)sw.ElapsedMilliseconds;
        if (remain > 0)
            await Task.Delay(remain).ConfigureAwait(false);
    }

    private void TouchIdle()
    {
        CancelIdle();
        var minutes = Math.Clamp(_settings.IdleLockMinutes, 0, 24 * 60);
        if (minutes <= 0 || !IsUnlocked) return;
        _idleCts = new CancellationTokenSource();
        var token = _idleCts.Token;
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(TimeSpan.FromMinutes(minutes), token).ConfigureAwait(false);
                await LockAsync(CancellationToken.None).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { /* ignore */ }
        }, token);
    }

    private void CancelIdle()
    {
        try { _idleCts?.Cancel(); } catch { /* ignore */ }
        _idleCts?.Dispose();
        _idleCts = null;
    }

    private static void TryImportDeviceKeysFromCommonBins(DeviceKeyStore store)
    {
        try
        {
            var bases = new List<string>();
            var bd = AppContext.BaseDirectory;
            if (!string.IsNullOrEmpty(bd))
            {
                bases.Add(Path.Combine(bd, "Tools", "ToolData", "file-vault", "devices"));
                // Maui win-x64 等
                var parent = Directory.GetParent(bd.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                if (parent != null)
                    bases.Add(Path.Combine(parent.FullName, "Tools", "ToolData", "file-vault", "devices"));
            }
            foreach (var dir in bases.Distinct(StringComparer.OrdinalIgnoreCase))
                store.ImportLegacyDirectory(dir);
        }
        catch
        {
            // ignore
        }
    }

    private static void SweepPlaintextResidues()
    {
        try
        {
            var tempMount = Path.Combine(Path.GetTempPath(), "FlyScreenVaultMount");
            if (Directory.Exists(tempMount))
                SecureDelete.DirectoryTree(tempMount);
        }
        catch { /* ignore */ }

        try
        {
            var tempOpen = Path.Combine(Path.GetTempPath(), "FlyScreenVaultOpen");
            if (Directory.Exists(tempOpen))
                SecureDelete.DirectoryTree(tempOpen);
        }
        catch { /* ignore */ }

        try
        {
            var mountRoot = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "FlyScreen", "Vaults", ".mount");
            if (Directory.Exists(mountRoot))
                SecureDelete.DirectoryTree(mountRoot);
        }
        catch { /* ignore */ }

        try
        {
            var tmpNew = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "FlyScreen", "Vaults", ".tmp-new");
            if (Directory.Exists(tmpNew))
                SecureDelete.DirectoryTree(tmpNew);
        }
        catch { /* ignore */ }
    }

    private void HookSessionEvents()
    {
        if (_sessionHooksAttached || !OperatingSystem.IsWindows()) return;
        try
        {
            Microsoft.Win32.SystemEvents.SessionSwitch += OnSessionSwitch;
            Microsoft.Win32.SystemEvents.PowerModeChanged += OnPowerModeChanged;
            _sessionHooksAttached = true;
        }
        catch
        {
            // 服务会话等场景可能不可用
        }
    }

    private void UnhookSessionEvents()
    {
        if (!_sessionHooksAttached || !OperatingSystem.IsWindows()) return;
        try
        {
            Microsoft.Win32.SystemEvents.SessionSwitch -= OnSessionSwitch;
            Microsoft.Win32.SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        }
        catch { /* ignore */ }
        _sessionHooksAttached = false;
    }

    private void OnSessionSwitch(object sender, Microsoft.Win32.SessionSwitchEventArgs e)
    {
        if (e.Reason is Microsoft.Win32.SessionSwitchReason.SessionLock
            or Microsoft.Win32.SessionSwitchReason.SessionLogoff)
            _ = LockAsync();
    }

    private void OnPowerModeChanged(object sender, Microsoft.Win32.PowerModeChangedEventArgs e)
    {
        if (e.Mode == Microsoft.Win32.PowerModes.Suspend)
            _ = LockAsync();
    }
}
