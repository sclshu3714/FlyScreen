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

    // ── GPU 占用率：PerfLib 的「GPU Engine」计数器（与任务管理器同源，零第三方依赖） ──
    // 实例名形如 pid_1234_luid_0x00000000_0x0000ABCD_phys_0_eng_0_engtype_3D，
    // 同一引擎类型在多个进程/适配器上都有实例，故按 engtype 分组求和后取最大值。

    private const uint PdhFmtDouble = 0x00000200;
    private const uint PdhMoreData = 0x800007D2;
    private const uint PdhStatusValidData = 0x00000000;

    [StructLayout(LayoutKind.Sequential)]
    private struct PdhFmtCounterValueItemW
    {
        public IntPtr Name;
        public uint CStatus;
        public double DoubleValue;
    }

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern uint PdhOpenQueryW(string? dataSource, IntPtr userData, out IntPtr query);

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern uint PdhAddEnglishCounterW(IntPtr query, string fullCounterPath, IntPtr userData,
        out IntPtr counter);

    [DllImport("pdh.dll")]
    private static extern uint PdhCollectQueryData(IntPtr query);

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern uint PdhGetFormattedCounterArrayW(IntPtr counter, uint format, ref uint bufferSize,
        out uint itemCount, IntPtr buffer);

    private static readonly object GpuGate = new();
    private static IntPtr _gpuQuery;
    private static IntPtr _gpuCounter;
    private static bool _gpuOpened;
    private static long _gpuNextRetryTick;
    private static double _gpuLast = -1;

    /// <summary>GPU 占用率 0–100（按引擎类型取最忙的一类）；无计数器/首次采样返回 -1。</summary>
    public static double GpuPercent()
    {
        if (!OperatingSystem.IsWindows()) return -1;
        lock (GpuGate)
        {
            try
            {
                if (!_gpuOpened)
                {
                    // 打不开（远程桌面 / 老驱动 / 无 WDDM 计数）时 60s 后再试，避免每次刷新都枚举
                    if (Environment.TickCount64 < _gpuNextRetryTick) return _gpuLast;
                    if (!TryOpenGpuQuery())
                    {
                        _gpuNextRetryTick = Environment.TickCount64 + 60_000;
                        return _gpuLast;
                    }
                }

                if (PdhCollectQueryData(_gpuQuery) != 0)
                    return _gpuLast;

                uint size = 0;
                var hr = PdhGetFormattedCounterArrayW(_gpuCounter, PdhFmtDouble, ref size, out _, IntPtr.Zero);
                if (hr != PdhMoreData || size == 0)
                    return _gpuLast;

                var buffer = Marshal.AllocHGlobal((int)size);
                try
                {
                    hr = PdhGetFormattedCounterArrayW(_gpuCounter, PdhFmtDouble, ref size, out var count, buffer);
                    if (hr != 0) return _gpuLast;

                    // 引擎类型 → 该类型所有实例之和（多进程 / 多适配器累加）
                    var byEngine = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
                    var stride = Marshal.SizeOf<PdhFmtCounterValueItemW>();
                    for (var i = 0u; i < count; i++)
                    {
                        var item = Marshal.PtrToStructure<PdhFmtCounterValueItemW>(buffer + (int)i * stride);
                        if (item.CStatus != PdhStatusValidData || item.DoubleValue <= 0) continue;

                        var name = item.Name == IntPtr.Zero ? "" : Marshal.PtrToStringUni(item.Name) ?? "";
                        var tag = "gpu";
                        var at = name.LastIndexOf("engtype_", StringComparison.OrdinalIgnoreCase);
                        if (at >= 0) tag = name[(at + "engtype_".Length)..];

                        byEngine[tag] = byEngine.TryGetValue(tag, out var sum) ? sum + item.DoubleValue : item.DoubleValue;
                    }

                    if (byEngine.Count > 0)
                        _gpuLast = Math.Clamp(byEngine.Values.Max(), 0, 100);
                    return _gpuLast;
                }
                finally
                {
                    Marshal.FreeHGlobal(buffer);
                }
            }
            catch
            {
                return _gpuLast;
            }
        }
    }

    private static bool TryOpenGpuQuery()
    {
        if (PdhOpenQueryW(null, IntPtr.Zero, out var query) != 0)
            return false;

        if (PdhAddEnglishCounterW(query, @"\GPU Engine(*)\Utilization Percentage", IntPtr.Zero,
                out var counter) != 0)
        {
            PdhCloseQuery(query);
            return false;
        }

        _gpuQuery = query;
        _gpuCounter = counter;
        // 先采一次建立 rate 基线，下一次 GpuPercent() 才有差值可用
        PdhCollectQueryData(query);
        _gpuOpened = true;
        return true;
    }

    [DllImport("pdh.dll")]
    private static extern uint PdhCloseQuery(IntPtr query);
}
