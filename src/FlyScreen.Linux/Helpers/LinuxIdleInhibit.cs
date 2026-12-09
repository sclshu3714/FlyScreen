using System.Diagnostics;
using FlyScreen.Linux.Environment;
using FlyScreen.Services;

namespace FlyScreen.Linux.Helpers;

/// <summary>
/// Linux 空闲抑制。
/// 睡眠：<c>systemd-inhibit --what=sleep</c>（允许息屏）。
/// 息屏：仅 <see cref="IdleInhibitMode.SystemAndDisplay"/> 时走 ScreenSaver Inhibit，失败再 <c>xdg-screensaver reset</c>。
/// </summary>
public static class LinuxIdleInhibit
{
    private static readonly object Gate = new();
    private static IdleInhibitMode _mode;
    private static uint _cookie;
    private static string? _inhibitDest;
    private static Process? _sleepHold;
    private static Timer? _timer;

    public static void SetMode(IdleInhibitMode mode)
    {
        if (!LinuxRuntimeEnvironment.IsLinux)
            return;

        lock (Gate)
        {
            _mode = mode;
            if (mode == IdleInhibitMode.Off)
            {
                try { _timer?.Dispose(); } catch { /* ignore */ }
                _timer = null;
                TryUninhibitDisplay();
                StopSleepHold();
                return;
            }

            EnsureSleepHold();
            if (mode == IdleInhibitMode.SystemAndDisplay)
            {
                if (_cookie == 0)
                    TryInhibitDisplay();
            }
            else
            {
                TryUninhibitDisplay();
            }

            _timer ??= new Timer(_ => Pulse(), null, TimeSpan.FromSeconds(40), TimeSpan.FromSeconds(40));
        }
    }

    private static void Pulse()
    {
        lock (Gate)
        {
            if (_mode == IdleInhibitMode.Off) return;
            EnsureSleepHold();
            if (_mode != IdleInhibitMode.SystemAndDisplay) return;
            if (_cookie == 0)
                TryInhibitDisplay();
            if (_cookie == 0)
                TryRun("xdg-screensaver", "reset");
        }
    }

    private static void EnsureSleepHold()
    {
        if (_sleepHold is { HasExited: false }) return;
        try { _sleepHold?.Dispose(); } catch { /* ignore */ }
        _sleepHold = null;
        try
        {
            _sleepHold = Process.Start(new ProcessStartInfo
            {
                FileName = "systemd-inhibit",
                Arguments = "--what=sleep --who=FlyScreen --why=keep-reachable-for-unlock --mode=block sleep 86400",
                UseShellExecute = false,
                CreateNoWindow = true
            });
        }
        catch
        {
            _sleepHold = null;
        }
    }

    private static void StopSleepHold()
    {
        var hold = _sleepHold;
        _sleepHold = null;
        if (hold == null) return;
        try
        {
            if (!hold.HasExited)
                hold.Kill(entireProcessTree: true);
        }
        catch { /* ignore */ }

        try { hold.Dispose(); } catch { /* ignore */ }
    }

    private static void TryInhibitDisplay()
    {
        // GNOME / 兼容实现
        foreach (var dest in new[] { "org.freedesktop.ScreenSaver", "org.gnome.ScreenSaver" })
        {
            var reply = TryRun(
                "dbus-send",
                $"--session --print-reply --dest={dest} /{dest.Replace('.', '/')} " +
                $"{dest}.Inhibit string:FlyScreen string:block-screensaver");
            if (TryParseCookie(reply, out var cookie))
            {
                _cookie = cookie;
                _inhibitDest = dest;
                return;
            }
        }
    }

    private static void TryUninhibitDisplay()
    {
        if (_cookie == 0 || string.IsNullOrEmpty(_inhibitDest))
        {
            _cookie = 0;
            _inhibitDest = null;
            return;
        }

        var dest = _inhibitDest;
        var path = "/" + dest.Replace('.', '/');
        TryRun(
            "dbus-send",
            $"--session --print-reply --dest={dest} {path} {dest}.UnInhibit uint32:{_cookie}");
        _cookie = 0;
        _inhibitDest = null;
    }

    private static bool TryParseCookie(string? reply, out uint cookie)
    {
        cookie = 0;
        if (string.IsNullOrWhiteSpace(reply)) return false;
        // dbus-send 典型：uint32 12345
        var idx = reply.IndexOf("uint32", StringComparison.OrdinalIgnoreCase);
        if (idx < 0) return false;
        var span = reply.AsSpan(idx + 6).TrimStart();
        var end = 0;
        while (end < span.Length && char.IsDigit(span[end])) end++;
        return end > 0 && uint.TryParse(span[..end], out cookie) && cookie != 0;
    }

    private static string? TryRun(string file, string args)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo
            {
                FileName = file,
                Arguments = args,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            });
            if (p == null) return null;
            var output = p.StandardOutput.ReadToEnd();
            p.WaitForExit(2000);
            return output;
        }
        catch
        {
            return null;
        }
    }
}
