using System.Runtime.InteropServices;
using FlyScreen.Native;
using FlyScreen.Services.Input;

namespace FlyScreen.ScreenExtend;

/// <summary>
/// 投影前记下主屏模式；停投后恢复主屏。
/// 仅当本会话可能切过 Win+P 扩展且当前无物理副屏时，才 DisplaySwitch /internal 收回「仅电脑屏幕」；
/// 有真屏时禁止 /internal（避免打断真屏扩展、DPI/任务栏错乱）。
/// </summary>
public static class DisplayTopologyGuard
{
    private static readonly object Gate = new();
    private static string? _primaryDevice;
    private static DEVMODE _primaryMode;
    private static bool _have;

    public readonly record struct CursorSnap(bool Ok, int X, int Y);

    public static CursorSnap CaptureCursor()
    {
        try
        {
            if (!NativeMethods.GetCursorPos(out var pt))
                return default;
            return new CursorSnap(true, pt.X, pt.Y);
        }
        catch
        {
            return default;
        }
    }

    public static void RestoreCursor(CursorSnap snap)
    {
        if (!snap.Ok) return;
        try
        {
            VirtualScreen.GetBounds(out var left, out var top, out var width, out var height);
            var x = Math.Clamp(snap.X, left, left + Math.Max(0, width - 1));
            var y = Math.Clamp(snap.Y, top, top + Math.Max(0, height - 1));
            NativeMethods.SetCursorPos(x, y);
        }
        catch
        {
            /* ignore */
        }
    }

    public static void CaptureIfEmpty()
    {
        lock (Gate)
        {
            if (_have) return;
            CaptureUnlocked();
        }
    }

    public static void Capture()
    {
        lock (Gate)
            CaptureUnlocked();
    }

    /// <summary>释放虚拟屏后调用：把主屏分辨率/刷新率恢复为投影前快照。</summary>
    public static bool TryRestorePrimary()
    {
        lock (Gate)
        {
            if (!_have || string.IsNullOrEmpty(_primaryDevice))
                return false;

            try
            {
                var dm = _primaryMode;
                dm.dmSize = (short)Marshal.SizeOf<DEVMODE>();
                dm.dmFields = DM_PELSWIDTH | DM_PELSHEIGHT | DM_DISPLAYFREQUENCY | DM_BITSPERPEL | DM_POSITION;
                // 临时应用，不写注册表（避免再污染）；随后用 UPDATEREGISTRY 固化正确主屏
                var rc = ChangeDisplaySettingsEx(_primaryDevice, ref dm, IntPtr.Zero, 0, IntPtr.Zero);
                if (rc != DISP_CHANGE_SUCCESSFUL && rc != DISP_CHANGE_RESTART)
                {
                    rc = ChangeDisplaySettingsEx(_primaryDevice, ref dm, IntPtr.Zero,
                        CDS_UPDATEREGISTRY, IntPtr.Zero);
                }

                return rc == DISP_CHANGE_SUCCESSFUL || rc == DISP_CHANGE_RESTART;
            }
            catch
            {
                return false;
            }
            finally
            {
                _have = false;
                _primaryDevice = null;
            }
        }
    }

    /// <summary>
    /// 扩展投影结束/中断后收拢拓扑：先等 VDD 释放；
    /// 若本会话可能切过 Win+P 扩展且当前无物理副屏，再用 /internal 收回「仅电脑屏幕」
    ///（xml count=0 后虚拟头仍可能挂在扩展拓扑上）。
    /// 开始时已有真屏、或当前仍有真屏：禁止 /internal。
    /// </summary>
    public static async Task FinalizeAfterExtendStopAsync(
        bool usedVirtualDriver,
        CancellationToken ct = default,
        bool preservePhysicalSecondary = false)
    {
        _ = preservePhysicalSecondary; // 以当前拓扑 + 脏标记为准
        var dirty = DisplayTopologyDirty.IsMarked;
        var protectPhysical = preservePhysicalSecondary
                              || DisplayTopologyDirty.HadPhysicalSecondary
                              || HasPhysicalSecondary();
        EdgeCrossSuppress.SuppressFor();
        var cursor = CaptureCursor();
        try
        {
            if (usedVirtualDriver || dirty)
            {
                for (var i = 0; i < 20; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    EdgeCrossSuppress.SuppressFor();
                    // 已无副屏，或只剩物理副屏：不必再等
                    if (!HasAnySecondary() || HasPhysicalSecondary())
                        break;
                    await Task.Delay(100, ct).ConfigureAwait(false);
                }

                // 无真屏时 /internal → Win+P「仅电脑屏幕」；有真屏绝不切
                protectPhysical = protectPhysical || HasPhysicalSecondary();
                if (!protectPhysical)
                {
                    try
                    {
                        DisplayProjection.TryApply(Services.ScreenExtend.DisplayProjectionMode.Internal);
                    }
                    catch { /* ignore */ }

                    try { await Task.Delay(450, ct).ConfigureAwait(false); }
                    catch (OperationCanceledException) { /* ignore */ }
                }
            }

            TryRestorePrimary();
        }
        finally
        {
            RestoreCursor(cursor);
            EdgeCrossSuppress.SuppressFor();
            if (usedVirtualDriver || DisplayTopologyDirty.IsMarked)
                DisplayTopologyDirty.Clear();
            DisplayTopologyWatchdog.Disarm();
        }
    }

    /// <summary>
    /// 进程退出兜底：脏标记且无真屏保护时，尽量 /internal 收回仅电脑屏幕。
    /// </summary>
    public static void TryCollapseOnProcessExitBestEffort()
    {
        if (!DisplayTopologyDirty.IsMarked)
            return;
        if (DisplayTopologyDirty.HadPhysicalSecondary)
            return;
        try
        {
            if (HasPhysicalSecondary())
                return;
        }
        catch { /* ignore */ }

        try
        {
            DisplayProjection.TryApply(Services.ScreenExtend.DisplayProjectionMode.Internal);
        }
        catch { /* ignore */ }
    }

    /// <summary>
    /// 启动时：若上次扩展投影未正常收拢，撤 VDD；当前无物理副屏时才允许 /internal。
    /// </summary>
    public static async Task TryRecoverOrphanedExtendAsync(CancellationToken ct = default)
    {
        if (!DisplayTopologyDirty.IsMarked)
            return;

        try
        {
            await FinalizeAfterExtendStopAsync(usedVirtualDriver: true, ct: ct)
                .ConfigureAwait(false);
        }
        catch
        {
            if (!HasPhysicalSecondary())
            {
                try
                {
                    DisplayProjection.TryApply(Services.ScreenExtend.DisplayProjectionMode.Internal);
                }
                catch { /* ignore */ }
            }

            DisplayTopologyDirty.Clear();
        }
    }

    private static bool HasAnySecondary()
        => DisplayMonitorEnum.GetAll().Any(m => !m.IsPrimary);

    private static bool HasPhysicalSecondary()
        => DisplayMonitorEnum.GetAll().Any(m => !m.IsPrimary && !m.IsVirtual);

    public static void Clear()
    {
        lock (Gate)
        {
            _have = false;
            _primaryDevice = null;
        }
    }

    private static void CaptureUnlocked()
    {
        try
        {
            for (uint adapter = 0; ; adapter++)
            {
                var dd = new DISPLAY_DEVICE { cb = Marshal.SizeOf<DISPLAY_DEVICE>() };
                if (!EnumDisplayDevices(null, adapter, ref dd, 0))
                    break;
                if ((dd.StateFlags & DISPLAY_DEVICE_ATTACHED_TO_DESKTOP) == 0)
                    continue;
                if ((dd.StateFlags & DISPLAY_DEVICE_PRIMARY_DEVICE) == 0)
                    continue;

                var dm = new DEVMODE { dmSize = (short)Marshal.SizeOf<DEVMODE>() };
                if (!EnumDisplaySettings(dd.DeviceName, ENUM_CURRENT_SETTINGS, ref dm))
                    return;

                _primaryDevice = dd.DeviceName;
                _primaryMode = dm;
                _have = true;
                return;
            }
        }
        catch
        {
            _have = false;
            _primaryDevice = null;
        }
    }

    private const uint DISPLAY_DEVICE_ATTACHED_TO_DESKTOP = 0x1;
    private const uint DISPLAY_DEVICE_PRIMARY_DEVICE = 0x4;
    private const uint DM_POSITION = 0x00000020;
    private const uint DM_BITSPERPEL = 0x40000;
    private const uint DM_PELSWIDTH = 0x80000;
    private const uint DM_PELSHEIGHT = 0x100000;
    private const uint DM_DISPLAYFREQUENCY = 0x400000;
    private const uint CDS_UPDATEREGISTRY = 0x00000001;
    private const int DISP_CHANGE_SUCCESSFUL = 0;
    private const int DISP_CHANGE_RESTART = 1;
    private const int ENUM_CURRENT_SETTINGS = -1;

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool EnumDisplayDevices(string? lpDevice, uint iDevNum, ref DISPLAY_DEVICE lpDisplayDevice, uint dwFlags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool EnumDisplaySettings(string lpszDeviceName, int iModeNum, ref DEVMODE lpDevMode);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int ChangeDisplaySettingsEx(string? lpszDeviceName, ref DEVMODE lpDevMode, IntPtr hwnd, uint dwflags, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DISPLAY_DEVICE
    {
        public int cb;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceString;
        public uint StateFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceID;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceKey;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DEVMODE
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName;
        public short dmSpecVersion;
        public short dmDriverVersion;
        public short dmSize;
        public short dmDriverExtra;
        public uint dmFields;
        public int dmPositionX;
        public int dmPositionY;
        public uint dmDisplayOrientation;
        public uint dmDisplayFixedOutput;
        public short dmColor;
        public short dmDuplex;
        public short dmYResolution;
        public short dmTTOption;
        public short dmCollate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName;
        public short dmLogPixels;
        public uint dmBitsPerPel;
        public int dmPelsWidth;
        public int dmPelsHeight;
        public uint dmDisplayFlags;
        public uint dmDisplayFrequency;
        public uint dmICMMethod;
        public uint dmICMIntent;
        public uint dmMediaType;
        public uint dmDitherType;
        public uint dmReserved1;
        public uint dmReserved2;
        public uint dmPanningWidth;
        public uint dmPanningHeight;
    }
}
