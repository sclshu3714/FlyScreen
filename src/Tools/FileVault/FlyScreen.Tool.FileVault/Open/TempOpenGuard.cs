using System.Diagnostics;
using FlyScreen.Tool.FileVault.Store;

namespace FlyScreen.Tool.FileVault.Open;

/// <summary>将单个文件解密到受控临时目录并用系统默认程序打开；跟踪子进程，退出后擦除。</summary>
internal sealed class TempOpenGuard : IDisposable
{
    private readonly List<TrackedOpen> _temps = [];
    private readonly object _gate = new();

    private sealed class TrackedOpen
    {
        public required string Dir { get; init; }
        public Process? Process { get; set; }
    }

    public string OpenFile(VaultRepository repo, string entryId)
    {
        var entry = repo.Get(entryId) ?? throw new InvalidOperationException("条目不存在");
        if (entry.IsDir)
            throw new InvalidOperationException("不能打开目录");

        var baseRoot = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "FlyScreen", "Vaults", ".open");
        Directory.CreateDirectory(baseRoot);
        TryRestrictAcl(baseRoot);

        var dir = Path.Combine(baseRoot, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        TryRestrictAcl(dir);

        var ext = Path.GetExtension(entry.Name);
        var randomName = Guid.NewGuid().ToString("N") + ext;
        var dest = Path.Combine(dir, randomName);
        repo.ExportFile(entryId, dest, progress: null, CancellationToken.None);
        TryEncryptFile(dest);

        var tracked = new TrackedOpen { Dir = dir };
        lock (_gate) _temps.Add(tracked);

        try
        {
            var proc = Process.Start(new ProcessStartInfo
            {
                FileName = dest,
                UseShellExecute = true
            });
            tracked.Process = proc;
            if (proc != null)
            {
                _ = Task.Run(async () =>
                {
                    try
                    {
                        await proc.WaitForExitAsync().ConfigureAwait(false);
                    }
                    catch { /* ignore */ }
                    CleanupOne(tracked);
                });
            }
        }
        catch
        {
            // 仍返回路径，调用方可提示用户手动打开
        }

        return dest;
    }

    public void CleanupAll()
    {
        List<TrackedOpen> copy;
        lock (_gate)
        {
            copy = _temps.ToList();
            _temps.Clear();
        }
        foreach (var t in copy)
        {
            try { t.Process?.Dispose(); } catch { /* ignore */ }
            SecureDelete.DirectoryTree(t.Dir);
        }
    }

    public void Dispose() => CleanupAll();

    private void CleanupOne(TrackedOpen tracked)
    {
        lock (_gate)
        {
            _temps.Remove(tracked);
        }
        try { tracked.Process?.Dispose(); } catch { /* ignore */ }
        SecureDelete.DirectoryTree(tracked.Dir);
    }

    private static void TryRestrictAcl(string path)
    {
        if (!OperatingSystem.IsWindows()) return;
        try
        {
            var dirInfo = new DirectoryInfo(path);
            var security = dirInfo.GetAccessControl();
            security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
            foreach (System.Security.AccessControl.FileSystemAccessRule rule in
                     security.GetAccessRules(true, true, typeof(System.Security.Principal.NTAccount)))
                security.RemoveAccessRule(rule);

            var sid = System.Security.Principal.WindowsIdentity.GetCurrent().User;
            if (sid == null) return;
            security.AddAccessRule(new System.Security.AccessControl.FileSystemAccessRule(
                sid,
                System.Security.AccessControl.FileSystemRights.FullControl,
                System.Security.AccessControl.InheritanceFlags.ContainerInherit
                | System.Security.AccessControl.InheritanceFlags.ObjectInherit,
                System.Security.AccessControl.PropagationFlags.None,
                System.Security.AccessControl.AccessControlType.Allow));
            dirInfo.SetAccessControl(security);
        }
        catch
        {
            // ignore
        }
    }

    private static void TryEncryptFile(string path)
    {
        if (!OperatingSystem.IsWindows()) return;
        try { File.Encrypt(path); }
        catch { /* ignore */ }
    }
}
