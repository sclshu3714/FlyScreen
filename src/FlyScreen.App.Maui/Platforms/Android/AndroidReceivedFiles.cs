#if ANDROID
using Android.Content;
using Android.Media;
using Android.OS;
using FlyScreen.Services;
using Application = Android.App.Application;
using AxFileProvider = AndroidX.Core.Content.FileProvider;

namespace FlyScreen.AppMaui.Platforms.Android;

/// <summary>
/// 直传/收件箱落盘后：放开读权限、扫进 MediaStore，APK 用 FileProvider 拉起安装。
/// 小米等机型对第三方 File 直写的 Download 文件，点开会报 packageInfo is null。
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
            ScanIntoMediaStore(path);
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
            return "安装包不存在";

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
            MakeWorldReadable(apkPath);
            var installPath = EnsureInstallableCopy(ctx, apkPath);
            var file = new Java.IO.File(installPath);
            var uri = AxFileProvider.GetUriForFile(ctx, ctx.PackageName + ".fileprovider", file);
            var intent = new Intent(Intent.ActionView);
            intent.SetDataAndType(uri, "application/vnd.android.package-archive");
            intent.AddFlags(ActivityFlags.GrantReadUriPermission | ActivityFlags.NewTask);
            ctx.StartActivity(intent);
            AppLog.Info("已打开安装界面: " + Path.GetFileName(apkPath));
            return null;
        }
        catch (Exception ex)
        {
            return "无法打开安装界面: " + ex.Message;
        }
    }

    private static string EnsureInstallableCopy(Context ctx, string apkPath)
    {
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

        var dir = Path.Combine(ctx.CacheDir?.AbsolutePath ?? Path.GetTempPath(), "updates");
        Directory.CreateDirectory(dir);
        var dest = Path.Combine(dir, Path.GetFileName(apkPath));
        File.Copy(apkPath, dest, overwrite: true);
        MakeWorldReadable(dest);
        return dest;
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
