using System.IO.Compression;
using System.Reflection;
using FlyScreen.ScreenExtend;

namespace FlyScreen.LockInput;

/// <summary>
/// 玄鸟·守护运行包：多文件自包含目录（服务 / 锁屏输入 / 拓扑收拢三个宿主）或旧版单文件 exe。
/// 任务管理器按各宿主的 FileDescription 显示不同名称。
/// </summary>
public static class GuardPayload
{
    private const long SingleFileMinBytes = 5L * 1024 * 1024;

    public static string DeployedServiceExePath
        => Path.Combine(GuardRuntimeState.GuardDirectory, LockScreenInputProtocol.ExeName);

    public static string? EnsureDeployed(bool forceRewrite = false)
    {
        try
        {
            var destDir = GuardRuntimeState.GuardDirectory;
            var destExe = Path.Combine(destDir, LockScreenInputProtocol.ExeName);

            if (!forceRewrite && IsDeployedCurrent())
                return File.Exists(destExe) ? destExe : null;

            if (TryCopyBesidePayload(destDir) && PayloadLooksRunnable(destDir))
            {
                WriteDeployMarker();
                return destExe;
            }

            using var src = OpenSeekableBundledStream();
            if (src == null)
                return PayloadLooksRunnable(destDir) ? destExe : null;

            if (IsZip(src))
            {
                ExtractZip(src, destDir);
            }
            else
            {
                WriteStreamToFile(src, destExe);
            }

            if (!PayloadLooksRunnable(destDir))
                return File.Exists(destExe) ? destExe : null;

            WriteDeployMarker();
            return destExe;
        }
        catch
        {
            var destExe = DeployedServiceExePath;
            return File.Exists(destExe) ? destExe : null;
        }
    }

    public static bool IsDeployedCurrent()
    {
        try
        {
            var destDir = GuardRuntimeState.GuardDirectory;
            if (!PayloadLooksRunnable(destDir))
                return false;
            if (!File.Exists(DeployMarkerPath))
                return false;

            var marker = File.ReadAllText(DeployMarkerPath).Trim();
            if (!string.Equals(marker, CurrentStamp(), StringComparison.Ordinal))
                return false;

            if (LooksLikeMultiFile(destDir))
            {
                return File.Exists(Path.Combine(destDir, LockScreenInputProtocol.AgentExeName))
                    && File.Exists(Path.Combine(destDir, LockScreenInputProtocol.TopologyExeName));
            }

            return true;
        }
        catch
        {
            return false;
        }
    }

    public static string CurrentStamp()
    {
        var ver = typeof(LockScreenInputServiceControl).Assembly.GetName().Version?.ToString() ?? "0";
        long len = 0;
        try
        {
            using var s = OpenSeekableBundledStream();
            if (s != null) len = s.Length;
        }
        catch { /* ignore */ }

        return ver + ":" + len.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    public static string ResolveAgentExe(string serviceExe)
        => ResolveRoleExe(serviceExe, LockScreenInputProtocol.AgentExeName);

    public static string ResolveTopologyExe(string serviceExe)
        => ResolveRoleExe(serviceExe, LockScreenInputProtocol.TopologyExeName);

    public static Stream? OpenSeekableBundledStream()
    {
        var src = OpenBundledStream();
        if (src == null)
            return null;
        if (src.CanSeek)
            return src;

        var ms = new MemoryStream();
        src.CopyTo(ms);
        src.Dispose();
        ms.Position = 0;
        return ms;
    }

    public static Stream? OpenBundledStream()
    {
        var names = new[]
        {
            LockScreenInputProtocol.BinName,
            LockScreenInputProtocol.ExeName,
            LockScreenInputProtocol.LegacyBinName,
            LockScreenInputProtocol.LegacyExeName,
            DisplayTopologyWatchdog.LegacyGuardBinName,
            DisplayTopologyWatchdog.LegacyGuardExeName
        };

        foreach (var asm in new[] { Assembly.GetEntryAssembly(), typeof(LockScreenInputServiceControl).Assembly })
        {
            if (asm == null) continue;
            try
            {
                foreach (var name in asm.GetManifestResourceNames())
                {
                    foreach (var want in names)
                    {
                        if (name.EndsWith(want, StringComparison.OrdinalIgnoreCase))
                        {
                            var s = asm.GetManifestResourceStream(name);
                            if (s != null) return s;
                        }
                    }
                }
            }
            catch { /* next */ }
        }

        foreach (var dir in CandidateDirs())
        {
            foreach (var name in names)
            {
                var path = Path.Combine(dir, name);
                if (File.Exists(path))
                    return File.OpenRead(path);
            }
        }

        return null;
    }

    private static string ResolveRoleExe(string serviceExe, string roleExeName)
    {
        try
        {
            var dir = Path.GetDirectoryName(serviceExe);
            if (!string.IsNullOrEmpty(dir))
            {
                var role = Path.Combine(dir, roleExeName);
                if (File.Exists(role))
                    return role;
            }
        }
        catch { /* fallback */ }

        return serviceExe;
    }

    private static bool TryCopyBesidePayload(string destDir)
    {
        foreach (var dir in CandidateDirs())
        {
            var folder = Path.Combine(dir, LockScreenInputProtocol.PayloadFolderName);
            if (LooksLikeMultiFile(folder) && PayloadLooksRunnable(folder))
            {
                CopyPayloadFiles(folder, destDir);
                return PayloadLooksRunnable(destDir);
            }

            var besideExe = Path.Combine(dir, LockScreenInputProtocol.ExeName);
            if (File.Exists(besideExe) && IsLegacySingleFile(besideExe))
            {
                CopyFile(besideExe, Path.Combine(destDir, LockScreenInputProtocol.ExeName));
                return File.Exists(Path.Combine(destDir, LockScreenInputProtocol.ExeName));
            }
        }

        return false;
    }

    private static IEnumerable<string> CandidateDirs()
    {
        var dirs = new List<string>();
        void Add(string? d)
        {
            if (string.IsNullOrWhiteSpace(d)) return;
            try
            {
                d = Path.GetFullPath(d);
                if (!dirs.Contains(d, StringComparer.OrdinalIgnoreCase))
                    dirs.Add(d);
            }
            catch { /* ignore */ }
        }

        Add(AppContext.BaseDirectory);
        Add(Path.GetDirectoryName(Environment.ProcessPath));
        try { Add(Path.GetDirectoryName(typeof(LockScreenInputServiceControl).Assembly.Location)); }
        catch { /* ignore */ }
        return dirs;
    }

    private static void CopyPayloadFiles(string srcDir, string destDir)
    {
        Directory.CreateDirectory(destDir);
        foreach (var file in Directory.EnumerateFiles(srcDir))
        {
            var name = Path.GetFileName(file);
            if (name.EndsWith(".pdb", StringComparison.OrdinalIgnoreCase))
                continue;
            if (name.EndsWith(".bin", StringComparison.OrdinalIgnoreCase))
                continue;
            CopyFile(file, Path.Combine(destDir, name));
        }
    }

    private static void ExtractZip(Stream src, string destDir)
    {
        Directory.CreateDirectory(destDir);
        if (src.CanSeek) src.Position = 0;
        using var zip = new ZipArchive(src, ZipArchiveMode.Read, leaveOpen: true);
        foreach (var entry in zip.Entries)
        {
            if (string.IsNullOrEmpty(entry.Name))
                continue;
            if (entry.Name.EndsWith(".pdb", StringComparison.OrdinalIgnoreCase))
                continue;

            var dest = Path.Combine(destDir, entry.Name);
            var tmp = dest + ".tmp";
            try
            {
                entry.ExtractToFile(tmp, overwrite: true);
                ReplaceFile(tmp, dest);
            }
            catch
            {
                try { if (File.Exists(tmp)) File.Delete(tmp); } catch { /* ignore */ }
            }
        }
    }

    private static void WriteStreamToFile(Stream src, string dest)
    {
        if (src.CanSeek) src.Position = 0;
        var tmp = dest + ".tmp";
        using (var fs = File.Create(tmp))
            src.CopyTo(fs);
        ReplaceFile(tmp, dest);
    }

    private static void CopyFile(string src, string dest)
    {
        try
        {
            var tmp = dest + ".tmp";
            File.Copy(src, tmp, overwrite: true);
            ReplaceFile(tmp, dest);
        }
        catch { /* ignore locked */ }
    }

    private static void ReplaceFile(string tmp, string dest)
    {
        try
        {
            if (File.Exists(dest))
                File.Delete(dest);
        }
        catch
        {
            try { File.Delete(tmp); } catch { /* ignore */ }
            return;
        }

        File.Move(tmp, dest);
    }

    private static bool PayloadLooksRunnable(string dir)
    {
        try
        {
            var exe = Path.Combine(dir, LockScreenInputProtocol.ExeName);
            if (!File.Exists(exe))
                return false;
            if (LooksLikeMultiFile(dir))
                return File.Exists(Path.Combine(dir, "FlyScreen.Guard.dll"));
            return IsLegacySingleFile(exe);
        }
        catch
        {
            return false;
        }
    }

    private static bool LooksLikeMultiFile(string dir)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
                return false;
            return File.Exists(Path.Combine(dir, "FlyScreen.Guard.dll"))
                || File.Exists(Path.Combine(dir, LockScreenInputProtocol.AgentExeName));
        }
        catch
        {
            return false;
        }
    }

    private static bool IsLegacySingleFile(string exe)
    {
        try { return new FileInfo(exe).Length >= SingleFileMinBytes; }
        catch { return false; }
    }

    private static bool IsZip(Stream src)
    {
        if (!src.CanSeek)
            return false;
        var pos = src.Position;
        try
        {
            var b0 = src.ReadByte();
            var b1 = src.ReadByte();
            return b0 == 'P' && b1 == 'K';
        }
        finally
        {
            src.Position = pos;
        }
    }

    private static string DeployMarkerPath => DeployedServiceExePath + ".ver";

    private static void WriteDeployMarker()
    {
        try { File.WriteAllText(DeployMarkerPath, CurrentStamp()); }
        catch { /* ignore */ }
    }
}
