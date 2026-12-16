using System.Runtime.InteropServices;
using FlyScreen.Services.Idle;

namespace FlyScreen.Mac.Helpers;

/// <summary>
/// macOS 空闲采样：IOKit <c>IOHIDSystem.HIDIdleTime</c>（纳秒，HID 层最后事件至今）。
/// 取不到（非 macOS / IOKit 异常）时返回 <c>null</c>，由判定层回落为「未锁屏即视为在用途」。
/// </summary>
public sealed class MacIdleSource : ILocalIdleSource
{
    private const string IOKit = "/System/Library/Frameworks/IOKit.framework/IOKit";
    private const string CoreFoundation =
        "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    private const string HidSystemPath = "IOService:/IOResources/IOHIDSystem";
    private const int CfSInt64Type = 4;
    private const uint CfStringEncodingUtf8 = 0x08000100;

    public TimeSpan? Sample()
    {
        try
        {
            if (!OperatingSystem.IsMacOS()) return null;

            var entry = IORegistryEntryFromPath(0, HidSystemPath);
            if (entry == IntPtr.Zero) return null;

            try
            {
                var key = CFStringCreateWithCString(IntPtr.Zero, "HIDIdleTime", CfStringEncodingUtf8);
                if (key == IntPtr.Zero) return null;

                try
                {
                    var value = IORegistryEntryCreateCFProperty(entry, key, IntPtr.Zero, 0);
                    if (value == IntPtr.Zero) return null;

                    try
                    {
                        if (!CFNumberGetValue(value, CfSInt64Type, out var nanos) || nanos < 0) return null;
                        // 纳秒 → 100ns tick；极端值收敛到 30 天，避免溢出
                        var ticks = nanos / 100;
                        return ticks >= TimeSpan.MaxValue.Ticks / 2
                            ? TimeSpan.FromDays(30)
                            : TimeSpan.FromTicks(ticks);
                    }
                    finally
                    {
                        CFRelease(value);
                    }
                }
                finally
                {
                    CFRelease(key);
                }
            }
            finally
            {
                IOObjectRelease(entry);
            }
        }
        catch
        {
            return null;
        }
    }

    [DllImport(IOKit)]
    private static extern IntPtr IORegistryEntryFromPath(uint masterPort, [MarshalAs(UnmanagedType.LPStr)] string path);

    [DllImport(IOKit)]
    private static extern IntPtr IORegistryEntryCreateCFProperty(
        IntPtr entry, IntPtr key, IntPtr allocator, uint options);

    [DllImport(IOKit)]
    private static extern int IOObjectRelease(IntPtr @object);

    [DllImport(CoreFoundation)]
    private static extern IntPtr CFStringCreateWithCString(IntPtr alloc, string str, uint encoding);

    [DllImport(CoreFoundation)]
    [return: MarshalAs(UnmanagedType.I1)]
    private static extern bool CFNumberGetValue(IntPtr number, int theType, out long valuePtr);

    [DllImport(CoreFoundation)]
    private static extern void CFRelease(IntPtr cf);
}
