using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Text;

namespace FlyScreen.Services;

/// <summary>
/// 全局崩溃护栏：托管未处理异常落盘（日常日志 + 独立 crash-*.log），
/// 并尽量让 UI/任务异常不拖垮进程。原生 SEH 同进程无法保证存活，仅尽力写日志。
/// </summary>
public static class CrashGuard
{
    private static int _installed;
    private static string _hostTag = "unknown";
    private static readonly ConcurrentBag<Action> TerminatingCleanups = new();
    private static long _lastUiReportMs;

    /// <summary>各端启动最早处调用一次。</summary>
    public static void Install(string hostTag)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(hostTag);
        _hostTag = hostTag.Trim();
        if (Interlocked.Exchange(ref _installed, 1) == 1)
            return;

        AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
        if (OperatingSystem.IsWindows())
            TryInstallNativeCrashFilter();
    }

    /// <summary>进程即将终止时的清理（如停子程序）；可多次注册。</summary>
    public static void RegisterTerminatingCleanup(Action cleanup)
    {
        ArgumentNullException.ThrowIfNull(cleanup);
        TerminatingCleanups.Add(cleanup);
    }

    /// <summary>记录异常到 AppLog 与独立 crash 文件；返回 crash 文件路径（失败则为 null）。</summary>
    public static string? Report(Exception? ex, string source, bool fatal = false)
    {
        source = string.IsNullOrWhiteSpace(source) ? "unknown" : source.Trim();
        var summary = ex == null
            ? $"{source}: (无异常对象)"
            : $"{source}: {ex.GetType().Name}: {ex.Message}";

        try
        {
            if (ex != null)
                AppLog.Error(ex, source);
            else
                AppLog.Error(summary);
            AppLog.Flush();
        }
        catch
        {
            /* 日志失败仍尝试紧急落盘 */
        }

        return WriteCrashFile(source, ex, fatal);
    }

    /// <summary>UI 未处理异常：落盘；同一秒内不重复刷屏式报告。</summary>
    public static string? ReportUi(Exception? ex, string source)
    {
        var now = Environment.TickCount64;
        var last = Interlocked.Read(ref _lastUiReportMs);
        if (now - last < 800)
        {
            try
            {
                if (ex != null)
                    AppLog.Error(ex, source);
            }
            catch { /* ignore */ }
            return null;
        }

        Interlocked.Exchange(ref _lastUiReportMs, now);
        return Report(ex, source, fatal: false);
    }

    /// <summary>执行动作；托管异常记日志并返回 fallback，不向外抛。</summary>
    public static T? Run<T>(Func<T> action, string source, T? fallback = default)
    {
        ArgumentNullException.ThrowIfNull(action);
        try { return action(); }
        catch (Exception ex)
        {
            Report(ex, source);
            return fallback;
        }
    }

    /// <summary>执行异步动作；托管异常记日志，不向外抛。</summary>
    public static async Task RunAsync(Func<Task> action, string source)
    {
        ArgumentNullException.ThrowIfNull(action);
        try { await action().ConfigureAwait(false); }
        catch (OperationCanceledException) { /* 取消不算崩溃 */ }
        catch (Exception ex) { Report(ex, source); }
    }

    /// <summary>执行异步动作并返回结果；失败时记日志并返回 fallback。</summary>
    public static async Task<T> RunAsync<T>(Func<Task<T>> action, string source, T fallback)
    {
        ArgumentNullException.ThrowIfNull(action);
        try { return await action().ConfigureAwait(false); }
        catch (OperationCanceledException) { return fallback; }
        catch (Exception ex)
        {
            Report(ex, source);
            return fallback;
        }
    }

    private static void OnUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        Exception? ex = null;
        try { ex = e.ExceptionObject as Exception; }
        catch { /* ignore */ }

        Report(ex, $"AppDomain.UnhandledException({_hostTag})", fatal: e.IsTerminating);

        if (!e.IsTerminating)
            return;

        TryWriteGuardCrashMarker();
        foreach (var cleanup in TerminatingCleanups)
        {
            try { cleanup(); }
            catch { /* ignore */ }
        }
    }

    /// <summary>
    /// 崩溃即将终止：在 ProgramData 落标记，守护据此拉起。
    /// 任务管理器结束进程不会走到这里，因此不会被误判为崩溃。
    /// </summary>
    private static void TryWriteGuardCrashMarker()
    {
        if (!OperatingSystem.IsWindows())
            return;

        try
        {
            var dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                "FlyScreen", "guard");
            Directory.CreateDirectory(dir);
            File.WriteAllText(
                Path.Combine(dir, "appwatch.crash"),
                DateTime.UtcNow.ToString("O") + "\n" + Environment.ProcessId);
        }
        catch { /* ignore */ }
    }

    private delegate int NativeUnhandledFilter(IntPtr exceptionInfo);

    private static NativeUnhandledFilter? _nativeFilter;

    private static void TryInstallNativeCrashFilter()
    {
        try
        {
            _nativeFilter = OnNativeUnhandled;
            SetUnhandledExceptionFilter(_nativeFilter);
        }
        catch { /* ignore */ }
    }

    private static int OnNativeUnhandled(IntPtr exceptionInfo)
    {
        try
        {
            Report(null, $"NativeUnhandled({_hostTag})", fatal: true);
            TryWriteGuardCrashMarker();
        }
        catch { /* ignore */ }

        return 0; // EXCEPTION_CONTINUE_SEARCH
    }

    [DllImport("kernel32.dll")]
    private static extern IntPtr SetUnhandledExceptionFilter(NativeUnhandledFilter filter);

    private static void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        try
        {
            Report(e.Exception, $"TaskScheduler.UnobservedTaskException({_hostTag})", fatal: false);
            e.SetObserved();
        }
        catch
        {
            try { e.SetObserved(); } catch { /* ignore */ }
        }
    }

    private static string? WriteCrashFile(string source, Exception? ex, bool fatal)
    {
        try
        {
            var dir = FlyScreenDataPaths.LogsDirectory;
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, $"crash-{DateTime.Now:yyyyMMdd-HHmmss-fff}.log");
            var sb = new StringBuilder(4096);
            sb.AppendLine("FlyScreen crash report");
            sb.AppendLine($"time={DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}");
            sb.AppendLine($"host={_hostTag}");
            sb.AppendLine($"source={source}");
            sb.AppendLine($"fatal={fatal}");
            sb.AppendLine($"pid={Environment.ProcessId}");
            sb.AppendLine($"os={Environment.OSVersion}");
            sb.AppendLine($"runtime={RuntimeInformation.FrameworkDescription}");
            sb.AppendLine($"arch={RuntimeInformation.ProcessArchitecture}");
            sb.AppendLine();
            if (ex != null)
            {
                sb.AppendLine(ex.ToString());
                if (ex is AggregateException agg)
                {
                    sb.AppendLine();
                    sb.AppendLine("--- Flattened ---");
                    sb.AppendLine(agg.Flatten().ToString());
                }
            }
            else
            {
                sb.AppendLine("(no exception object)");
            }

            // 紧急直写：不经 AppLog 环缓冲，立即落盘
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            return path;
        }
        catch
        {
            return null;
        }
    }
}
