using System.IO;
using System.Text;
using FlyScreen.LockInput;
using FlyScreen.Models;
using FlyScreen.Services;
using FlyScreen.Services.Network;

namespace FlyScreen.Guard;

/// <summary>
/// 网络内核宿主（D 架构第一阶段）：由 LocalSystem 守护进程常驻持有 TCP/UDP 监听与设备发现，
/// 使「登录前已在监听、登录后仍是同一个监听」成立 —— 全程不切换进程，远程连接不会断。
/// <para>
/// 目前通过 <c>C:\ProgramData\FlyScreen\guard\kernel.mode</c>（内容 <c>1</c>）显式启用，
/// 默认不启用：此时网络仍由主程序自己持有，行为与旧版完全一致，不会出现两份网络栈抢端口。
/// 前端接入（管道注册、按需转发）在后续阶段接入本类。
/// </para>
/// </summary>
internal static class KernelHost
{
    private const string ModeFile = "kernel.mode";

    private static readonly object Gate = new();
    private static ConnectionManager? _kernel;
    private static Task? _running;
    private static string _lastNote = "";

    /// <summary>周期调用（2 秒一次）：按开关启用/停用内核。</summary>
    public static void Tick()
    {
        lock (Gate)
        {
            var want = IsEnabled();
            if (!want)
            {
                if (_kernel != null)
                    StopCore("已关闭网络内核（开关 kernel.mode≠1），网络交回主程序");
                return;
            }

            if (_running is { IsCompleted: false })
                return;

            StartCore();
        }
    }

    public static void Stop()
    {
        lock (Gate) StopCore("网络内核已停止（服务退出）");
    }

    /// <summary>内核是否正在持有网络（前端据此决定是否放弃自己监听）。</summary>
    public static bool IsRunning
    {
        get { lock (Gate) return _running is { IsCompleted: false }; }
    }

    private static bool IsEnabled()
    {
        try
        {
            var path = Path.Combine(GuardRuntimeState.GuardDirectory, ModeFile);
            if (!File.Exists(path)) return false;
            var text = File.ReadAllText(path).Trim();
            return text is "1" or "true" or "on";
        }
        catch
        {
            return false;
        }
    }

    private static void StartCore()
    {
        try
        {
            var dataRoot = PrelogonHost.ResolveLastLoggedOnDataRootPublic();
            if (!string.IsNullOrWhiteSpace(dataRoot))
                FlyScreenDataPaths.SetDataRoot(dataRoot);

            var settings = AppSettings.Load();
            var kernel = new ConnectionManager(settings);
            kernel.StatusMessage += msg => Note($"内核：{msg}");

            _kernel = kernel;
            var ct = CancellationToken.None;
            _running = Task.Run(async () =>
            {
                try
                {
                    await kernel.StartAsync().ConfigureAwait(false);
                    Note($"网络内核已启动：监听 {settings.TcpPort}（配置根 {FlyScreenDataPaths.Root}）");
                    // 内核常驻：直到服务停止或开关关闭
                    await Task.Delay(Timeout.Infinite, ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    // 正常停止
                }
                catch (Exception ex)
                {
                    Note($"网络内核异常退出：{ex.Message}");
                }
            });
        }
        catch (Exception ex)
        {
            Note($"网络内核启动失败：{ex.Message}");
        }
    }

    private static void StopCore(string note)
    {
        var kernel = _kernel;
        _kernel = null;
        _running = null;
        if (kernel == null)
            return;

        try { kernel.StopAsync().GetAwaiter().GetResult(); } catch { /* ignore */ }

        Note(note);
    }

    /// <summary>只在状态变化时写一行，避免 2 秒一次的日志噪音。</summary>
    private static void Note(string message)
    {
        if (string.Equals(_lastNote, message, StringComparison.Ordinal))
            return;

        _lastNote = message;
        try
        {
            var path = Path.Combine(GuardRuntimeState.GuardDirectory, "kernel.log");
            var info = new FileInfo(path);
            if (info.Exists && info.Length > 256 * 1024)
                File.Delete(path);

            File.AppendAllText(
                path,
                $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {message}{Environment.NewLine}",
                Encoding.UTF8);
        }
        catch
        {
            // ignore
        }
    }
}
