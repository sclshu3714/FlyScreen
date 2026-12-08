using System.Diagnostics;
using System.Runtime.InteropServices;
using FlyScreen.Helpers;
using FlyScreen.Services;
using Microsoft.UI.Xaml;

namespace FlyScreen.AppMaui.WinUI;

public partial class App : MauiWinUIApplication
{
    private SingleInstanceHelper? _singleInstance;

    public App()
    {
        _current = this;
        CrashGuard.Install("MauiWin");

        // 须在首次检查更新前：Win10 用 WinHTTP/WinINet，避免 Sockets DNS「不知道这样的主机」
        FlyScreen.Update.WindowsUpdateHttpBootstrap.Ensure();

        // 任务栏显示名「玄鸟」：须在任何 UI 之前设置 AppUserModelID（不改 exe 名）
        FlyScreen.WinApi.WindowsAppUserModel.EnsureProcessId(
            FlyScreen.WinApi.WindowsAppUserModel.MainAppId);

        // 与 Win 桌面端共用互斥：同机只允许一个玄鸟；二次启动激活已有界面
        if (!SingleInstanceHelper.TryStartPrimary(out _singleInstance))
        {
            if (Debugger.IsAttached)
            {
                MessageBoxW(0,
                    "玄鸟已在运行（请先退出托盘中的实例，或结束进程后再调试）。",
                    "玄鸟",
                    0);
            }

            Environment.Exit(0);
            return;
        }

        FlyScreen.Services.Update.ArpModifyRegistration.EnsureIfInstallerLayout();

        // WebView2 勿写入安装目录（Program Files 无写权限会导致 HybridWebView 异常）
        try
        {
            var dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "FlyScreen", "WebView2");
            Directory.CreateDirectory(dir);
            Environment.SetEnvironmentVariable("WEBVIEW2_USER_DATA_FOLDER", dir);
        }
        catch { /* ignore */ }

        InitializeComponent();

        UnhandledException += (_, args) =>
        {
            CrashGuard.ReportUi(args.Exception, "WinUI.UnhandledException");
            args.Handled = true; // 不退出主程序
        };

        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            try { _singleInstance?.Dispose(); }
            catch { /* ignore */ }
            _singleInstance = null;
        };
    }

    protected override MauiApp CreateMauiApp() => global::FlyScreen.AppMaui.MauiProgram.CreateMauiApp();

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        base.OnLaunched(args);

        _singleInstance?.StartListening(() =>
        {
            try
            {
                Microsoft.Maui.ApplicationModel.MainThread.BeginInvokeOnMainThread(
                    global::FlyScreen.AppMaui.Platforms.Windows.MauiAutostartUi.ActivateMainWindow);
            }
            catch { /* ignore */ }
        });

        // 启动后再刷一次图标（Handler 映射可能早于标题栏就绪）
        try
        {
            var mauiApp = Microsoft.Maui.Controls.Application.Current;
            if (mauiApp == null) return;
            foreach (var w in mauiApp.Windows)
                global::FlyScreen.AppMaui.Services.MauiWindowIcon.Apply(w);
        }
        catch
        {
            /* ignore */
        }
    }

    /// <summary>提权重启前释放单实例互斥，避免新进程被当成二次启动。</summary>
    internal static void ReleaseSingleInstanceForRelaunch()
    {
        try { _current?._singleInstance?.Dispose(); }
        catch { /* ignore */ }
        if (_current != null)
            _current._singleInstance = null;
    }

    /// <summary>UAC 取消后尽量重新占用单实例互斥。</summary>
    internal static bool TryReacquireSingleInstance()
    {
        if (_current == null) return false;
        if (_current._singleInstance != null) return true;
        if (!SingleInstanceHelper.TryStartPrimary(out _current._singleInstance))
            return false;
        _current._singleInstance.StartListening(() =>
        {
            try
            {
                Microsoft.Maui.ApplicationModel.MainThread.BeginInvokeOnMainThread(
                    global::FlyScreen.AppMaui.Platforms.Windows.MauiAutostartUi.ActivateMainWindow);
            }
            catch { /* ignore */ }
        });
        return true;
    }

    private static App? _current;

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int MessageBoxW(nint hWnd, string text, string caption, uint type);
}
