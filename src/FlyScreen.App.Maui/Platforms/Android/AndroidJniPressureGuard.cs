#if ANDROID
using FlyScreen.Services;
using FlyScreen.Services.Diagnostics;

namespace FlyScreen.AppMaui.Platforms.Android;

/// <summary>JNI/内存压力档位。</summary>
public enum JniPressureLevel
{
    Normal = 0,
    Warn = 1,
    Critical = 2,
}

/// <summary>
/// .NET Android 的 JNI 全局引用（GREF）压力守卫。
///
/// 背景：GREF 是有上限的（默认 51200）。曾经出现过进程跑到 4.6 万——
/// 超过 90% 告警线后「每分配一个 JNI 引用就强制一次 full GC」，
/// 表现为手机端越用越卡、最后整机点不动（logcat 里每秒刷
/// <c>monodroid-gc: 46xxx outstanding GREFs. Performing a full GC!</c>）。
///
/// 托管侧拿不到 GREF 计数，但 full GC 次数（GC gen2 增量）、Java 堆占用率、
/// native 堆大小是它的可靠代理指标。这里按 10 秒采样：
/// 压力升高时先给出告警并写入诊断日志，到 Critical 时主动降级
/// （停掉 OCR 截屏、清截屏缓存、清调试覆盖层），把进程从悬崖边拉回来。
/// </summary>
public static class AndroidJniPressureGuard
{
    private static readonly object Gate = new();
    private static readonly TimeSpan SampleInterval = TimeSpan.FromSeconds(10);
    private static Timer? _timer;
    private static long _lastSampleAt;
    private static int _lastGen2;
    private static int _overCount;
    private static bool _started;

    /// <summary>档位变化（只在跨档时触发一次）。回调可能在后台线程执行。</summary>
    public static event Action<JniPressureLevel>? LevelChanged;

    public static JniPressureLevel Level { get; private set; } = JniPressureLevel.Normal;

    /// <summary>最近一分钟 full GC（gen2）次数，按采样窗口折算。</summary>
    public static int FullGcPerMinute { get; private set; }

    /// <summary>Java 堆占用率（0~100）。</summary>
    public static double JavaHeapPercent { get; private set; }

    /// <summary>native 堆已分配字节数。</summary>
    public static long NativeHeapBytes { get; private set; }

    /// <summary>
    /// native 堆最近约一分钟的增长量（MB/min，负增长按 0 计）。
    /// native 堆的「已分配/总大小」长期贴着上限是正常现象（分配器按高水位预留），
    /// 所以判压力看「绝对量 + 增长速度」，不看占比。
    /// </summary>
    public static double NativeGrowthMbPerMinute { get; private set; }

    private static long _nativeBaseBytes;
    private static long _nativeBaseAt;
    private static long _startedAt;

    public static void EnsureStarted()
    {
        lock (Gate)
        {
            if (_started) return;
            _started = true;
            _lastGen2 = SafeGen2();
            _lastSampleAt = Environment.TickCount64;
            _startedAt = _lastSampleAt;
            _timer = new Timer(_ => Tick(), null, SampleInterval, SampleInterval);
        }
    }

    public static void Stop()
    {
        lock (Gate)
        {
            _started = false;
            _timer?.Dispose();
            _timer = null;
        }
    }

    /// <summary>一行摘要，供诊断/HUD 显示。</summary>
    public static string GetSummary()
        => $"JNI 压力 {LevelText(Level)} · full GC {FullGcPerMinute}/min · Java 堆 {JavaHeapPercent:0}% · native {NativeHeapBytes / (1024 * 1024)}MB"
           + (NativeGrowthMbPerMinute > 0 ? $"（+{NativeGrowthMbPerMinute:0}MB/min）" : "");

    private static void Tick()
    {
        try
        {
            var now = Environment.TickCount64;
            var elapsedMs = Math.Max(now - _lastSampleAt, 1);
            var gen2 = SafeGen2();
            var delta = Math.Max(gen2 - _lastGen2, 0);
            var perMinute = (int)Math.Round(delta * 60_000.0 / elapsedMs);
            _lastGen2 = gen2;
            _lastSampleAt = now;

            var heapPercent = ReadJavaHeapPercent();
            var native = SafeNativeHeap();
            FullGcPerMinute = perMinute;
            JavaHeapPercent = heapPercent;
            NativeHeapBytes = native;

            // native 堆增长速度：以约一分钟为窗口取增量，窗口到期才更新（避免抖动）。
            // 进程启动后前 3 分钟 native 堆会自然涨到高水位（本机实测 84MB→137MB 后转平），
            // 这段算增长会误报，所以预热期内只跟基准、不算增长率。
            var warmedUp = now - _startedAt >= 180_000;
            if (!warmedUp || _nativeBaseAt == 0 || native <= 0)
            {
                _nativeBaseBytes = native;
                _nativeBaseAt = now;
            }
            else if (now - _nativeBaseAt >= 60_000)
            {
                var grewMB = (native - _nativeBaseBytes) / (1024.0 * 1024.0);
                var minutes = (now - _nativeBaseAt) / 60_000.0;
                NativeGrowthMbPerMinute = Math.Max(0, Math.Round(grewMB / minutes, 1));
                _nativeBaseBytes = native;
                _nativeBaseAt = now;
            }

            var nativeMb = native / (1024.0 * 1024.0);

            var level = JniPressureLevel.Normal;
            if (perMinute >= 30 || heapPercent >= 92 || nativeMb >= 448 || NativeGrowthMbPerMinute >= 40)
                level = JniPressureLevel.Critical;
            // 启动阶段（前 3 分钟）本来就会有一批 gen2 回收与 native 堆爬高水位，
            // 这段不按「每分钟 GC 次数」报偏高，避免每次开机都误报一次压力告警。
            else if ((warmedUp && perMinute >= 8) || heapPercent >= 82 || nativeMb >= 256 || NativeGrowthMbPerMinute >= 12)
                level = JniPressureLevel.Warn;

            // 跨档抖动抑制：升级立刻生效，降级要连续两次正常
            if (level < Level)
            {
                if (++_overCount < 2)
                    return;
            }
            _overCount = 0;

            if (level == Level) return;
            var prev = Level;
            Level = level;
            try
            {
                AppLog.Warn((level > prev ? "JNI 压力升高" : "JNI 压力缓解") + "：" + GetSummary());
            }
            catch { /* ignore */ }

            try { LevelChanged?.Invoke(level); }
            catch { /* ignore */ }
        }
        catch
        {
            // 守卫自身绝不抛到调用方
        }
    }

    private static int SafeGen2()
    {
        try { return GC.CollectionCount(2); }
        catch { return 0; }
    }

    private static Java.Lang.Reflect.Method? _nativeHeapMethod;
    private static bool _nativeHeapResolved;

    /// <summary>
    /// android.os.Debug.getNativeHeapAllocatedSize() 在当前绑定里没有直接映射，
    /// 走一次 Java 反射拿到方法后缓存复用（只在第一个采样点付出一次开销）。
    /// </summary>
    private static long SafeNativeHeap()
    {
        try
        {
            if (!_nativeHeapResolved)
            {
                _nativeHeapResolved = true;
                var cls = Java.Lang.Class.ForName("android.os.Debug");
                _nativeHeapMethod = cls?.GetMethod("getNativeHeapAllocatedSize", new Java.Lang.Class[0]);
            }
            if (_nativeHeapMethod == null) return 0;
            return _nativeHeapMethod.Invoke(null, null) is Java.Lang.Long l ? l.LongValue() : 0;
        }
        catch
        {
            return 0;
        }
    }

    private static double ReadJavaHeapPercent()
    {
        try
        {
            var rt = Java.Lang.Runtime.GetRuntime();
            if (rt == null) return 0;
            var max = rt.MaxMemory();
            if (max <= 0) return 0;
            return Math.Clamp(rt.TotalMemory() * 100.0 / max, 0, 100);
        }
        catch
        {
            return 0;
        }
    }

    private static string LevelText(JniPressureLevel level) => level switch
    {
        JniPressureLevel.Critical => "严重",
        JniPressureLevel.Warn => "偏高",
        _ => "正常",
    };
}
#endif
