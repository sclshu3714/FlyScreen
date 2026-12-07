using Avalonia;
using FlyScreen.DesktopUi.Helpers;
using FlyScreen.Helpers;
using FlyScreen.Services;

namespace FlyScreen.MacApp;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        CrashGuard.Install("MacAvalonia");

        // Core 模型通知回投 Avalonia UI 线程（启动后由 App 再绑一次 Dispatcher）
        UiMarshal.Configure(a => a());

        if (!DesktopSingleInstance.TryEnter())
            return;

        try
        {
            BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }
        finally
        {
            DesktopSingleInstance.Release();
        }
    }

    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
}
