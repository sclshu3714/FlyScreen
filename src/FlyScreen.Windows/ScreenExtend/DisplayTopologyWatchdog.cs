using System.Diagnostics;
using FlyScreen.Services;
using FlyScreen.Services.ScreenExtend;

namespace FlyScreen.ScreenExtend;

/// <summary>
/// 扩展拓扑收拢监视：宿主内嵌的守护运行包解压后，
/// 以 <c>FlyScreen.Guard.Topology.exe --topology &lt;pid&gt;</c> 独立进程监视父进程。
/// </summary>
public static class DisplayTopologyWatchdog
{
    public const string GuardExeName = "FlyScreen.Guard.exe";
    public const string GuardBinName = "FlyScreen.Guard.bin";
    public const string GuardResourceName = "FlyScreen.Guard.exe";
    public const string LegacyGuardExeName = "FlyScreen.TopologyGuard.exe";
    public const string LegacyGuardBinName = "FlyScreen.TopologyGuard.bin";

    private static readonly TimeSpan KeepAliveInterval = TimeSpan.FromSeconds(2);

    private static readonly object Gate = new();
    private static Process? _child;
    private static Timer? _keepAlive;
    private static bool _armed;

    public static string CancelEventName(int parentPid)
        => $@"Local\FlyScreen.DisplayWatchdog.Cancel.{parentPid}";

    public static void RunForParent(int parentPid) => RunWatchdogLoop(parentPid);

    public static void EnsureRunning()
    {
        lock (Gate)
        {
            _armed = true;
            TryStartGuardUnlocked();
            EnsureKeepAliveUnlocked();
        }
    }

    public static void Disarm()
    {
        lock (Gate)
        {
            _armed = false;
            StopKeepAliveUnlocked();

            try
            {
                using var ev = EventWaitHandle.OpenExisting(CancelEventName(Environment.ProcessId));
                ev.Set();
            }
            catch
            {
                // 无监视进程
            }

            try { _child?.WaitForExit(800); } catch { /* ignore */ }
            try { _child?.Dispose(); } catch { /* ignore */ }
            _child = null;
        }
    }

    private static void EnsureKeepAliveUnlocked()
    {
        if (_keepAlive != null) return;
        _keepAlive = new Timer(
            static _ => KeepAliveTick(),
            null,
            KeepAliveInterval,
            KeepAliveInterval);
    }

    private static void StopKeepAliveUnlocked()
    {
        try { _keepAlive?.Dispose(); } catch { /* ignore */ }
        _keepAlive = null;
    }

    private static void KeepAliveTick()
    {
        lock (Gate)
        {
            if (!_armed || !DisplayTopologyDirty.IsMarked)
            {
                _armed = false;
                StopKeepAliveUnlocked();
                return;
            }

            TryStartGuardUnlocked();
        }
    }

    private static void TryStartGuardUnlocked()
    {
        try
        {
            var pid = Environment.ProcessId;
            try
            {
                using var existing = EventWaitHandle.OpenExisting(CancelEventName(pid));
                return;
            }
            catch (WaitHandleCannotBeOpenedException)
            {
                // need start
            }

            var serviceExe = FlyScreen.LockInput.GuardPayload.EnsureDeployed();
            if (string.IsNullOrWhiteSpace(serviceExe))
                return;

            var exe = FlyScreen.LockInput.GuardPayload.ResolveTopologyExe(serviceExe);
            _child?.Dispose();
            _child = null;
            StartDetachedGuard(exe, pid.ToString());

            for (var i = 0; i < 40; i++)
            {
                try
                {
                    using var ready = EventWaitHandle.OpenExisting(CancelEventName(pid));
                    return;
                }
                catch (WaitHandleCannotBeOpenedException)
                {
                    Thread.Sleep(50);
                }
            }
        }
        catch
        {
            // ignore
        }
    }

    private static void StartDetachedGuard(string exe, string parentPidArg)
    {
        try
        {
            var quotedExe = exe.Contains(' ') ? $"\"{exe}\"" : exe;
            var topoArgs = exe.EndsWith("TopologyGuard.exe", StringComparison.OrdinalIgnoreCase)
                ? parentPidArg
                : $"--topology {parentPidArg}";
            using var launcher = Process.Start(new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = $"/c start \"FlyScreen.Guard\" /B {quotedExe} {topoArgs}",
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden
            });
            launcher?.WaitForExit(2000);
            return;
        }
        catch
        {
            // fall through
        }

        try
        {
            var topoArgs = exe.EndsWith("TopologyGuard.exe", StringComparison.OrdinalIgnoreCase)
                ? parentPidArg
                : $"--topology {parentPidArg}";
            _child = Process.Start(new ProcessStartInfo
            {
                FileName = exe,
                Arguments = topoArgs,
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden
            });
        }
        catch
        {
            // ignore
        }
    }

    private static void RunWatchdogLoop(int parentPid)
    {
        using var cancel = CreateCancelEvent(parentPid);

        Process? parent = null;
        try
        {
            parent = Process.GetProcessById(parentPid);
        }
        catch
        {
            CollapseTopologyBestEffort();
            return;
        }

        try
        {
            var watcher = new Thread(() =>
            {
                try { parent.WaitForExit(); }
                catch { /* ignore */ }
                try { cancel?.Set(); }
                catch { /* ignore */ }
            })
            {
                IsBackground = true,
                Name = "FlyScreen.DisplayWatchdog.Parent"
            };
            watcher.Start();

            if (cancel != null)
                cancel.WaitOne();
            else
                parent.WaitForExit();

            var parentDead = true;
            try { parentDead = parent.HasExited; }
            catch { parentDead = true; }

            if (parentDead)
                CollapseTopologyBestEffort();
        }
        finally
        {
            try { parent.Dispose(); } catch { /* ignore */ }
        }
    }

    private static EventWaitHandle? CreateCancelEvent(int parentPid)
    {
        try
        {
            return new EventWaitHandle(false, EventResetMode.ManualReset, CancelEventName(parentPid));
        }
        catch
        {
            return null;
        }
    }

    private static void CollapseTopologyBestEffort()
    {
        // 先撤 VDD
        try
        {
            MttVddEnvironment.TrySetXmlMonitorCount(0);
            if (MttVddPipeClient.IsPipePresentAsync().GetAwaiter().GetResult())
                _ = MttVddPipeClient.SetDisplayCountAsync(0).GetAwaiter().GetResult();
        }
        catch { /* ignore */ }

        // 当前无物理副屏时才 /internal（拆残留虚拟桌面；有真副屏则保护）
        var hasPhysical = false;
        try
        {
            hasPhysical = DisplayMonitorEnum.GetAll().Any(m => !m.IsPrimary && !m.IsVirtual);
        }
        catch { /* ignore */ }

        if (!hasPhysical)
        {
            try
            {
                DisplayProjection.TryApply(DisplayProjectionMode.Internal);
            }
            catch { /* ignore */ }
        }

        try { DisplayTopologyDirty.Clear(); } catch { /* ignore */ }
    }
}
