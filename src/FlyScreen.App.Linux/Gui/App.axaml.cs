using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Threading;
using FlyScreen.DesktopUi;
using FlyScreen.DesktopUi.Helpers;
using FlyScreen.Linux;
using FlyScreen.Services;
using FlyScreen.Ui.Avalonia;

namespace FlyScreen.LinuxApp.Gui;

public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        // 用运行时拼好的 UI 字体覆盖资源（含 CJK 集合）
        try
        {
            Resources["UiFont"] = new FontFamily(LinuxFontSetup.UiFontFamily);
        }
        catch
        {
            Resources["UiFont"] = new FontFamily(LinuxFontSetup.InterFamilyKey);
        }

        Dispatcher.UIThread.UnhandledException += (_, args) =>
        {
            CrashGuard.ReportUi(args.Exception, "Avalonia.DispatcherUnhandledException");
            args.Handled = true;
        };

        AvaloniaIcon.RegisterToApplication();
        var host = LinuxAppHost.EnsureCreated();
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.MainWindow = new MainWindow(new LinuxDesktopShellHost(host));
            DesktopSingleInstance.Attach(desktop);
            desktop.ShutdownRequested += async (_, e) =>
            {
                e.Cancel = true;
                try { await LinuxAppHost.Instance.DisposeAsync().ConfigureAwait(true); }
                catch { /* ignore */ }
                desktop.Shutdown();
            };
        }

        base.OnFrameworkInitializationCompleted();
    }
}
