using System.ServiceProcess;
using FlyScreen.LockInput;
using FlyScreen.ScreenExtend;
using FlyScreen.WinApi;

namespace FlyScreen.Guard;

/// <summary>
/// 统一「玄鸟·守护」入口：
/// --service / 无参服务模式；--session-agent；--topology &lt;pid&gt;；控制台调试。
/// </summary>
internal static class Program
{
    private static int Main(string[] args)
    {
        WindowsAppUserModel.EnsureProcessId(WindowsAppUserModel.GuardAppId);

        if (HasFlag(args, "--topology"))
        {
            var pid = ReadIntAfter(args, "--topology");
            if (pid <= 0)
                return 1;
            DisplayTopologyWatchdog.RunForParent(pid);
            return 0;
        }

        // 兼容旧 TopologyGuard：仅一个数字参数
        if (args.Length == 1 && int.TryParse(args[0], out var legacyPid) && legacyPid > 0)
        {
            DisplayTopologyWatchdog.RunForParent(legacyPid);
            return 0;
        }

        if (HasFlag(args, "--service"))
        {
            ServiceBase.Run(new GuardService());
            return 0;
        }

        if (HasFlag(args, "--session-agent"))
            return RunSessionAgent();

        Console.WriteLine("玄鸟·守护 console mode. Ctrl+C to exit.");
        return RunSessionAgent();
    }

    private static int RunSessionAgent()
    {
        using var cts = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            cts.Cancel();
        };

        try { PipeServer.Run(cts.Token); }
        catch (OperationCanceledException) { /* ignore */ }
        return 0;
    }

    private static bool HasFlag(string[] args, string flag)
        => args.Any(a => string.Equals(a, flag, StringComparison.OrdinalIgnoreCase));

    private static int ReadIntAfter(string[] args, string flag)
    {
        for (var i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], flag, StringComparison.OrdinalIgnoreCase)
                && int.TryParse(args[i + 1], out var n))
                return n;
        }

        return 0;
    }
}
