using Android.Content;
using Android.Util;
using FlyScreen.AppMaui.Services;

namespace FlyScreen.AppMaui.Platforms.Android;

/// <summary>
/// 手机端权限引导。
/// 系统限制：悬浮窗（显示在其他应用上层）与无障碍服务都不允许安装包在安装时预授权，
/// 只有系统签名 / 设备管理员(Device Owner) / adb appops 能免手动；普通 APK 只能由用户在
/// 系统页开启一次。所以这里做「首次启动一次性引导 + 全程状态检测」：
/// · 通知权限(Android 13+)直接弹系统授权框，等同装完即授权；
/// · 通知注入默认开启，装好就有后台保活通知；
/// · 悬浮窗、无障碍各提示一次并直接跳到对应系统页，回来立即检测结果。
/// </summary>
internal static class AndroidPhoneSetup
{
    private const string PrefNotifyDefault = "phone.notify.default.v1";
    private const string PrefGuideDone = "phone.guide.v1";
    private const string TagLog = "AndroidPhoneSetup";

    private static bool _guideActive;
    private static bool _askedOverlay;
    private static bool _askedA11y;

    /// <summary>「显示在其他应用上层」是否已授权。</summary>
    internal static bool OverlayGranted
    {
        get
        {
            try
            {
                var ctx = global::Android.App.Application.Context;
                return ctx != null && global::Android.Provider.Settings.CanDrawOverlays(ctx);
            }
            catch
            {
                return false;
            }
        }
    }

    /// <summary>跳到本应用的「显示在其他应用上层」系统页。</summary>
    internal static void OpenOverlaySettings()
    {
        try
        {
            var ctx = global::Android.App.Application.Context;
            if (ctx == null) return;
            var uri = global::Android.Net.Uri.Parse("package:" + ctx.PackageName);
            var intent = new Intent(global::Android.Provider.Settings.ActionManageOverlayPermission, uri);
            intent.AddFlags(ActivityFlags.NewTask);
            ctx.StartActivity(intent);
        }
        catch (Exception ex)
        {
            Log.Warn(TagLog, "open overlay settings: " + ex.Message);
        }
    }

    /// <summary>通知注入默认开启：只在本次安装第一次运行时写一次，之后尊重用户选择。</summary>
    internal static void EnsureNotificationInjectDefault()
    {
        try
        {
            if (Preferences.Default.Get(PrefNotifyDefault, false)) return;
            var host = MauiAppHost.EnsureCreated();
            host.Settings.NotificationInject = true;
            host.Settings.Save();
            Preferences.Default.Set(PrefNotifyDefault, true);
        }
        catch (Exception ex)
        {
            Log.Warn(TagLog, "notify default: " + ex.Message);
        }
    }

    /// <summary>Android 13+ 通知权限：首次启动直接弹系统框。</summary>
    internal static async Task EnsureNotificationPermissionAsync()
    {
        try
        {
            if (!OperatingSystem.IsAndroidVersionAtLeast(33)) return;
            if (await Permissions.CheckStatusAsync<Permissions.PostNotifications>() == PermissionStatus.Granted)
                return;
            await Permissions.RequestAsync<Permissions.PostNotifications>();
        }
        catch (Exception ex)
        {
            Log.Warn(TagLog, "notify permission: " + ex.Message);
        }
    }

    /// <summary>首次启动调用：通知即时授权，随后逐项引导悬浮窗 / 无障碍。</summary>
    internal static void RunFirstLaunch(Page? page)
    {
        if (page == null) return;
        if (Preferences.Default.Get(PrefGuideDone, false)) return;
        _guideActive = true;
        MainThread.BeginInvokeOnMainThread(async () =>
        {
            await EnsureNotificationPermissionAsync();
            await NextStepAsync(page);
        });
    }

    /// <summary>从系统设置页返回继续引导（未在引导中时什么也不做）。</summary>
    internal static void OnResume(Page? page)
    {
        if (!_guideActive || page == null) return;
        MainThread.BeginInvokeOnMainThread(async () =>
        {
            // 等系统把权限状态刷过来
            await Task.Delay(600);
            await NextStepAsync(page);
        });
    }

    private static async Task NextStepAsync(Page page)
    {
        try
        {
            if (!OverlayGranted && !_askedOverlay)
            {
                _askedOverlay = true;
                var go = await page.DisplayAlertAsync(
                    "开启悬浮窗权限",
                    "电脑鼠标控制手机、远程指针显示需要「显示在其他应用上层」。\n"
                    + "系统不允许安装包预授权，这里直接跳到该开关，打开后返回即可自动继续。",
                    "去开启",
                    "稍后");
                if (go)
                {
                    OpenOverlaySettings();
                    return;
                }
            }

            if (!FlyScreenInputAccessibilityService.IsConnected && !_askedA11y)
            {
                _askedA11y = true;
                var body = FlyScreenInputAccessibilityService.IsPresentInSystem()
                    ? "键鼠/程序控机需要在系统无障碍里开启「玄鸟键鼠注入」。\n"
                      + "打开后返回即可自动继续。"
                    : "系统无障碍列表里没有登记到玄鸟的服务，请先升级到最新安装包再开启。";
                var go = await page.DisplayAlertAsync(
                    "开启无障碍注入", body, "去开启", "稍后");
                if (go && FlyScreenInputAccessibilityService.IsPresentInSystem())
                {
                    FlyScreenInputAccessibilityService.OpenAccessibilitySettings();
                    return;
                }
            }

            Finish();
        }
        catch (Exception ex)
        {
            Log.Warn(TagLog, "guide: " + ex.Message);
            Finish();
        }
    }

    private static void Finish()
    {
        _guideActive = false;
        Preferences.Default.Set(PrefGuideDone, true);
    }
}
