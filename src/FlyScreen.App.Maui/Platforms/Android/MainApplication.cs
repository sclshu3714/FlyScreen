using Android.App;
using Android.Runtime;
using FlyScreen.Services;
using Java.Lang;

namespace FlyScreen.AppMaui;

[Application]
public class MainApplication : MauiApplication
{
    public MainApplication(IntPtr handle, JniHandleOwnership ownership)
        : base(handle, ownership)
    {
        try
        {
            Java.Lang.Thread.DefaultUncaughtExceptionHandler = new AndroidCrashHandler(
                Java.Lang.Thread.DefaultUncaughtExceptionHandler);
        }
        catch
        {
            /* ignore */
        }
    }

    protected override MauiApp CreateMauiApp() => MauiProgram.CreateMauiApp();

    private sealed class AndroidCrashHandler : Java.Lang.Object, Java.Lang.Thread.IUncaughtExceptionHandler
    {
        private readonly Java.Lang.Thread.IUncaughtExceptionHandler? _previous;

        public AndroidCrashHandler(Java.Lang.Thread.IUncaughtExceptionHandler? previous)
            => _previous = previous;

        public void UncaughtException(Java.Lang.Thread t, Throwable e)
        {
            try
            {
                CrashGuard.Report(
                    new System.Exception($"Android uncaught on {t?.Name}: {e}"),
                    "Android.UncaughtException",
                    fatal: true);
            }
            catch
            {
                /* ignore */
            }

            try { _previous?.UncaughtException(t, e); }
            catch { /* ignore */ }
        }
    }
}
