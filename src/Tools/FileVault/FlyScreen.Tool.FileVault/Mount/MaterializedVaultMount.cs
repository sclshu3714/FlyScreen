using System.Security.AccessControl;
using System.Security.Principal;
using FlyScreen.Tool.FileVault.Store;

namespace FlyScreen.Tool.FileVault.Mount;

/// <summary>
/// 解锁后将保险箱物化到 ACL 收紧的挂载目录，供系统程序打开；
/// 锁定时安全擦除。不依赖第三方虚拟盘驱动。
/// </summary>
internal sealed class MaterializedVaultMount : IDisposable
{
    private readonly VaultRepository _repo;
    private string? _mountRoot;
    private CancellationTokenSource? _cts;
    private Task? _syncTask;

    public MaterializedVaultMount(VaultRepository repo) => _repo = repo;

    public bool IsMounted => !string.IsNullOrEmpty(_mountRoot) && Directory.Exists(_mountRoot);
    public string? MountPath => _mountRoot;

    public async Task MountAsync(IProgress<VaultProgress>? progress, CancellationToken ct)
    {
        await UnmountAsync().ConfigureAwait(false);
        if (!_repo.IsUnlocked || string.IsNullOrEmpty(_repo.Root))
            throw new InvalidOperationException("请先解锁");

        var vaultId = _repo.Manifest?.VaultId ?? "default";
        _mountRoot = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "FlyScreen", "Vaults", ".mount", vaultId);
        if (Directory.Exists(_mountRoot))
            SecureDelete.DirectoryTree(_mountRoot);
        Directory.CreateDirectory(_mountRoot);
        TryRestrictAcl(_mountRoot);

        _cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var token = _cts.Token;
        _syncTask = Task.Run(() =>
        {
            _repo.ExportTree(null, _mountRoot, progress, token);
            TryEncryptTree(_mountRoot);
        }, token);
        await _syncTask.ConfigureAwait(false);
    }

    public async Task UnmountAsync()
    {
        try { _cts?.Cancel(); } catch { /* ignore */ }
        if (_syncTask != null)
        {
            try { await _syncTask.ConfigureAwait(false); }
            catch { /* ignore */ }
        }
        _syncTask = null;
        _cts?.Dispose();
        _cts = null;

        if (!string.IsNullOrEmpty(_mountRoot))
        {
            SecureDelete.DirectoryTree(_mountRoot);
            _mountRoot = null;
        }
    }

    public string? ResolveMountedPath(string entryId)
    {
        if (!IsMounted) return null;
        try
        {
            var virt = _repo.GetVirtualPath(entryId);
            if (string.IsNullOrEmpty(virt) || virt == "/") return _mountRoot;
            var rel = virt.Trim('/').Replace('/', Path.DirectorySeparatorChar);
            var full = Path.Combine(_mountRoot!, rel);
            return File.Exists(full) || Directory.Exists(full) ? full : null;
        }
        catch
        {
            return null;
        }
    }

    public void Dispose() => UnmountAsync().GetAwaiter().GetResult();

    private static void TryRestrictAcl(string path)
    {
        if (!OperatingSystem.IsWindows()) return;
        try
        {
            var dirInfo = new DirectoryInfo(path);
            var security = dirInfo.GetAccessControl();
            security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);

            foreach (FileSystemAccessRule rule in security.GetAccessRules(true, true, typeof(NTAccount)))
                security.RemoveAccessRule(rule);

            var sid = WindowsIdentity.GetCurrent().User
                      ?? throw new InvalidOperationException("无当前用户 SID");
            security.AddAccessRule(new FileSystemAccessRule(
                sid,
                FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                PropagationFlags.None,
                AccessControlType.Allow));

            // 显式拒绝 Everyone
            var everyone = new SecurityIdentifier(WellKnownSidType.WorldSid, null);
            security.AddAccessRule(new FileSystemAccessRule(
                everyone,
                FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                PropagationFlags.None,
                AccessControlType.Deny));

            dirInfo.SetAccessControl(security);
        }
        catch
        {
            // MSIX / 权限不足时降级为默认 ACL
        }
    }

    private static void TryEncryptTree(string root)
    {
        if (!OperatingSystem.IsWindows()) return;
        try
        {
            foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
            {
                try { File.Encrypt(file); }
                catch { /* 服务账户 / 未启用 EFS 时降级为仅 ACL */ }
            }
        }
        catch
        {
            // ignore
        }
    }
}
