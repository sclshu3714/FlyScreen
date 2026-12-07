using Avalonia;
using Avalonia.Threading;
using FlyScreen.DesktopUi.Helpers;
using FlyScreen.Helpers;
using FlyScreen.Services;

namespace FlyScreen.LinuxApp.Gui;

internal static class GuiEntry
{
    public static int Run(string[] args)
    {
        CrashGuard.Install("LinuxAvalonia");

        UiMarshal.Configure(a => a());

        if (!DesktopSingleInstance.TryEnter())
            return 0;

        try
        {
            return BuildAvaloniaApp()
                .StartWithClassicDesktopLifetime(args);
        }
        finally
        {
            DesktopSingleInstance.Release();
        }
    }

    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithCjkFontSupport()
            .LogToTrace()
            .AfterSetup(_ =>
            {
                UiMarshal.Configure(
                    post: a => Dispatcher.UIThread.Post(a, DispatcherPriority.Background),
                    send: a =>
                    {
                        if (Dispatcher.UIThread.CheckAccess()) a();
                        else Dispatcher.UIThread.Invoke(a);
                    });
            });
}
