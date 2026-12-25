using FlyScreen.Helpers;
using FlyScreen.AppMaui.Services;
using FlyScreen.Services;
using FlyScreen.Services.Programs;
using Microsoft.Extensions.Logging;

using FlyScreen.AppMaui.Views.Controls;

namespace FlyScreen.AppMaui;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        // 第一件事：--data-root 必须早于 CrashGuard / 日志 / 设置的任何一次落盘
        // （登录前宿主以 SYSTEM 运行时，用它指向最后登录用户的配置目录）
        DataRootArgument.TryApply(Environment.GetCommandLineArgs());

        // 全局崩溃护栏：尽早挂上（各平台共用）
#if ANDROID
        CrashGuard.Install("MauiAndroid");
#elif WINDOWS
        CrashGuard.Install("MauiWin");
#elif IOS
        CrashGuard.Install("MauiIos");
#elif MACCATALYST
        CrashGuard.Install("MauiMacCatalyst");
#else
        CrashGuard.Install("Maui");
#endif

        // Windows：统一玄鸟·守护 FlyScreen.Guard（拓扑 / 锁屏增强 / 异常拉起）

        // 须在任何 ProgramCatalog / 脚本编译之前：Android 无磁盘 DLL
        MauiScriptReferenceBootstrap.TryRegister();

        var builder = MauiApp.CreateBuilder();
        builder.UseMauiApp<App>();

        // Android：LibVLCSharp + VideoLAN.LibVLC.Android 由工程引用进 APK，ALC 与宿主共享绑定；
        // 桌面仍用 .flytool 旁路 LibVLCSharp（热拔插）。

#if ANDROID
        // LibVLC：须在任何工具 ALC 加载前完成绝对路径装库与 DllImportResolver
        Platforms.Android.LibVlcAndroidBootstrap.Ensure();

        // 日志/程序/收件箱 → Android/data/com.xuanniao.flyscreen/files（无需所有文件访问）
        Platforms.Android.AndroidPublicDataRoot.TryBootstrap();

        builder.ConfigureMauiHandlers(handlers =>
        {
            handlers.AddHandler<PhoneImeEntry, Platforms.Android.PhoneImeEntryHandler>();
            // 自绘 Button 在滚动容器里 tap 会被吞，改由原生 Click 兜底
            handlers.AddHandler<FlyScreen.Ui.Maui.Controls.Button, Platforms.Android.AndroidUiButtonHandler>();
        });

        // 触控板「键盘」条：允许系统拼音候选（勿用 NoSuggestions）
        Microsoft.Maui.Handlers.EntryHandler.Mapper.AppendToMapping("FlyScreenPhoneIme", (handler, view) =>
        {
            if (view is not Entry entry) return;
            if (entry.StyleClass is null || !entry.StyleClass.Contains("PhoneIme")) return;
            if (handler.PlatformView is not Android.Widget.EditText edit) return;
            edit.ShowSoftInputOnFocus = true;
            edit.InputType = Android.Text.InputTypes.ClassText;
            edit.ImeOptions = Platforms.Android.PhoneRemoteEditText.RemoteImeOptions();
            edit.SetSingleLine(true);
            try { edit.PrivateImeOptions = null; } catch { /* ignore */ }
        });

        // 一体壳垂直居中：勿 SetSingleLine（会清掉密码掩码）。铺满高度见 TextBox Star 行。
        void MapEntryChrome(IElementHandler handler, IElement view)
        {
            if (handler.PlatformView is Android.Widget.EditText edit)
                Platforms.Android.MauiAndroidEntryChrome.Apply(edit, view as Entry);
        }

        Microsoft.Maui.Handlers.EntryHandler.Mapper.AppendToMapping("FlyScreenEntryChrome", MapEntryChrome);
        Microsoft.Maui.Handlers.EntryHandler.Mapper.AppendToMapping(
            nameof(Entry.VerticalTextAlignment), MapEntryChrome);
        Microsoft.Maui.Handlers.EntryHandler.Mapper.AppendToMapping(
            nameof(Entry.IsPassword), MapEntryChrome);
        // 高度变化后再居中一次（壳 Star 行铺满后 Height 才正确）
        Microsoft.Maui.Handlers.EntryHandler.Mapper.AppendToMapping(
            nameof(VisualElement.Height), MapEntryChrome);

        // RadioButton 首次可见时常吃到 Material 夜间深色底；强制透明背景
        Microsoft.Maui.Handlers.RadioButtonHandler.Mapper.AppendToMapping("FlyScreenRadioChrome", (handler, view) =>
        {
            if (handler.PlatformView is Android.Views.View native)
                native.SetBackgroundColor(Android.Graphics.Color.Transparent);
            if (view is RadioButton rb)
            {
                rb.BackgroundColor = Color.FromArgb("#01000000");
                if (Application.Current?.Resources.TryGetValue("Text", out var tv) == true && tv is Color text)
                    rb.TextColor = text;
            }
        });

        Microsoft.Maui.Handlers.ScrollViewHandler.Mapper.AppendToMapping("FlyScreenScrollBar", (handler, _) =>
            Platforms.Android.MauiAndroidScrollChrome.Apply(handler.PlatformView));
        Microsoft.Maui.Handlers.EditorHandler.Mapper.AppendToMapping("FlyScreenScrollBar", (handler, _) =>
            Platforms.Android.MauiAndroidScrollChrome.Apply(handler.PlatformView));

        // 纯图标居中：
        // 1) Core Mapper 键是 IImageSourcePart.Source（不是 Button.ImageSource）——以前挂错键等于没挂。
        // 2) MapImageSource 异步：必须 Replace 并 await，Icon 挂上后再强制 Gravity/Insets。
        void MapFlyIconChrome(IElementHandler handler, IElement view)
        {
            if (view is not Button button) return;
            if (handler.PlatformView is not Android.Views.View native) return;
            Platforms.Android.MauiButtonIconSize.AfterMapper(button, native);
        }

        Microsoft.Maui.Handlers.ButtonHandler.Mapper.AppendToMapping("FlyIconSize", (handler, view) =>
        {
            if (view is not Button button) return;
            if (handler.PlatformView is not Android.Views.View native) return;
            Platforms.Android.MauiButtonIconSize.Hook(button, native);
        });
        Microsoft.Maui.Handlers.ButtonHandler.Mapper.AppendToMapping(nameof(Button.ContentLayout), MapFlyIconChrome);
        Microsoft.Maui.Handlers.ButtonHandler.Mapper.AppendToMapping(nameof(Button.Padding), MapFlyIconChrome);
        Microsoft.Maui.Handlers.ButtonHandler.Mapper.AppendToMapping(nameof(Button.Text), MapFlyIconChrome);
        Microsoft.Maui.Handlers.ButtonHandler.Mapper.ModifyMapping(
            nameof(Microsoft.Maui.IImageSourcePart.Source),
            (handler, view, previous) =>
            {
                _ = MapImageSourceThenCenterAsync(handler, view, previous);
            });

        static async Task MapImageSourceThenCenterAsync(
            IElementHandler handler,
            IButton view,
            Action<IElementHandler, IButton>? previous)
        {
            if (handler is not Microsoft.Maui.Handlers.IButtonHandler buttonHandler)
            {
                previous?.Invoke(handler, view);
                return;
            }

            try
            {
                await Microsoft.Maui.Handlers.ButtonHandler
                    .MapImageSourceAsync(buttonHandler, (Microsoft.Maui.IImage)(object)view)
                    .ConfigureAwait(true);
            }
            catch
            {
                try { previous?.Invoke(handler, view); } catch { /* ignore */ }
            }

            if (view is Button button && handler.PlatformView is Android.Views.View native)
                Platforms.Android.MauiButtonIconSize.AfterImageLoaded(button, native);
        }

        // StyleClass=Mono → 系统等宽；勿用 FontFamily=Consolas（Win 未打包会炸 FontManager）
        Microsoft.Maui.Handlers.EntryHandler.Mapper.AppendToMapping("FlyScreenMono", (handler, view) =>
        {
            if (view is not Entry { StyleClass: { } sc } || !sc.Contains("Mono")) return;
            if (handler.PlatformView is Android.Widget.EditText edit)
                edit.Typeface = Android.Graphics.Typeface.Monospace;
        });
        Microsoft.Maui.Handlers.LabelHandler.Mapper.AppendToMapping("FlyScreenMono", (handler, view) =>
        {
            if (view is not Label { StyleClass: { } sc } || !sc.Contains("Mono")) return;
            if (handler.PlatformView is Android.Widget.TextView tv)
                tv.Typeface = Android.Graphics.Typeface.Monospace;
        });

        Microsoft.Maui.Handlers.PickerHandler.Mapper.AppendToMapping("FlyScreenConnKindFlat", (handler, view) =>
        {
            if (view is not Picker { StyleClass: { } sc } || !sc.Contains("ConnKind")) return;
            Helpers.MauiPickerChrome.ApplyConnKindFlat(handler.PlatformView);
        });
#endif

#if WINDOWS
        // Button.ImageSource：强制 WinUI Image 为 Theme 逻辑边长（否则按位图像素显示偏大）
        Microsoft.Maui.Handlers.ButtonHandler.Mapper.AppendToMapping("FlyIconSize", (handler, view) =>
        {
            if (view is not Button button) return;
            if (handler.PlatformView is not Microsoft.UI.Xaml.Controls.Button native) return;
            Platforms.Windows.MauiButtonIconSize.Hook(button, native);
        });

        // 确保每个 Window 都套上图标（含后续再开的窗口）
        Microsoft.Maui.Handlers.WindowHandler.Mapper.AppendToMapping("FlyScreenIcon", (handler, _) =>
        {
            if (handler.VirtualView is Window window)
                Services.MauiWindowIcon.Apply(window);
            Helpers.MauiScrollChrome.ApplyCurrentTheme();
        });

        // 文件保险箱：Window 句柄就绪即盖掉 Maui 假标题栏（资源 0 高 + Presenter）
        Microsoft.Maui.Handlers.WindowHandler.Mapper.AppendToMapping("FileVaultChrome", (handler, _) =>
        {
            if (handler.VirtualView is not Window window) return;
            if (!Platforms.Windows.MauiFileVaultWindowChrome.IsFileVaultWindow(window)) return;
            Platforms.Windows.MauiFileVaultWindowChrome.Apply(window);
        });

        Microsoft.Maui.Handlers.ScrollViewHandler.Mapper.AppendToMapping("FlyScreenScrollBar", (_, _) =>
            Helpers.MauiScrollChrome.ApplyCurrentTheme());

        // WinUI CheckBox 默认 MinWidth 很大；只清 MinWidth，勿强设 Width（会裁掉勾选图标）
        Microsoft.Maui.Handlers.CheckBoxHandler.Mapper.AppendToMapping("FlyScreenCompact", (handler, _) =>
        {
            if (handler.PlatformView is not Microsoft.UI.Xaml.Controls.CheckBox native) return;
            native.MinWidth = 0;
            native.MinHeight = 0;
            native.Padding = new Microsoft.UI.Xaml.Thickness(0);
            native.Margin = new Microsoft.UI.Xaml.Thickness(0);
            native.HorizontalAlignment = Microsoft.UI.Xaml.HorizontalAlignment.Left;
            native.VerticalAlignment = Microsoft.UI.Xaml.VerticalAlignment.Center;
        });

        // Picker：主题切换时 MAUI UpdateBackground 对已有 ComboBoxBackground 再写入会 WinRT HR 失败；
        // 先清键再走原逻辑，再刷实心下拉底（PopupBg）。
        Microsoft.Maui.Handlers.PickerHandler.Mapper.ModifyMapping(nameof(IView.Background), (handler, view, action) =>
        {
            Helpers.MauiPickerChrome.PrepareBackgroundUpdate(handler.PlatformView);
            action?.Invoke(handler, view);
            Helpers.MauiPickerChrome.Apply(handler.PlatformView);
            if (view is Picker { StyleClass: { } sc } && sc.Contains("ConnKind"))
                Helpers.MauiPickerChrome.ApplyConnKindFlat(handler.PlatformView);
        });
        Microsoft.Maui.Handlers.PickerHandler.Mapper.AppendToMapping("FlyScreenPickerPopup", (handler, view) =>
        {
            Helpers.MauiPickerChrome.Apply(handler.PlatformView);
            if (view is Picker { StyleClass: { } sc } && sc.Contains("ConnKind"))
                Helpers.MauiPickerChrome.ApplyConnKindFlat(handler.PlatformView);
        });
        Microsoft.Maui.Handlers.PickerHandler.Mapper.AppendToMapping("FlyScreenConnKindFlat", (handler, view) =>
        {
            if (view is not Picker { StyleClass: { } sc } || !sc.Contains("ConnKind")) return;
            Helpers.MauiPickerChrome.ApplyConnKindFlat(handler.PlatformView);
        });

        // RadioButton：Win 用 Label 刷字色；Android 须把 Label Content 收成 string（否则显示类型名）
        Microsoft.Maui.Handlers.RadioButtonHandler.Mapper.AppendToMapping("FlyScreenRadioTheme", (handler, view) =>
        {
            if (view is not RadioButton rb) return;
            if (rb.Content is string s)
                Helpers.MauiRadioTheme.SetContent(rb, s);
            else if (rb.Content is Label lbl)
                Helpers.MauiRadioTheme.SetContent(rb, lbl.Text ?? "");
            else
                Helpers.MauiRadioTheme.RefreshAll(rb);
        });

        // 侧栏搜索：去掉 WinUI Entry 默认白底边框，避免「灰底套白框」
        Microsoft.Maui.Handlers.EntryHandler.Mapper.AppendToMapping("FlyScreenSideSearch", (handler, view) =>
        {
            if (handler.PlatformView is not Microsoft.UI.Xaml.Controls.TextBox native) return;
            if (view is not Entry entry) return;
            if (entry.StyleClass is null || !entry.StyleClass.Contains("SideSearch")) return;
            native.BorderThickness = new Microsoft.UI.Xaml.Thickness(0);
            native.Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent);
            native.Padding = new Microsoft.UI.Xaml.Thickness(0, 4, 0, 4);
        });

        // StyleClass=Mono → WinUI 系统 Consolas；绕过 Maui FontManager 对 Assets/Fonts 相对 URI 的探测
        Microsoft.Maui.Handlers.EntryHandler.Mapper.AppendToMapping("FlyScreenMono", (handler, view) =>
        {
            if (view is not Entry { StyleClass: { } sc } || !sc.Contains("Mono")) return;
            if (handler.PlatformView is Microsoft.UI.Xaml.Controls.TextBox tb)
                tb.FontFamily = new Microsoft.UI.Xaml.Media.FontFamily("Consolas");
        });
        Microsoft.Maui.Handlers.LabelHandler.Mapper.AppendToMapping("FlyScreenMono", (handler, view) =>
        {
            if (view is not Label { StyleClass: { } sc } || !sc.Contains("Mono")) return;
            if (handler.PlatformView is Microsoft.UI.Xaml.Controls.TextBlock tb)
                tb.FontFamily = new Microsoft.UI.Xaml.Media.FontFamily("Consolas");
        });
#endif

        var host = MauiAppHost.EnsureCreated();
#if WINDOWS
        host.AttachPlatform(new Platforms.Windows.WindowsMauiPlatformServices(
            host.Settings, host.Connections, host.Transfers, host.ScreenExtend));
        // 软退出兜底：无真屏保护时才 /internal 收回仅电脑屏幕（杀进程无法触发）
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            // 不在此 Disarm：崩溃退出也可能进入，误 Disarm 会禁止异常拉起
            try { FlyScreen.ScreenExtend.DisplayTopologyGuard.TryCollapseOnProcessExitBestEffort(); }
            catch { /* ignore */ }
        };
#elif ANDROID
        host.AttachPlatform(new Platforms.Android.AndroidMauiPlatformServices(
            host.Settings, host.Transfers, host.ScreenExtend));
        // 用户程序 Fly.* 控机：无障碍服务连上后也会再设一次
        ProgramDevice.Current = Platforms.Android.AndroidProgramDeviceControl.Instance;
        Platforms.Android.FlyScreenDebugLogHud.Register();
#elif IOS && !MACCATALYST
        // iOS 手机：壳 + 通知注入本地提示；键鼠/无障碍跨应用注入受系统限制，仍走 Null
        host.AttachPlatform(NullMauiPlatformServices.Instance);
        ProgramService.Instance.Runner.RunningCountChanged += count =>
            Platforms.iOS.IosProgramNotifyHelper.SetProgramsRunning(count);
#elif MACCATALYST
        // Mac Catalyst：壳可跑；正式桌面 Mac 见 Avalonia
        host.AttachPlatform(NullMauiPlatformServices.Instance);
#endif

#if WINDOWS
        // 提前在后台起纯网络，不等页面加载：登录前预登录实例页面链路可能不走 OnAppearing，网络必须此时就起来。
        _ = System.Threading.Tasks.Task.Run(async () =>
        {
            try { await host.StartNetworkAsync(); }
            catch { /* 页面 StartAsync 仍会兜底 */ }
        });
#endif

        builder.Services.AddSingleton(host);
        builder.Services.AddSingleton<MainPage>();
        // PhoneTouchpadPage 按目标 peer 每次 new，不注册 Singleton

#if DEBUG
        builder.Logging.AddDebug();
#endif

        var app = builder.Build();

        UiMarshal.Configure(
            post: a => MainThread.BeginInvokeOnMainThread(a),
            send: a =>
            {
                if (MainThread.IsMainThread) a();
                else MainThread.InvokeOnMainThreadAsync(a).GetAwaiter().GetResult();
            });

        return app;
    }
}


