using System.Windows;
using FlyScreen.Helpers;
using FlyScreen.Services;
using FlyScreen.Tools;

namespace FlyScreen;

public partial class App : System.Windows.Application
{
    private SingleInstanceHelper? _singleInstance;

    protected override void OnStartup(StartupEventArgs e)
    {
        // 第一件事：--data-root 必须早于 CrashGuard / 日志 / 设置的任何一次落盘
        DataRootArgument.TryApply(e.Args);

        // 全局崩溃护栏：尽早挂上，UI/任务未处理异常落盘且尽量不退出
        CrashGuard.Install("WinWpf");

        // 须在首次检查更新前：Win10 用 WinHTTP/WinINet，避免 Sockets DNS「不知道这样的主机」
        FlyScreen.Update.WindowsUpdateHttpBootstrap.Ensure();

        // 任务栏显示名「玄鸟」；拓扑守护嵌入主程序，运行时解压（仍单文件分发）
        FlyScreen.WinApi.WindowsAppUserModel.EnsureProcessId(
            FlyScreen.WinApi.WindowsAppUserModel.MainAppId);

        if (ToolUninstallBatchCli.TryGetAnswersPath(e.Args, out var answersPath))
        {
            // 须在返回 OnStartup 前清掉 StartupUri，否则会弹出主窗导致批处理进程不退出、卸载器卡在 22%
            StartupUri = null;
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            _ = RunToolUninstallBatchAsync(e, answersPath);
            return;
        }

        if (!SingleInstanceHelper.TryStartPrimary(out _singleInstance))
        {
            // 已有实例：已发激活信号；本进程退出（勿走 StartupUri，避免调试器误报启动失败）
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            if (System.Diagnostics.Debugger.IsAttached)
            {
                System.Windows.MessageBox.Show(
                    "玄鸟已在运行（请先退出托盘中的实例，或结束 FlyScreen.exe 后再调试）。",
                    "玄鸟");
            }
            Shutdown();
            return;
        }

        base.OnStartup(e);

        // 登录前实例可能走不到主窗 Loaded：让位与托盘必须在应用启动阶段就绪。
        try
        {
            if (MainWindow is MainWindow mw)
                mw.EnsureStartupHosted();
            else if (Windows.OfType<MainWindow>().FirstOrDefault() is { } existing)
                existing.EnsureStartupHosted();
        }
        catch { /* 让位/托盘失败不挡启动 */ }

        // 安装包布局：补写「应用和功能 → 修改」入口（旧安装可能为灰色）
        FlyScreen.Services.Update.ArpModifyRegistration.EnsureIfInstallerLayout();

        // Core 模型属性通知回投 WPF UI 线程
        UiMarshal.Configure(
            post: a => Dispatcher.BeginInvoke(a, System.Windows.Threading.DispatcherPriority.Background),
            send: a =>
            {
                if (Dispatcher.CheckAccess()) a();
                else Dispatcher.Invoke(a);
            });

        AppHost.EnsureCreated();

        // 预登录实例可能走不到 OnLoaded。锁屏助手必须在连网前就绪，否则登录页远程控制接不上。
        try
        {
            FlyScreen.LockInput.LockScreenInputHost.ConnectionsBroadcastPeerInfo =
                () => AppHost.Instance.Connections.BroadcastLocalPeerInfoAsync();
            FlyScreen.LockInput.LockScreenInputHost.InitializeFromSettings(
                AppHost.Instance.Settings.LockScreenInputHelper);
        }
        catch { /* 助手失败不挡启动 */ }

        // 提前在后台起纯网络（防火墙规则 + TCP 监听 + UDP 发现），不等主窗 Loaded：
        // 登录前由守护拉起的预登录实例，窗口加载链路可能不走 OnLoaded，网络必须此时就起来；
        // 幂等，OnLoaded 再次进入 StartAsync 不会重复 Stop+Start。
        _ = System.Threading.Tasks.Task.Run(async () =>
        {
            try { await AppHost.Instance.StartNetworkAsync(); }
            catch (Exception ex) { AppLog.Error("预启动网络失败: " + ex.Message); }
        });

        // 软退出兜底：无真屏保护时才 /internal 收回仅电脑屏幕（杀进程无法触发）
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            // 注意：此处不 DisarmAppWatch——崩溃路径也可能进 ProcessExit，误 Disarm 会禁止异常拉起
            try { FlyScreen.ScreenExtend.DisplayTopologyGuard.TryCollapseOnProcessExitBestEffort(); }
            catch { /* ignore */ }
        };

        // 后台同步开机自启，勿阻塞启动（否则会拖住主窗 Loaded / 键鼠钩子，表现为「不能穿边」）
        // 只用 EnsureRegistered：启动期不得把登记改写成当前版本 exe，否则会和 MAUI 版互相抢自启。
        var autoStart = AppHost.Instance.Settings.AutoStart;
        _ = System.Threading.Tasks.Task.Run(() =>
        {
            try { AutoStartHelper.EnsureRegistered(autoStart); }
            catch { /* ignore */ }
        });

        DispatcherUnhandledException += (_, args) =>
        {
            CrashGuard.ReportUi(args.Exception, "DispatcherUnhandledException");
            try
            {
                System.Windows.MessageBox.Show(
                    "发生错误，已写入日志，程序将继续运行。\n" + args.Exception.Message,
                    "玄鸟");
            }
            catch { /* ignore */ }
            args.Handled = true; // 不退出主程序
        };

        _singleInstance!.StartListening(() =>
        {
            Dispatcher.BeginInvoke(() =>
            {
                if (MainWindow is MainWindow mw)
                    mw.BringToFront();
                else if (Windows.OfType<MainWindow>().FirstOrDefault() is { } existing)
                    existing.BringToFront();
            });
        });
    }

    private async Task RunToolUninstallBatchAsync(StartupEventArgs e, string answersPath)
    {
        StartupUri = null;
        ShutdownMode = ShutdownMode.OnExplicitShutdown;

        if (!SingleInstanceHelper.TryStartPrimary(out _singleInstance))
        {
            AppLog.Error("批处理卸载失败：主程序仍在运行，请先退出玄鸟");
            // 强制退出：仅 Shutdown 在无窗体时偶发不结束进程，卸载器会一直 WaitForExit
            ForceExit(2);
            return;
        }

        try
        {
            base.OnStartup(e);
        }
        catch (Exception ex)
        {
            AppLog.Error("批处理卸载 OnStartup 失败: " + ex);
            ForceExit(1);
            return;
        }

        UiMarshal.Configure(
            post: a => Dispatcher.BeginInvoke(a, System.Windows.Threading.DispatcherPriority.Background),
            send: a =>
            {
                if (Dispatcher.CheckAccess()) a();
                else Dispatcher.Invoke(a);
            });

        var exit = 1;
        try
        {
            AppHost.EnsureCreated();
            // 勿回 UI 线程：批处理无主窗，ConfigureAwait(true) 可能永不续跑
            exit = await ToolUninstallBatchCli.RunAsync(answersPath).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            AppLog.Error("批处理卸载异常: " + ex);
            exit = 1;
        }
        finally
        {
            try { _singleInstance?.Dispose(); } catch { /* ignore */ }
            _singleInstance = null;
        }

        ForceExit(exit);
    }

    private static void ForceExit(int code)
    {
        try
        {
            Current?.Shutdown(code);
        }
        catch { /* ignore */ }

        // 兜底：确保卸载器侧 WaitForExit 能结束
        try { Environment.Exit(code); }
        catch { /* ignore */ }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try { _singleInstance?.Dispose(); }
        catch { /* 退出路径忽略 */ }
        _singleInstance = null;
        base.OnExit(e);
    }

    /// <summary>提权重启前释放单实例互斥，避免新进程被当成二次启动。</summary>
    internal static void ReleaseSingleInstanceForRelaunch()
    {
        if (Current is not App app) return;
        try { app._singleInstance?.Dispose(); }
        catch { /* ignore */ }
        app._singleInstance = null;
    }

    /// <summary>UAC 取消后尽量重新占用单实例互斥。</summary>
    internal static bool TryReacquireSingleInstance()
    {
        if (Current is not App app) return false;
        if (app._singleInstance != null) return true;
        if (!SingleInstanceHelper.TryStartPrimary(out app._singleInstance))
            return false;
        app._singleInstance.StartListening(() =>
        {
            app.Dispatcher.BeginInvoke(() =>
            {
                if (app.MainWindow is MainWindow mw)
                    mw.BringToFront();
                else if (app.Windows.OfType<MainWindow>().FirstOrDefault() is { } existing)
                    existing.BringToFront();
            });
        });
        return true;
    }
}
