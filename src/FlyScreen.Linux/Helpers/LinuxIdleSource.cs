using System.Runtime.InteropServices;
using FlyScreen.Linux.Environment;
using FlyScreen.Services.Idle;

namespace FlyScreen.Helpers;

/// <summary>
/// Linux 空闲采样：X11 <c>XScreenSaverQueryInfo</c>（libXss + libX11）。
/// Wayland / 无 X 服务器 / 缺库时返回 <c>null</c>，由判定层回落为「未锁屏即视为在用途」。
/// 注意：本类只读，不会激活屏保；<see cref="LinuxIdleInhibit"/> 的 <c>xdg-screensaver reset</c> 不是输入事件，不会污染采样。
/// </summary>
public sealed class LinuxIdleSource : ILocalIdleSource
{
    private const string LibX11 = "libX11.so.6";
    private const string LibXss = "libXss.so.1";

    private readonly object _gate = new();
    private IntPtr _display;
    private IntPtr _info;
    private bool _unavailable;

    public TimeSpan? Sample()
    {
        if (!LinuxRuntimeEnvironment.IsLinux) return null;

        lock (_gate)
        {
            if (_unavailable) return null;

            try
            {
                if (_display == IntPtr.Zero)
                {
                    _display = XOpenDisplay(IntPtr.Zero);
                    if (_display == IntPtr.Zero)
                    {
                        _unavailable = true;
                        return null;
                    }
                }

                if (_info == IntPtr.Zero) _info = XScreenSaverAllocInfo();
                if (_info == IntPtr.Zero)
                {
                    _unavailable = true;
                    return null;
                }

                var root = XDefaultRootWindow(_display);
                if (root == IntPtr.Zero) return null;
                if (XScreenSaverQueryInfo(_display, root, _info) == 0) return null;

                var state = Marshal.PtrToStructure<XScreenSaverInfo>(_info);
                var idleMs = state.idle.ToInt64();
                return idleMs < 0 ? TimeSpan.Zero : TimeSpan.FromMilliseconds(idleMs);
            }
            catch (DllNotFoundException)
            {
                _unavailable = true;
                return null;
            }
            catch (EntryPointNotFoundException)
            {
                _unavailable = true;
                return null;
            }
            catch
            {
                return null;
            }
        }
    }

    /// <summary>XScreenSaverInfo：window / state / kind / til_or_since / idle / eventMask。</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct XScreenSaverInfo
    {
        public IntPtr window;
        public int state;
        public int kind;
        public IntPtr tilOrSince;
        public IntPtr idle;
        public IntPtr eventMask;
    }

    [DllImport(LibX11)]
    private static extern IntPtr XOpenDisplay(IntPtr display);

    [DllImport(LibX11)]
    private static extern IntPtr XDefaultRootWindow(IntPtr display);

    [DllImport(LibXss)]
    private static extern IntPtr XScreenSaverAllocInfo();

    [DllImport(LibXss)]
    private static extern int XScreenSaverQueryInfo(IntPtr display, IntPtr drawable, IntPtr info);
}
