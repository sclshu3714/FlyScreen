using System.Runtime.InteropServices;

namespace FlyScreen.Services.Diagnostics;

/// <summary>
/// 本机 CPU 占用率采样（GetSystemTimes 差分，零第三方依赖、无需管理员）。
/// 非 Windows 平台返回 -1；首次采样只建立基线，也返回 -1。
/// </summary>
public static class SystemLoad
{
    private static readonly object Gate = new();
    private static ulong _prevIdle;
    private static ulong _prevTotal;
    private static double _last = -1;

    [StructLayout(LayoutKind.Sequential)]
    private struct FileTime
    {
        public uint Low;
        public uint High;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemTimes(out FileTime idle, out FileTime kernel, out FileTime user);

    /// <summary>0–100；未知返回 -1。</summary>
    public static double CpuPercent()
    {
        if (!OperatingSystem.IsWindows()) return -1;
        lock (Gate)
        {
            try
            {
                if (!GetSystemTimes(out var idle, out var kernel, out var user)) return _last;
                var idleTicks = ToU64(idle);
                // kernel 时间含 idle，故总时间 = kernel + user
                var totalTicks = ToU64(kernel) + ToU64(user);
                if (totalTicks <= _prevTotal || _prevTotal == 0)
                {
                    _prevIdle = idleTicks;
                    _prevTotal = totalTicks;
                    return _last;
                }

                var dIdle = idleTicks - _prevIdle;
                var dTotal = totalTicks - _prevTotal;
                _prevIdle = idleTicks;
                _prevTotal = totalTicks;
                if (dTotal == 0) return _last;
                _last = Math.Clamp((dTotal - dIdle) * 100.0 / dTotal, 0, 100);
                return _last;
            }
            catch
            {
                return _last;
            }
        }
    }

    private static ulong ToU64(FileTime ft) => ((ulong)ft.High << 32) | ft.Low;

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatusEx
    {
        public uint Length;
        public uint MemoryLoad;
        public ulong TotalPhys;
        public ulong AvailPhys;
        public ulong TotalPageFile;
        public ulong AvailPageFile;
        public ulong TotalVirtual;
        public ulong AvailVirtual;
        public ulong AvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx buffer);

    /// <summary>物理内存占用率 0–100；未知返回 -1。瞬时值，无需基线。</summary>
    public static double MemoryPercent()
    {
        if (!OperatingSystem.IsWindows()) return -1;
        try
        {
            var status = new MemoryStatusEx
            {
                Length = (uint)Marshal.SizeOf<MemoryStatusEx>()
            };
            if (!GlobalMemoryStatusEx(ref status)) return -1;
            return Math.Clamp(status.MemoryLoad, 0u, 100u);
        }
        catch
        {
            return -1;
        }
    }
}
