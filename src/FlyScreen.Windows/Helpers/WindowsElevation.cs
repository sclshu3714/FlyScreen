using System.ComponentModel;
using System.Diagnostics;

namespace FlyScreen.Helpers;

/// <summary>以管理员身份重新启动当前进程（UAC）。</summary>
public static class WindowsElevation
{
    /// <summary>提权重启后自动执行「重置服务」。</summary>
    public const string ResetGuardArg = "--reset-guard";

    public static bool HasArg(string arg)
    {
        foreach (var a in Environment.GetCommandLineArgs())
        {
            if (string.Equals(a, arg, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    /// <summary>
    /// 弹出 UAC 并以管理员启动自身。成功返回 true（调用方应退出本进程）；
    /// 用户取消或失败返回 false。
    /// </summary>
    public static bool TryStartElevatedSelf(string? extraArg = null)
    {
        var exe = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(exe) || !File.Exists(exe))
            return false;

        var args = BuildRelaunchArgs(extraArg);
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = exe,
                UseShellExecute = true,
                Verb = "runas"
            };
            if (!string.IsNullOrWhiteSpace(args))
                psi.Arguments = args;

            using var _ = Process.Start(psi);
            return true;
        }
        catch (Win32Exception)
        {
            // 用户取消 UAC
            return false;
        }
        catch
        {
            return false;
        }
    }

    private static string BuildRelaunchArgs(string? extraArg)
    {
        var parts = new List<string>();
        foreach (var raw in Environment.GetCommandLineArgs().Skip(1))
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            // 避免重复叠加 --reset-guard
            if (string.Equals(raw, ResetGuardArg, StringComparison.OrdinalIgnoreCase))
                continue;
            parts.Add(QuoteIfNeeded(raw));
        }

        if (!string.IsNullOrWhiteSpace(extraArg))
            parts.Add(QuoteIfNeeded(extraArg));

        return string.Join(' ', parts);
    }

    private static string QuoteIfNeeded(string value)
    {
        if (value.IndexOfAny([' ', '\t', '"']) < 0)
            return value;
        return "\"" + value.Replace("\"", "\\\"") + "\"";
    }
}
