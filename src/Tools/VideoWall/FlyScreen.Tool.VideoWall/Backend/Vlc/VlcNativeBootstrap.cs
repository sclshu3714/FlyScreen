using System.Linq;
using System.Runtime.InteropServices;
using FlyScreen.Services;
using LibVLCSharp.Shared;

namespace FlyScreen.Tool.VideoWall.Backend.Vlc;

/// <summary>
/// 解析 libvlc 原生库路径并执行 <see cref="Core.Initialize"/>（单进程只初始化一次）。
/// 工具经 ALC <c>LoadFromStream</c> 加载时 <see cref="Assembly.Location"/> 为空，
/// MUST 依赖宿主写入的安装目录或 <see cref="FlyScreenDataPaths.ToolsInstalledDirectory"/>。
/// <para>
/// Windows：原生库优先落在 <c>Tools/_native/libvlc/win-x64</c> 再 Initialize。
/// Android：见 <c>VlcNativeBootstrap.Android.cs</c> —— 绝对路径 System.load，短名 LoadLibrary 不可靠。
/// </para>
/// </summary>
internal static partial class VlcNativeBootstrap
{
    private const string InstallDirDataKey = "FlyScreen.Tool.InstallDir.video-wall";

    private static readonly object Gate = new();
    private static bool _initialized;
    private static bool _available;
    private static string? _nativeRootOverride;

    /// <summary>显式指定含原生库子目录的工具安装根目录（Windows 为 <c>libvlc/win-x64</c>）。</summary>
    public static void SetNativeRoot(string? installDir)
    {
        lock (Gate)
        {
            _nativeRootOverride = string.IsNullOrWhiteSpace(installDir) ? null : installDir.Trim();
            if (!_available)
                _initialized = false;
        }
    }

    public static bool TryEnsureInitialized()
    {
        lock (Gate)
        {
            if (_initialized)
                return _available;

            _initialized = true;
            try
            {
                if (OperatingSystem.IsAndroid())
                {
                    _available = TryInitializeAndroid();
                    return _available;
                }

                var dir = ResolveLibVlcDirectory();
                if (string.IsNullOrEmpty(dir))
                {
                    // 绝不退回参数化 Initialize()：那会按 DLL 搜索路径随机绑到一份无 plugins 的
                    // libvlc.dll，Initialize 成功、new LibVLC 却必失败。
                    _available = false;
                    AppLog.Warn("视频墙：未找到可用的 LibVLC 原生库目录（需 libvlc.dll + plugins）");
                    return _available;
                }

                Core.Initialize(dir);
                _available = SmokeTest(dir);
            }
            catch (Exception ex)
            {
                _available = false;
                AppLog.Warn($"视频墙：LibVLC Initialize 失败：{ex.Message}");
            }

            return _available;
        }
    }

    /// <summary>初始化后真起一个实例验证（plugins 缺失只会在这一刻暴露），让 IsAvailable 反映真实可用性。</summary>
    private static bool SmokeTest(string dir)
    {
        try
        {
            using var probe = new LibVLC("--intf=dummy", "--extraintf=", "--vout=dummy", "--aout=dummy", "--no-audio", "--quiet", "--verbose=-1");
            return true;
        }
        catch (Exception ex)
        {
            AppLog.Warn($"视频墙：LibVLC 初始化自检失败（{dir}）：{ex.Message}");
            return false;
        }
    }

    public static string? LastResolvedDirectory { get; private set; }

    private static string? ResolveLibVlcDirectory()
    {
        var rid = NativeRidFolder;
        var nativeFile = NativeLibFileName;

        // 1) 已有稳定缓存 → 直接用（不锁 Installed）
        var cached = NativeCacheLibVlcDir;
        if (IsUsableNativeDir(cached))
        {
            LastResolvedDirectory = cached;
            return cached;
        }

        // 2) 从安装目录候选找到源，拷入缓存后再 Initialize
        foreach (var root in EnumerateCandidateRoots())
        {
            var hit = FindLibVlcUnder(root);
            if (hit == null) continue;

            var seeded = TrySeedNativeCache(hit);
            if (!string.IsNullOrEmpty(seeded))
            {
                LastResolvedDirectory = seeded;
                return seeded;
            }

            // 拷贝失败则退回源路径（本进程仍可能锁 Installed，但至少能播）
            LastResolvedDirectory = hit;
            return hit;
        }

        LastResolvedDirectory = null;
        return null;
    }

    private static string NativeRidFolder
    {
        get
        {
            if (OperatingSystem.IsWindows())
                return "win-x64";
            if (OperatingSystem.IsAndroid())
            {
                return RuntimeInformation.ProcessArchitecture switch
                {
                    Architecture.Arm64 => "android-arm64",
                    Architecture.Arm => "android-arm",
                    Architecture.X64 => "android-x64",
                    _ => "android-arm64"
                };
            }

            return "win-x64";
        }
    }

    private static string NativeLibFileName
        => OperatingSystem.IsWindows() ? "libvlc.dll" : "libvlc.so";

    /// <summary>
    /// 目录是否可真正用于 <see cref="Core.Initialize"/>：
    /// 除了 <c>libvlc.dll</c>，Windows 上还必须有 <c>plugins</c>（缺 plugins 时 <c>libvlc_new</c> 返回 null，
    /// 抛 “Failed to perform instanciation on the native side”）。
    /// </summary>
    private static bool IsUsableNativeDir(string? dir)
    {
        if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
            return false;
        if (!File.Exists(Path.Combine(dir, NativeLibFileName)))
            return false;
        return !OperatingSystem.IsWindows() || Directory.Exists(Path.Combine(dir, "plugins"));
    }

    private static string NativeCacheLibVlcDir
        => Path.Combine(FlyScreenDataPaths.ToolsNativeDirectory, "libvlc", NativeRidFolder);

    private static string? TrySeedNativeCache(string sourceLibVlcDir)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(sourceLibVlcDir) || !Directory.Exists(sourceLibVlcDir))
                return null;

            var nativeFile = NativeLibFileName;
            var srcDll = Path.Combine(sourceLibVlcDir, nativeFile);
            if (!File.Exists(srcDll))
                return null;

            var dest = NativeCacheLibVlcDir;
            var stampPath = Path.Combine(FlyScreenDataPaths.ToolsNativeDirectory, "libvlc", "source.stamp");
            var stamp = $"{Path.GetFullPath(sourceLibVlcDir)}|{File.GetLastWriteTimeUtc(srcDll).Ticks}|{new FileInfo(srcDll).Length}";

            if (IsUsableNativeDir(dest)
                && File.Exists(stampPath)
                && string.Equals(File.ReadAllText(stampPath).Trim(), stamp, StringComparison.Ordinal))
                return dest;

            Directory.CreateDirectory(FlyScreenDataPaths.ToolsNativeDirectory);

            // 先清掉残缺/过期缓存再拷贝：被占用（别的进程正加载 libvlc.dll）时立刻放弃，
            // 不白拷 90MB staging，交给调用方直接用源目录。
            if (Directory.Exists(dest))
            {
                if (IsUsableNativeDir(dest)
                    && File.Exists(stampPath)
                    && string.Equals(File.ReadAllText(stampPath).Trim(), stamp, StringComparison.Ordinal))
                    return dest;

                try { Directory.Delete(dest, recursive: true); }
                catch (Exception ex)
                {
                    AppLog.Warn($"视频墙：旧原生库缓存不可删除，改用源目录：{ex.Message}");
                    return null;
                }
            }

            var staging = dest + ".staging-" + DateTime.UtcNow.Ticks;
            try
            {
                CopyDirectory(sourceLibVlcDir, staging);
                Directory.Move(staging, dest);
                Directory.CreateDirectory(Path.GetDirectoryName(stampPath)!);
                File.WriteAllText(stampPath, stamp);
                AppLog.Info($"视频墙：LibVLC 已缓存 → {dest}");
                return dest;
            }
            catch
            {
                try { if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true); }
                catch { /* ignore */ }
                throw;
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn($"视频墙：缓存 LibVLC 失败：{ex.Message}");
            return null;
        }
    }

    private static void CopyDirectory(string sourceDir, string destDir)
    {
        Directory.CreateDirectory(destDir);
        foreach (var file in Directory.EnumerateFiles(sourceDir))
        {
            var name = Path.GetFileName(file);
            File.Copy(file, Path.Combine(destDir, name), overwrite: true);
        }

        foreach (var dir in Directory.EnumerateDirectories(sourceDir))
        {
            var name = Path.GetFileName(dir);
            CopyDirectory(dir, Path.Combine(destDir, name));
        }
    }

    private static IEnumerable<string> EnumerateCandidateRoots()
    {
        var list = new List<string>();

        void Add(string? path)
        {
            if (string.IsNullOrWhiteSpace(path)) return;
            if (!list.Exists(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase)))
                list.Add(path);
        }

        Add(_nativeRootOverride);

        if (AppContext.GetData(InstallDirDataKey) is string fromHost)
            Add(fromHost);

        try
        {
            var installedRoot = Path.Combine(FlyScreenDataPaths.ToolsInstalledDirectory, "video-wall");
            if (Directory.Exists(installedRoot))
            {
                foreach (var verDir in Directory.EnumerateDirectories(installedRoot)
                             .Where(d => !Path.GetFileName(d).StartsWith(".orphaned-", StringComparison.OrdinalIgnoreCase))
                             .OrderByDescending(d => d, StringComparer.OrdinalIgnoreCase))
                    Add(verDir);
            }
        }
        catch { /* ignore */ }

        try
        {
            var asm = typeof(VlcNativeBootstrap).Assembly.Location;
            if (!string.IsNullOrWhiteSpace(asm))
                Add(Path.GetDirectoryName(asm));
        }
        catch { /* ignore */ }

        Add(AppContext.BaseDirectory.TrimEnd(
            Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));

        return list;
    }

    private static string? FindLibVlcUnder(string root)
    {
        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
            return null;

        var rid = NativeRidFolder;
        var candidates = new[]
        {
            Path.Combine(root, "libvlc", rid),
            Path.Combine(root, "runtimes", rid, "native"),
            root
        };

        return candidates.FirstOrDefault(IsUsableNativeDir);
    }
}
