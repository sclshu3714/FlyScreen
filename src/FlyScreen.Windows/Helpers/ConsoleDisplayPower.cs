using System.Runtime.InteropServices;

namespace FlyScreen.Helpers;

/// <summary>
/// 控制台显示器电源状态。息屏时 DXGI/GDI 经常给不出帧；投影抓屏前只亮屏，不发键鼠，
/// 避免把锁屏欢迎页点进登录框。
/// </summary>
public static class ConsoleDisplayPower
{
    public const int DisplayOff = 0;
    public const int DisplayOn = 1;
    public const int DisplayDimmed = 2;

    private static readonly Guid GuidConsoleDisplayState = new("6FE69556-704A-47A0-8F24-C28D936FDA47");
    private static readonly WndProcDelegate WndProcKeepAlive = WndProc;

    private static int _state = DisplayOn;
    private static int _started;
    private static long _lastWakeMs;
    private static IntPtr _hwnd;
    private static IntPtr _notify;
    private static ushort _classAtom;

    /// <summary>最近一次电源通知：0 息屏，1 亮屏，2 暗屏。尚未收到通知时按亮屏。</summary>
    public static int State => Volatile.Read(ref _state);

    public static bool NeedsWake => State != DisplayOn;

    public static void EnsureStarted()
    {
        if (Interlocked.Exchange(ref _started, 1) != 0)
            return;

        var thread = new Thread(MessageLoop)
        {
            IsBackground = true,
            Name = "FlyScreen.DisplayPower"
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
    }

    /// <summary>息屏或暗屏时点亮显示器，并短等电源状态回到亮屏。</summary>
    public static void EnsureOnForCapture()
    {
        EnsureStarted();
        if (State == DisplayOn)
            return;

        WakeAndWait(waitMs: 500);
    }

    /// <summary>抓屏失败或画面全黑时强制亮屏，不依赖电源通知是否已经到达。</summary>
    public static void ForceWakeForCapture()
    {
        EnsureStarted();
        WakeAndWait(waitMs: 400);
    }

    private static void WakeAndWait(int waitMs)
    {
        var now = Environment.TickCount64;
        if (now - Interlocked.Read(ref _lastWakeMs) >= 350)
        {
            Interlocked.Exchange(ref _lastWakeMs, now);
            WindowsScreenLock.TryWakeDisplay();
        }

        var until = Environment.TickCount64 + Math.Max(200, waitMs);
        while (Environment.TickCount64 < until)
        {
            if (State == DisplayOn)
                return;
            Thread.Sleep(40);
        }
    }

    private static void MessageLoop()
    {
        try
        {
            var className = "FlyScreenDisplayPower";
            var wndClass = new WndClass
            {
                lpfnWndProc = WndProcKeepAlive,
                hInstance = GetModuleHandle(null),
                lpszClassName = className
            };
            _classAtom = RegisterClass(ref wndClass);
            _hwnd = CreateWindowEx(
                0, className, className, 0,
                0, 0, 0, 0,
                HwndMessage, IntPtr.Zero, wndClass.hInstance, IntPtr.Zero);
            if (_hwnd == IntPtr.Zero)
                return;

            var setting = GuidConsoleDisplayState;
            _notify = RegisterPowerSettingNotification(_hwnd, ref setting, DeviceNotifyWindowHandle);

            while (GetMessage(out var msg, IntPtr.Zero, 0, 0) > 0)
            {
                TranslateMessage(ref msg);
                DispatchMessage(ref msg);
            }
        }
        catch
        {
            // 听不到电源通知时，抓屏失败路径仍会强制亮屏
        }
        finally
        {
            if (_notify != IntPtr.Zero)
            {
                try { UnregisterPowerSettingNotification(_notify); } catch { /* ignore */ }
                _notify = IntPtr.Zero;
            }
        }
    }

    private static IntPtr WndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        if (msg == WmPowerBroadcast
            && wParam == (IntPtr)PbtPowerSettingChange
            && lParam != IntPtr.Zero)
        {
            try
            {
                var setting = Marshal.PtrToStructure<PowerBroadcastSetting>(lParam);
                if (setting.PowerSetting == GuidConsoleDisplayState && setting.DataLength >= 4)
                    Volatile.Write(ref _state, Marshal.ReadInt32(lParam, 20));
            }
            catch
            {
                // ignore
            }

            return (IntPtr)1;
        }

        return DefWindowProc(hWnd, msg, wParam, lParam);
    }

    private const int WmPowerBroadcast = 0x0218;
    private const int PbtPowerSettingChange = 0x8013;
    private const int DeviceNotifyWindowHandle = 0;
    private static readonly IntPtr HwndMessage = new(-3);

    private delegate IntPtr WndProcDelegate(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WndClass
    {
        public uint style;
        public WndProcDelegate lpfnWndProc;
        public int cbClsExtra;
        public int cbWndExtra;
        public IntPtr hInstance;
        public IntPtr hIcon;
        public IntPtr hCursor;
        public IntPtr hbrBackground;
        public string? lpszMenuName;
        public string lpszClassName;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Msg
    {
        public IntPtr hwnd;
        public uint message;
        public IntPtr wParam;
        public IntPtr lParam;
        public uint time;
        public int ptX;
        public int ptY;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PowerBroadcastSetting
    {
        public Guid PowerSetting;
        public uint DataLength;
        public byte Data;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern ushort RegisterClass(ref WndClass lpWndClass);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowEx(
        int dwExStyle, string lpClassName, string lpWindowName, int dwStyle,
        int x, int y, int nWidth, int nHeight,
        IntPtr hWndParent, IntPtr hMenu, IntPtr hInstance, IntPtr lpParam);

    [DllImport("user32.dll")]
    private static extern IntPtr DefWindowProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern int GetMessage(out Msg lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax);

    [DllImport("user32.dll")]
    private static extern bool TranslateMessage(ref Msg lpMsg);

    [DllImport("user32.dll")]
    private static extern IntPtr DispatchMessage(ref Msg lpMsg);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr RegisterPowerSettingNotification(IntPtr hRecipient, ref Guid powerSettingGuid, int flags);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterPowerSettingNotification(IntPtr handle);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? lpModuleName);
}
