using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using FlyScreen.DesktopUi;
using FlyScreen.DesktopUi.Helpers;
using FlyScreen.Helpers;
using FlyScreen.Mac;
using FlyScreen.Services;
using FlyScreen.Ui.Avalonia;

namespace FlyScreen.MacApp;

public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        UiMarshal.Configure(
            post: a => Dispatcher.UIThread.Post(a, DispatcherPriority.Background),
            send: a =>
            {
                if (Dispatcher.UIThread.CheckAccess()) a();
                else Dispatcher.UIThread.Invoke(a);
            });

        Dispatcher.UIThread.UnhandledException += (_, args) =>
        {
            CrashGuard.ReportUi(args.Exception, "Avalonia.DispatcherUnhandledException");
            args.Handled = true;
        };

        AvaloniaIcon.RegisterToApplication();
        var host = MacAppHost.EnsureCreated();

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.MainWindow = new MainWindow(new MacDesktopShellHost(host));
            DesktopSingleInstance.Attach(desktop);
            desktop.ShutdownRequested += async (_, e) =>
            {
                e.Cancel = true;
                try { await MacAppHost.Instance.DisposeAsync().ConfigureAwait(true); }
                catch { /* ignore */ }
                desktop.Shutdown();
            };
        }

        base.OnFrameworkInitializationCompleted();
    }
}
