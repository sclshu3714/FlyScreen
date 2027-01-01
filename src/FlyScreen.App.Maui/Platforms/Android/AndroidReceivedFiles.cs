#if ANDROID
using System.Security.Cryptography;
using Android.Content;
using Android.Media;
using Android.OS;
using FlyScreen.Services;
using Microsoft.Maui.ApplicationModel;
using Application = Android.App.Application;
using AxFileProvider = AndroidX.Core.Content.FileProvider;
using MediaUri = Android.Net.Uri;

namespace FlyScreen.AppMaui.Platforms.Android;

/// <summary>
/// 直传落盘后：File 直写的 Download 文件权限是 660，且 FUSE 上 system_server 读不到，
/// 小米安装器会报 packageInfo is null。改为私有缓存 + MediaStore 发布，APK 用 FileProvider 安装。
/// MediaStore 回读必须与源文件哈希一致，避免发布过程把安装包写坏。
/// </summary>
public static class AndroidReceivedFiles
{
    public static void OnFinalized(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            return;

        try
        {
            MakeWorldReadable(path);

            var isApk = path.EndsWith(".apk", StringComparison.OrdinalIgnoreCase);
            string? expectedHash = null;
            try { expectedHash = HashFile(path); }
            catch (Exception ex) { AppLog.Warn("计算接收文件哈希失败: " + ex.Message); }

            string? cacheCopy = null;
            if (isApk)
            {
                cacheCopy = CopyApkToCache(path);
                if (expectedHash == null || cacheCopy == null || !HashEqualsFile(cacheCopy, expectedHash))
                {
                    AppLog.Warn("安装包缓存副本校验失败: " + Path.GetFileName(path));
                    cacheCopy = null;
                }
            }

            var published = RepublishThroughMediaStore(path, cacheCopy ?? path, expectedHash);
            if (!published)
                ScanIntoMediaStore(path);

            if (isApk && cacheCopy != null)
            {
                var installPath = cacheCopy;
                MainThread.BeginInvokeOnMainThread(() =>
                {
                    var err = TryStartInstall(installPath);
                    if (!string.IsNullOrWhiteSpace(err))
                        AppLog.Warn(err);
                });
            }
            else if (isApk)
            {
                AppLog.Warn("接收到的 APK 无法校验，已跳过自动安装: " + Path.GetFileName(path));
            }
        }
        catch (Exception ex)
        {
            try { global::Android.Util.Log.Warn("FlyXfer", "finalize: " + ex.Message); } catch { /* ignore */ }
        }
    }

    /// <summary>拉起系统安装界面。成功返回 null，失败返回原因。</summary>
    public static string? TryStartInstall(string apkPath)
    {
        if (string.IsNullOrWhiteSpace(apkPath) || !File.Exists(apkPath))
        {
            var cached = FindCachedApk(Path.GetFileName(apkPath));
            if (cached == null)
                return "安装包不存在";
            apkPath = cached;
        }

        var ctx = Application.Context;
        if (ctx == null)
            return "Android Context 不可用";

        if (OperatingSystem.IsAndroidVersionAtLeast(26))
        {
            var pm = ctx.PackageManager;
            if (pm != null && !pm.CanRequestPackageInstalls())
            {
                try
                {
                    var settings = new Intent(global::Android.Provider.Settings.ActionManageUnknownAppSources);
                    settings.SetData(global::Android.Net.Uri.Parse("package:" + ctx.PackageName));
                    settings.AddFlags(ActivityFlags.NewTask);
                    ctx.StartActivity(settings);
                }
                catch { /* ignore */ }

                return "请先允许「安装未知应用」，然后再点一次安装包";
            }
        }

        try
        {
            var installPath = EnsureInstallableCopy(ctx, apkPath);
            var file = new Java.IO.File(installPath);
            var uri = AxFileProvider.GetUriForFile(ctx, ctx.PackageName + ".fileprovider", file);
            var intent = new Intent(Intent.ActionView);
            intent.SetDataAndType(uri, "application/vnd.android.package-archive");
            intent.ClipData = ClipData.NewRawUri("", uri);
            intent.AddFlags(ActivityFlags.GrantReadUriPermission | ActivityFlags.NewTask);
            var activity = Platform.CurrentActivity;
            if (activity != null)
                activity.StartActivity(intent);
            else
                ctx.StartActivity(intent);
            AppLog.Info("已打开安装界面: " + Path.GetFileName(apkPath));
            return null;
        }
        catch (Exception ex)
        {
            return "无法打开安装界面: " + ex.Message;
        }
    }

    private static bool RepublishThroughMediaStore(string path, string source, string? expectedHash)
    {
        var name = Path.GetFileName(path);
        if (string.IsNullOrWhiteSpace(name))
            return false;

        var parent = Path.GetDirectoryName(path) ?? "";
        var inbox = FlyScreenDataPaths.InboxDirectory;
        var underInbox = !string.IsNullOrWhiteSpace(inbox)
                         && parent.StartsWith(inbox.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                             StringComparison.OrdinalIgnoreCase);
        if (!underInbox)
            return false;

        if (string.IsNullOrWhiteSpace(source) || !File.Exists(source))
            source = path;

        string? staging = null;
        if (string.Equals(Path.GetFullPath(source), Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase))
        {
            staging = Path.Combine(Path.GetTempPath(), "fly-inbox-" + Guid.NewGuid().ToString("N") + Path.GetExtension(name));
            File.Copy(path, staging, overwrite: true);
            source = staging;
        }

        try
        {
            // 先删直写文件，避免 MediaStore 写成「name (1).apk」。失败则用校验过的副本还原。
            try { File.Delete(path); } catch { /* 删不掉则 MediaStore 可能写成 (1) */ }

            var mime = GuessMime(name);
            var uri = AndroidXuanniaoDownloads.PublishExistingToMediaStore(source, "Inbox", name, mime);
            if (uri == null || !MediaStoreMatches(uri, expectedHash, new FileInfo(source).Length))
            {
                if (uri != null)
                {
                    AppLog.Warn("MediaStore 回读校验失败: " + name);
                    try { Application.Context?.ContentResolver?.Delete(uri, null, null); } catch { /* ignore */ }
                }

                if (!File.Exists(path))
                    File.Copy(source, path, overwrite: true);
                MakeWorldReadable(path);
                return false;
            }

            AppLog.Info("MediaStore 回读校验通过: " + name);
            return true;
        }
        finally
        {
            if (staging != null)
            {
                try { if (File.Exists(staging)) File.Delete(staging); } catch { /* ignore */ }
            }
        }
    }

    private static bool MediaStoreMatches(MediaUri uri, string? expectedHash, long expectedLength)
    {
        try
        {
            var resolved = AndroidXuanniaoDownloads.TryResolveMediaStorePath(uri);
            if (!string.IsNullOrWhiteSpace(resolved) && File.Exists(resolved))
            {
                if (new FileInfo(resolved).Length != expectedLength)
                    return false;
                return HashEqualsFile(resolved, expectedHash);
            }

            var resolver = Application.Context?.ContentResolver;
            if (resolver == null) return false;
            using var input = resolver.OpenInputStream(uri);
            if (input == null) return false;
            using var sha = SHA256.Create();
            var actual = Convert.ToHexString(sha.ComputeHash(input)).ToLowerInvariant();
            if (string.IsNullOrWhiteSpace(expectedHash))
                return true;
            return string.Equals(actual, expectedHash, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex)
        {
            AppLog.Warn("MediaStore 回读失败: " + ex.Message);
            return false;
        }
    }

    private static string? CopyApkToCache(string apkPath)
    {
        try
        {
            var ctx = Application.Context;
            var dir = Path.Combine(ctx?.CacheDir?.AbsolutePath ?? Path.GetTempPath(), "updates");
            Directory.CreateDirectory(dir);
            var dest = Path.Combine(dir, Path.GetFileName(apkPath));
            File.Copy(apkPath, dest, overwrite: true);
            if (new FileInfo(dest).Length != new FileInfo(apkPath).Length)
                return null;
            return dest;
        }
        catch (Exception ex)
        {
            AppLog.Warn("复制安装包到缓存失败: " + ex.Message);
            return null;
        }
    }

    private static string? FindCachedApk(string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName)) return null;
        try
        {
            var ctx = Application.Context;
            var dir = Path.Combine(ctx?.CacheDir?.AbsolutePath ?? Path.GetTempPath(), "updates");
            var dest = Path.Combine(dir, fileName);
            return File.Exists(dest) ? dest : null;
        }
        catch
        {
            return null;
        }
    }

    private static string EnsureInstallableCopy(Context ctx, string apkPath)
    {
        var cached = FindCachedApk(Path.GetFileName(apkPath));
        if (!string.IsNullOrEmpty(cached))
            return cached;

        try
        {
            var probe = AxFileProvider.GetUriForFile(
                ctx, ctx.PackageName + ".fileprovider", new Java.IO.File(apkPath));
            if (probe != null)
                return apkPath;
        }
        catch
        {
            /* 路径不在 FileProvider 根下，拷到 cache/updates */
        }

        return CopyApkToCache(apkPath) ?? apkPath;
    }

    private static bool HashEqualsFile(string path, string? expectedHash)
    {
        if (string.IsNullOrWhiteSpace(expectedHash) || !File.Exists(path))
            return string.IsNullOrWhiteSpace(expectedHash) && File.Exists(path);
        try
        {
            return string.Equals(HashFile(path), expectedHash, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    private static string HashFile(string path)
    {
        using var fs = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(fs)).ToLowerInvariant();
    }

    private static void MakeWorldReadable(string path)
    {
        try
        {
            var file = new Java.IO.File(path);
            file.SetReadable(true, false);
            file.SetWritable(true, true);
        }
        catch { /* ignore */ }

        try
        {
            File.SetUnixFileMode(
                path,
                UnixFileMode.UserRead | UnixFileMode.UserWrite
                | UnixFileMode.GroupRead | UnixFileMode.OtherRead);
        }
        catch { /* ignore */ }
    }

    private static void ScanIntoMediaStore(string path)
    {
        var ctx = Application.Context;
        if (ctx == null) return;

        var mime = GuessMime(path);
        MediaScannerConnection.ScanFile(ctx, [path], [mime], null);
    }

    private static string GuessMime(string path)
    {
        var ext = Path.GetExtension(path);
        if (ext.Equals(".apk", StringComparison.OrdinalIgnoreCase))
            return "application/vnd.android.package-archive";
        if (ext.Equals(".png", StringComparison.OrdinalIgnoreCase))
            return "image/png";
        if (ext.Equals(".jpg", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".jpeg", StringComparison.OrdinalIgnoreCase))
            return "image/jpeg";
        if (ext.Equals(".txt", StringComparison.OrdinalIgnoreCase))
            return "text/plain";
        return "application/octet-stream";
    }
}
#endif
